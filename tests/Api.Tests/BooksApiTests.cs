using System.Net;
using System.Net.Http.Json;
using LibraryApp.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Api.Tests;

public sealed class BooksApiTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"api_{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _factory;
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;

    public BooksApiTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__AppDb", $"Data Source={_dbPath}");
        _factory = factory;
        _app = factory.WithWebHostBuilder(_ => { });
        _client = _app.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _app.Dispose();
        Environment.SetEnvironmentVariable("ConnectionStrings__AppDb", null);
        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static SaveBookRequest Valid(string title = "Кобзар", string isbn = "978-966-03-0001-1") =>
        new(isbn, title, "Тарас Шевченко", 1840);

    [Fact]
    public async Task Post_Returns201_WithLocation_AndGetByLocationReturns200()
    {
        var post = await _client.PostAsJsonAsync("/api/v1/books", Valid());

        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        Assert.NotNull(post.Headers.Location);

        var get = await _client.GetAsync(post.Headers.Location);
        var book = await get.Content.ReadFromJsonAsync<BookResponse>();

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("Кобзар", book!.Title);
        Assert.False(book.IsIssued);
    }

    [Fact]
    public async Task FullCycle_Put_Delete_ThenGetReturns404()
    {
        var created = await (await _client.PostAsJsonAsync("/api/v1/books", Valid()))
            .Content.ReadFromJsonAsync<BookResponse>();

        var put = await _client.PutAsJsonAsync($"/api/v1/books/{created!.Id}", Valid("Нова назва", "978-966-03-0002-8"));
        var updated = await put.Content.ReadFromJsonAsync<BookResponse>();
        var delete = await _client.DeleteAsync($"/api/v1/books/{created.Id}");
        var after = await _client.GetAsync($"/api/v1/books/{created.Id}");

        Assert.Equal("Нова назва", updated!.Title);
        Assert.Equal("978-966-03-0002-8", updated.Isbn);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task Post_InvalidBody_Returns400_WithFieldErrors()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/books", new SaveBookRequest("", "X", null, 3000));
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Isbn", problem!.Errors.Keys);
        Assert.Contains("Year", problem.Errors.Keys);
    }

    [Fact]
    public async Task Post_WrongFieldType_Returns400_NotServerError()
    {
        var content = new StringContent("""{"isbn":"1","title":"X","year":"abc"}""",
            System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/v1/books", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Issue_Twice_Returns409_WithProblemDetails()
    {
        var created = await (await _client.PostAsJsonAsync("/api/v1/books", Valid()))
            .Content.ReadFromJsonAsync<BookResponse>();

        var first = await _client.PostAsync($"/api/v1/books/{created!.Id}/issue", null);
        var second = await _client.PostAsync($"/api/v1/books/{created.Id}/issue", null);
        var body = await second.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.DoesNotContain("Exception", body);
    }

    [Fact]
    public async Task Get_Health_Returns200_Healthy()
    {
        var response = await _client.GetAsync("/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body);
    }

    [Fact]
    public async Task Get_UnknownId_Returns404_WithProblemDetails()
    {
        var response = await _client.GetAsync("/api/v1/books/nope");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(404, problem!.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.Contains("nope", problem.Detail);
    }

    [Fact]
    public async Task List_Paging_ReturnsPageAndTotal()
    {
        for (var i = 0; i < 5; i++)
            await _client.PostAsJsonAsync("/api/v1/books", Valid($"Книга {i}", $"978-0-{i:D3}"));

        var response = await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books?page=1&pageSize=2");

        Assert.Equal(2, response!.Items.Count);
        Assert.Equal(5, response.Total);
    }

    [Fact]
    public async Task List_InvalidPageSize_Returns400() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/api/v1/books?pageSize=0")).StatusCode);

    [Fact]
    public async Task Data_Survives_ApplicationRestart()
    {
        string id;
        using (var first = _factory.WithWebHostBuilder(_ => { }))
        {
            var created = await first.CreateClient().PostAsJsonAsync("/api/v1/books", Valid());
            id = (await created.Content.ReadFromJsonAsync<BookResponse>())!.Id;
        }

        using var second = _factory.WithWebHostBuilder(_ => { });
        var response = await second.CreateClient().GetAsync($"/api/v1/books/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Post_SameEditionTwice_CreatesTwoCopies()
    {
        var a = await (await _client.PostAsJsonAsync("/api/v1/books", Valid())).Content.ReadFromJsonAsync<BookResponse>();
        var b = await (await _client.PostAsJsonAsync("/api/v1/books", Valid())).Content.ReadFromJsonAsync<BookResponse>();

        Assert.NotEqual(a!.Id, b!.Id);
        Assert.Equal(2, (await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books"))!.Total);
    }

    [Fact]
    public async Task Post_SameIsbnDifferentEdition_Returns409()
    {
        await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар"));

        var response = await _client.PostAsJsonAsync("/api/v1/books", Valid("Інша назва"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Cors_Preflight_FromWebOrigin_IsAllowed()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/books");
        request.Headers.Add("Origin", "http://localhost:5090");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        var response = await _client.SendAsync(request);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins));
        Assert.Equal("http://localhost:5090", origins!.Single());
    }

    [Fact]
    public async Task Cors_Preflight_FromOtherOrigin_IsNotAllowed()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/books");
        request.Headers.Add("Origin", "http://evil.example");
        request.Headers.Add("Access-Control-Request-Method", "POST");

        var response = await _client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task List_SortByTitle_SortsAscendingAndDescending()
    {
        var titles = new[] { "Бета", "Альфа", "Гама" };
        for (var i = 0; i < titles.Length; i++)
            await _client.PostAsJsonAsync("/api/v1/books", Valid(titles[i], $"978-1-{i:D3}"));

        var asc = await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books?sortBy=title");
        var desc = await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books?sortBy=title&desc=true");

        Assert.Equal(new[] { "Альфа", "Бета", "Гама" }, asc!.Items.Select(b => b.Title));
        Assert.Equal(new[] { "Гама", "Бета", "Альфа" }, desc!.Items.Select(b => b.Title));
    }

    [Fact]
    public async Task List_SortByYear_OrdersNumerically()
    {
        var years = new[] { 2000, 1990, 2010 };
        for (var i = 0; i < years.Length; i++)
            await _client.PostAsJsonAsync("/api/v1/books", new SaveBookRequest($"978-2-{i:D3}", $"Книга {i}", "А", years[i]));

        var list = await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books?sortBy=year");

        Assert.Equal(new[] { 1990, 2000, 2010 }, list!.Items.Select(b => b.Year));
    }

    [Fact]
    public async Task List_UnknownSortBy_Returns400()
    {
        var response = await _client.GetAsync("/api/v1/books?sortBy=nope");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sortBy", problem!.Errors.Keys);
    }

    [Fact]
    public async Task PostBatch_ValidCount_CreatesMultipleCopiesWithDistinctIds()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/books/batch?count=3", Valid());
        var created = await response.Content.ReadFromJsonAsync<List<BookResponse>>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(3, created!.Count);
        Assert.Equal(3, created.Select(b => b.Id).Distinct().Count());
        Assert.All(created, b => Assert.Equal("Кобзар", b.Title));

        var list = await _client.GetFromJsonAsync<PagedResponse<BookResponse>>("/api/v1/books");
        Assert.Equal(3, list!.Total);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(101)]
    public async Task PostBatch_InvalidCount_Returns400_WithFieldError(int count)
    {
        var response = await _client.PostAsJsonAsync($"/api/v1/books/batch?count={count}", Valid());
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("count", problem!.Errors.Keys);
    }

    [Fact]
    public async Task PostBatch_InvalidBody_Returns400_WithFieldErrors()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/books/batch?count=2", new SaveBookRequest("", "X", null, 3000));
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Isbn", problem!.Errors.Keys);
        Assert.Contains("Year", problem.Errors.Keys);
    }

    [Fact]
    public async Task PostBatch_SameIsbnDifferentEdition_Returns409()
    {
        await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар"));

        var response = await _client.PostAsJsonAsync("/api/v1/books/batch?count=3", Valid("Інша назва"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PutCopy_SameIsbnDifferentData_Returns409_WithExistingEditionDetails()
    {
        var created = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар", "978-100")))
            .Content.ReadFromJsonAsync<BookResponse>();

        var response = await _client.PutAsJsonAsync($"/api/v1/books/{created!.Id}",
            new UpdateCopyRequest("978-100", "Інша назва", "Тарас Шевченко", 1840));
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Кобзар", problem!.Detail);
        Assert.Contains("1840", problem.Detail);
    }

    [Fact]
    public async Task PutCopy_ExistingIsbnDifferentData_Returns409()
    {
        var copyA = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Книга А", "978-201")))
            .Content.ReadFromJsonAsync<BookResponse>();
        await _client.PostAsJsonAsync("/api/v1/books", Valid("Книга Б", "978-202"));

        var response = await _client.PutAsJsonAsync($"/api/v1/books/{copyA!.Id}",
            new UpdateCopyRequest("978-202", "Невірна назва", "Інший", 2000));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PutCopy_IsbnOnly_ToExistingIsbn_ReassignsCopy()
    {
        var copyA = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Книга А", "978-301")))
            .Content.ReadFromJsonAsync<BookResponse>();
        await _client.PostAsJsonAsync("/api/v1/books", new SaveBookRequest("978-302", "Лісова пісня", "Леся Українка", 1911));

        var response = await _client.PutAsJsonAsync($"/api/v1/books/{copyA!.Id}", new UpdateCopyRequest("978-302"));
        var updated = await response.Content.ReadFromJsonAsync<BookResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("978-302", updated!.Isbn);
        Assert.Equal("Лісова пісня", updated.Title);
        Assert.Equal("Леся Українка", updated.Author);
        Assert.Equal(1911, updated.Year);
    }

    [Fact]
    public async Task PutCopy_IsbnOnly_ToUnknownIsbn_Returns400()
    {
        var copy = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Книга А", "978-401")))
            .Content.ReadFromJsonAsync<BookResponse>();

        var response = await _client.PutAsJsonAsync($"/api/v1/books/{copy!.Id}", new UpdateCopyRequest("978-999"));
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Isbn", problem!.Errors.Keys);
    }

    [Fact]
    public async Task PutEdition_UpdatesAllCopies_AndReturnsUpdatedEdition()
    {
        var copy1 = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар", "978-501")))
            .Content.ReadFromJsonAsync<BookResponse>();
        var copy2 = await (await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар", "978-501")))
            .Content.ReadFromJsonAsync<BookResponse>();

        var response = await _client.PutAsJsonAsync("/api/v1/books/editions/978-501",
            new UpdateEditionRequest("Кобзар (нове видання)", "Т. Г. Шевченко", 1860));
        var edition = await response.Content.ReadFromJsonAsync<BookEditionResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Кобзар (нове видання)", edition!.Title);
        Assert.Equal("Т. Г. Шевченко", edition.Author);
        Assert.Equal(1860, edition.Year);
        Assert.Equal(2, edition.TotalCopies);

        var reloaded1 = await _client.GetFromJsonAsync<BookResponse>($"/api/v1/books/{copy1!.Id}");
        var reloaded2 = await _client.GetFromJsonAsync<BookResponse>($"/api/v1/books/{copy2!.Id}");
        Assert.Equal("Кобзар (нове видання)", reloaded1!.Title);
        Assert.Equal("Кобзар (нове видання)", reloaded2!.Title);
    }

    [Fact]
    public async Task PutEdition_UnknownIsbn_Returns404()
    {
        var response = await _client.PutAsJsonAsync("/api/v1/books/editions/978-nope",
            new UpdateEditionRequest("Назва", null, 2000));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetEdition_ReturnsEdition_And404WhenUnknown()
    {
        await _client.PostAsJsonAsync("/api/v1/books", Valid("Кобзар", "978-601"));

        var found = await _client.GetAsync("/api/v1/books/editions/978-601");
        var missing = await _client.GetAsync("/api/v1/books/editions/978-missing");
        var edition = await found.Content.ReadFromJsonAsync<BookEditionResponse>();

        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal("Кобзар", edition!.Title);
        Assert.Equal(1, edition.TotalCopies);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

}
