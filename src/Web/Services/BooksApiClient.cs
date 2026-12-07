using System.Net;
using System.Text.Json;
using LibraryApp.Contracts;
using Web.Contracts;

namespace Web.Services;

public sealed class BooksApiClient(HttpClient http)
{
    public const string UnavailableMessage = "Api недоступний. Перевірте, чи запущено src/Api.";

    public Task<ApiResult<PagedResponse<BookResponse>>> ListAsync(
        string? search, int page, int pageSize,
        string? sortBy = null, bool descending = false, CancellationToken ct = default)
    {
        var url = $"api/v1/books?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search.Trim())}";
        if (!string.IsNullOrWhiteSpace(sortBy))
            url += $"&sortBy={Uri.EscapeDataString(sortBy)}&desc={(descending ? "true" : "false")}";
        return SendAsync<PagedResponse<BookResponse>>(HttpMethod.Get, url, null, ct);
    }

    public Task<ApiResult<BookResponse>> FindAsync(string id, CancellationToken ct = default) =>
        SendAsync<BookResponse>(HttpMethod.Get, $"api/v1/books/{Uri.EscapeDataString(id)}", null, ct);

    public Task<ApiResult<BookResponse>> CreateAsync(BookModel model, CancellationToken ct = default) =>
        SendAsync<BookResponse>(HttpMethod.Post, "api/v1/books", model.ToRequest(), ct);

    public async Task<ApiResult> CreateBatchAsync(BookModel model, int count, CancellationToken ct = default) =>
        await SendAsync<List<BookResponse>>(HttpMethod.Post, $"api/v1/books/batch?count={count}", model.ToRequest(), ct);

    public Task<ApiResult<BookResponse>> UpdateAsync(BookModel model, CancellationToken ct = default) =>
        SendAsync<BookResponse>(HttpMethod.Put, $"api/v1/books/{Uri.EscapeDataString(model.Id)}", model.ToUpdateCopyRequest(), ct);

    public Task<ApiResult<BookEditionResponse>> FindEditionAsync(string isbn, CancellationToken ct = default) =>
        SendAsync<BookEditionResponse>(HttpMethod.Get, $"api/v1/books/editions/{Uri.EscapeDataString(isbn)}", null, ct);

    public Task<ApiResult<BookEditionResponse>> UpdateEditionAsync(string isbn, EditionModel model, CancellationToken ct = default) =>
        SendAsync<BookEditionResponse>(HttpMethod.Put, $"api/v1/books/editions/{Uri.EscapeDataString(isbn)}", model.ToRequest(), ct);

    public async Task<ApiResult> DeleteAsync(string id, CancellationToken ct = default) =>
        await SendAsync<object>(HttpMethod.Delete, $"api/v1/books/{Uri.EscapeDataString(id)}", null, ct);

    public async Task<ApiResult> DeleteByIsbnAsync(string isbn, CancellationToken ct = default) =>
        await SendAsync<object>(HttpMethod.Delete, $"api/v1/books/isbn/{Uri.EscapeDataString(isbn)}", null, ct);
    public async Task<ApiResult> IssueAsync(string id, CancellationToken ct = default) =>
        await SendAsync<object>(HttpMethod.Post, $"api/v1/books/{Uri.EscapeDataString(id)}/issue", null, ct);

    public async Task<ApiResult> ReturnAsync(string id, CancellationToken ct = default) =>
        await SendAsync<object>(HttpMethod.Post, $"api/v1/books/{Uri.EscapeDataString(id)}/return", null, ct);

    public Task<ApiResult<PagedResponse<BookEditionResponse>>> ListEditionsAsync(
    string? search, int page, int pageSize, string sortBy, bool desc, CancellationToken ct = default)
    {
        var url = $"api/v1/books/editions?page={page}&pageSize={pageSize}&sortBy={Uri.EscapeDataString(sortBy)}&desc={desc}";
        if (!string.IsNullOrWhiteSpace(search))
            url += $"&search={Uri.EscapeDataString(search.Trim())}";

        return SendAsync<PagedResponse<BookEditionResponse>>(HttpMethod.Get, url, null, ct);
    }

    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body);

            using var response = await http.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
            {
                T? value = default;
                if (response.StatusCode != HttpStatusCode.NoContent && typeof(T) != typeof(object))
                    value = await response.Content.ReadFromJsonAsync<T>(ct);
                return new ApiResult<T> { Ok = true, Value = value };
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
                return Fail<T>("Запис не знайдено, можливо, його вже видалили.", notFound: true);

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var problem = await TryReadAsync<ValidationProblemResponse>(response, ct);
                return Fail<T>("Дані не пройшли перевірку.", errors: problem?.Errors);
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                var problem = await TryReadAsync<ProblemResponse>(response, ct);
                return Fail<T>(problem?.Detail ?? problem?.Title ?? "Операцію не можна виконати в поточному стані.");
            }

            return Fail<T>($"Сервер повернув {(int)response.StatusCode}.");
        }
        catch (HttpRequestException)
        {
            return Fail<T>(UnavailableMessage);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail<T>("Api не відповів вчасно.");
        }
        catch (JsonException)
        {
            return Fail<T>("Api повернув відповідь у неочікуваному форматі.");
        }
    }

    private static ApiResult<T> Fail<T>(string message, Dictionary<string, string[]>? errors = null, bool notFound = false) =>
        new() { Ok = false, Message = message, Errors = errors, NotFound = notFound };

    private static async Task<TBody?> TryReadAsync<TBody>(HttpResponseMessage response, CancellationToken ct) where TBody : class
    {
        try { return await response.Content.ReadFromJsonAsync<TBody>(ct); }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }
}
