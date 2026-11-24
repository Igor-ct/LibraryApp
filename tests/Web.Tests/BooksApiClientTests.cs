using System.Net;
using System.Text;
using Web.Services;
using Xunit;

namespace Web.Tests;

public class BooksApiClientTests
{
    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return respond();
        }
    }

    private sealed class DownHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("connection refused");
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static BooksApiClient Client(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://api.test") });

    private static Web.Contracts.BookModel Book() =>
        new() { Isbn = "978-1", Title = "Кобзар", Author = "Шевченко", Year = 1840 };

    [Fact]
    public async Task ListAsync_ParsesItemsAndTotal_AndSendsQuery()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.OK,
            """{"items":[{"id":"C-1","isbn":"978-1","title":"Кобзар","author":"Шевченко","year":1840,"isIssued":false}],"total":1}"""));

        var result = await Client(handler).ListAsync("коб", 2, 10);

        Assert.True(result.Ok);
        Assert.Single(result.Value!.Items);
        Assert.Equal(1, result.Value.Total);
        Assert.Contains("page=2", handler.LastUri!.Query);
        Assert.Contains("pageSize=10", handler.LastUri.Query);
        Assert.Contains("search=", handler.LastUri.Query);
    }

    [Fact]
    public async Task FindAsync_NotFound_SetsNotFoundFlag()
    {
        var result = await Client(new StubHandler(() => new HttpResponseMessage(HttpStatusCode.NotFound))).FindAsync("nope");

        Assert.False(result.Ok);
        Assert.True(result.NotFound);
    }

    [Fact]
    public async Task CreateAsync_Success_ReturnsCreatedBook_AndSendsOnlyContractFields()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.Created,
            """{"id":"C-9","isbn":"978-1","title":"Кобзар","author":"Шевченко","year":1840,"isIssued":false}"""));

        var result = await Client(handler).CreateAsync(Book());

        Assert.True(result.Ok);
        Assert.Equal("C-9", result.Value!.Id);
        Assert.Contains("\"isbn\"", handler.LastBody);
        Assert.DoesNotContain("\"id\"", handler.LastBody);
    }

    [Fact]
    public async Task CreateAsync_BadRequest_ReturnsFieldErrors()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.BadRequest,
            """{"title":"One or more validation errors occurred.","status":400,"errors":{"Isbn":["ISBN обов'язковий."]}}"""));

        var result = await Client(handler).CreateAsync(Book());

        Assert.False(result.Ok);
        Assert.Equal("Дані не пройшли перевірку.", result.Message);
        Assert.Contains("Isbn", result.Errors!.Keys);
    }

    [Fact]
    public async Task UpdateAsync_Conflict_ShowsServerDetail()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.Conflict,
            """{"title":"Порушено бізнес-правило.","status":409,"detail":"ISBN вже зареєстровано."}"""));

        var model = Book();
        model.Id = "C-1";
        var result = await Client(handler).UpdateAsync(model);

        Assert.False(result.Ok);
        Assert.Equal("ISBN вже зареєстровано.", result.Message);
    }

    [Fact]
    public async Task DeleteAsync_NoContent_IsOk()
    {
        var result = await Client(new StubHandler(() => new HttpResponseMessage(HttpStatusCode.NoContent))).DeleteAsync("C-1");

        Assert.True(result.Ok);
    }

    [Fact]
    public async Task ServerError_ReturnsStatusInMessage()
    {
        var result = await Client(new StubHandler(() => new HttpResponseMessage(HttpStatusCode.InternalServerError))).ListAsync(null, 1, 10);

        Assert.False(result.Ok);
        Assert.Contains("500", result.Message);
    }

    [Fact]
    public async Task ApiUnavailable_ReturnsFriendlyMessage_NotException()
    {
        var result = await Client(new DownHandler()).ListAsync(null, 1, 10);

        Assert.False(result.Ok);
        Assert.Equal(BooksApiClient.UnavailableMessage, result.Message);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);   // «висить», доки не скасують
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new TaskCanceledException("timeout");   // так HttpClient повідомляє про власний таймаут
    }

    [Fact]
    public async Task ListAsync_SendsSortParameters()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.OK, """{"items":[],"total":0}"""));

        await Client(handler).ListAsync(null, 1, 10, "title", descending: true);

        Assert.Contains("sortBy=title", handler.LastUri!.Query);
        Assert.Contains("desc=true", handler.LastUri.Query);
    }

    [Fact]
    public async Task ListAsync_CancelledByCaller_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var task = Client(new HangingHandler()).ListAsync(null, 1, 10, ct: cts.Token);

        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task ListAsync_HttpClientTimeout_ReturnsFriendlyMessage()
    {
        var result = await Client(new TimeoutHandler()).ListAsync(null, 1, 10);

        Assert.False(result.Ok);
        Assert.Equal("Api не відповів вчасно.", result.Message);
    }

    [Fact]
    public async Task CreateAsync_SendsRequestShapeFromSharedContract()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.Created,
            """{"id":"C-1","isbn":"978-1","title":"Кобзар","author":null,"year":1840,"isIssued":false}"""));
        var model = Book();
        model.Author = "   ";   

        await Client(handler).CreateAsync(model);

        Assert.Contains("\"author\":null", handler.LastBody);
    }

    [Fact]
    public async Task UpdateAsync_IsbnOnly_SendsNullMetadata()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.OK,
            """{"id":"C-1","isbn":"978-2","title":"Інша","author":null,"year":2000,"isIssued":false}"""));
        var model = new Web.Contracts.BookModel { Id = "C-1", Isbn = "978-2", Title = null, Author = null, Year = null };

        var result = await Client(handler).UpdateAsync(model);

        Assert.True(result.Ok);
        Assert.Contains("\"isbn\":\"978-2\"", handler.LastBody);
        Assert.Contains("\"title\":null", handler.LastBody);
        Assert.Contains("\"year\":null", handler.LastBody);
    }

    [Fact]
    public async Task UpdateEditionAsync_SendsPutToEditionsEndpoint()
    {
        var handler = new StubHandler(() => Json(HttpStatusCode.OK,
            """{"isbn":"978-1","title":"Нова","author":"Автор","year":2020,"totalCopies":2,"availableCopies":2}"""));
        var model = new Web.Contracts.EditionModel { Isbn = "978-1", Title = "Нова", Author = "Автор", Year = 2020 };

        var result = await Client(handler).UpdateEditionAsync("978-1", model);

        Assert.True(result.Ok);
        Assert.EndsWith("/api/books/editions/978-1", handler.LastUri!.AbsolutePath);
        Assert.Equal("Нова", result.Value!.Title);
    }
}