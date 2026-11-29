using Api.Validation;
using Core.Abstractions;
using Core.Domain;
using Core.Services;
using LibraryApp.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Api.Endpoints;

public static class BookEndpoints
{
    private static readonly string[] SortKeys = ["id", "isbn", "title", "author", "year", "status"];
    private static readonly string[] EditionSortKeys = ["isbn", "title", "author", "year", "copies"];

    private static BookResponse ToResponse(this BookCopy b) =>
        new(b.Id, b.Isbn, b.Title, b.Author, b.Year, b.IsIssued);

    private static ProblemHttpResult NotFoundCopy(string id) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Примірник не знайдено.",
            detail: $"Примірник з id={id} не знайдено.");

    private static ProblemHttpResult NotFoundEdition(string isbn) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Видання не знайдено.",
            detail: $"Видання з ISBN {isbn} не знайдено.");

    public static void MapBooks(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/books").WithTags("Books");

        var delayMs = app.Environment.IsDevelopment() ? app.Configuration.GetValue<int>("Debug:DelayMs") : 0;
        if (delayMs > 0)
        {
            group.AddEndpointFilter(async (context, next) =>
            {
                await Task.Delay(delayMs, context.HttpContext.RequestAborted);
                return await next(context);
            });
        }

        group.MapGet("/", Results<Ok<PagedResponse<BookResponse>>, ValidationProblem> (
            string? author, string? search, string? sortBy, bool? desc, int? page, int? pageSize, ILibraryStore store) =>
        {
            var p = page ?? 1;
            var size = pageSize ?? 20;
            var key = (sortBy ?? "id").ToLowerInvariant();

            var errors = new Dictionary<string, string[]>();
            if (p < 1) errors["page"] = ["page має бути не менше 1."];
            if (size is < 1 or > 100) errors["pageSize"] = ["pageSize має бути від 1 до 100."];
            if (!SortKeys.Contains(key)) errors["sortBy"] = [$"sortBy має бути одним із: {string.Join(", ", SortKeys)}."];
            if (errors.Count > 0) return TypedResults.ValidationProblem(errors);

            var query = store.List().AsEnumerable();

            if (!string.IsNullOrWhiteSpace(author))
                query = query.Where(b => b.Author?.Contains(author, StringComparison.OrdinalIgnoreCase) ?? false);

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(b =>
                    b.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (b.Author?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || b.Isbn.Contains(search, StringComparison.OrdinalIgnoreCase));

            var filtered = Sort(query, key, desc ?? false).ToList();

            var items = filtered.Skip((p - 1) * size).Take(size).Select(b => b.ToResponse()).ToList();
            return TypedResults.Ok(new PagedResponse<BookResponse>(items, filtered.Count));
        });

        group.MapGet("/editions", Results<Ok<PagedResponse<BookEditionResponse>>, ValidationProblem> (
            string? search, string? sortBy, bool? desc, int? page, int? pageSize, ILibraryStore store) =>
        {
            var p = page ?? 1;
            var size = pageSize ?? 20;
            var key = (sortBy ?? "title").ToLowerInvariant();

            var errors = new Dictionary<string, string[]>();
            if (p < 1) errors["page"] = ["page має бути не менше 1."];
            if (size is < 1 or > 100) errors["pageSize"] = ["pageSize має бути від 1 до 100."];
            if (!EditionSortKeys.Contains(key)) errors["sortBy"] = [$"sortBy має бути одним із: {string.Join(", ", EditionSortKeys)}."];
            if (errors.Count > 0) return TypedResults.ValidationProblem(errors);

            var editions = store.List()
                .GroupBy(b => b.Isbn, StringComparer.Ordinal)
                .Select(g =>
                {
                    var first = g.First();
                    var total = g.Count();
                    var available = g.Count(c => !c.IsIssued);
                    return new BookEditionResponse(g.Key, first.Title, first.Author, first.Year, total, available);
                });

            if (!string.IsNullOrWhiteSpace(search))
                editions = editions.Where(e =>
                    e.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (e.Author?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || e.Isbn.Contains(search, StringComparison.OrdinalIgnoreCase));

            var sorted = SortEditions(editions, key, desc ?? false).ToList();
            var items = sorted.Skip((p - 1) * size).Take(size).ToList();

            return TypedResults.Ok(new PagedResponse<BookEditionResponse>(items, sorted.Count));
        });

        group.MapGet("/editions/{isbn}", Results<Ok<BookEditionResponse>, ProblemHttpResult> (string isbn, ILibraryStore store) =>
        {
            var key = isbn.Trim().ToUpperInvariant();
            var copies = store.List()
                .Where(b => string.Equals(b.Isbn, key, StringComparison.Ordinal))
                .ToList();

            if (copies.Count == 0) return NotFoundEdition(key);

            var first = copies[0];
            return TypedResults.Ok(new BookEditionResponse(
                first.Isbn,
                first.Title,
                first.Author,
                first.Year,
                copies.Count,
                copies.Count(c => !c.IsIssued)));
        });

        group.MapPut("/editions/{isbn}", Results<Ok<BookEditionResponse>, ProblemHttpResult> (
            string isbn, UpdateEditionRequest request, ILibraryStore store) =>
        {
            var key = isbn.Trim().ToUpperInvariant();
            if (!store.UpdateEdition(key, request.Title, request.Author, request.Year))
                return NotFoundEdition(key);

            var copies = store.List()
                .Where(b => string.Equals(b.Isbn, key, StringComparison.Ordinal))
                .ToList();

            var first = copies[0];
            return TypedResults.Ok(new BookEditionResponse(
                first.Isbn,
                first.Title,
                first.Author,
                first.Year,
                copies.Count,
                copies.Count(c => !c.IsIssued)));
        })
        .AddEndpointFilter<ValidationFilter<UpdateEditionRequest>>()
        .ProducesValidationProblem();

        group.MapGet("/{id}", Results<Ok<BookResponse>, ProblemHttpResult> (string id, ILibraryStore store) =>
            store.GetById(id) is { } book
                ? TypedResults.Ok(book.ToResponse())
                : NotFoundCopy(id));

        group.MapPost("/", Created<BookResponse> (SaveBookRequest request, LendingService service) =>
        {
            var created = service.AddBook(request.Isbn, request.Title, request.Year, request.Author);
            return TypedResults.Created($"/api/v1/books/{created.Id}", created.ToResponse());
        })
        .AddEndpointFilter<ValidationFilter<SaveBookRequest>>()
        .ProducesValidationProblem();

        group.MapPost("/batch", Results<Created<List<BookResponse>>, ValidationProblem> (
            SaveBookRequest request, int? count, LendingService service) =>
        {
            var n = count ?? 1;
            if (n is < 1 or > 100)
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["count"] = ["count має бути від 1 до 100."]
                });

            var created = new List<BookResponse>(n);
            for (var i = 0; i < n; i++)
            {
                created.Add(service.AddBook(request.Isbn, request.Title, request.Year, request.Author).ToResponse());
            }

            return TypedResults.Created("/api/v1/books", created);
        })
        .AddEndpointFilter<ValidationFilter<SaveBookRequest>>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id}", Results<Ok<BookResponse>, ProblemHttpResult, ValidationProblem> (
            string id, UpdateCopyRequest request, ILibraryStore store) =>
        {
            if (store.GetById(id) is not { } existing) return NotFoundCopy(id);

            var normalizedIsbn = request.Isbn.Trim().ToUpperInvariant();
            var hasMetadata = !string.IsNullOrWhiteSpace(request.Title)
                              || !string.IsNullOrWhiteSpace(request.Author)
                              || request.Year.HasValue;

            BookCopy replacement;
            if (!hasMetadata)
            {
                var matches = store.Find(b => string.Equals(b.Isbn, normalizedIsbn, StringComparison.Ordinal));
                var targetEdition = matches.Count > 0 ? matches[0] : null;
                if (targetEdition is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["Isbn"] = [$"Видання з ISBN {normalizedIsbn} не існує. Щоб створити нове видання, заповніть назву та рік."]
                    });
                }

                replacement = BookCopy.Create(id, targetEdition.Isbn, targetEdition.Title, targetEdition.Year, targetEdition.Author, existing.IsIssued);
            }
            else
            {
                var author = string.IsNullOrWhiteSpace(request.Author) ? null : request.Author.Trim();
                replacement = BookCopy.Create(id, normalizedIsbn, request.Title!, request.Year!.Value, author, existing.IsIssued);
            }

            store.Update(replacement);
            return TypedResults.Ok(replacement.ToResponse());
        })
        .AddEndpointFilter<ValidationFilter<UpdateCopyRequest>>()
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id}", Results<NoContent, ProblemHttpResult> (string id, ILibraryStore store) =>
            store.Remove(id) ? TypedResults.NoContent() : NotFoundCopy(id));

        group.MapDelete("/isbn/{isbn}", Results<NoContent, ProblemHttpResult> (string isbn, ILibraryStore store) =>
            store.RemoveByIsbn(isbn) ? TypedResults.NoContent() : NotFoundEdition(isbn.Trim().ToUpperInvariant()))
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id}/issue", Results<Ok<BookResponse>, ProblemHttpResult> (string id, LendingService service) =>
        {
            if (service.Find(id) is null) return NotFoundCopy(id);
            service.IssueCopy(id);
            return TypedResults.Ok(service.Find(id)!.ToResponse());
        }).ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id}/return", Results<Ok<BookResponse>, ProblemHttpResult> (string id, LendingService service) =>
        {
            if (service.Find(id) is null) return NotFoundCopy(id);
            service.ReturnCopy(id);
            return TypedResults.Ok(service.Find(id)!.ToResponse());
        }).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IOrderedEnumerable<BookCopy> Sort(IEnumerable<BookCopy> source, string key, bool descending)
    {
        IOrderedEnumerable<BookCopy> By<TKey>(Func<BookCopy, TKey> selector, IComparer<TKey>? comparer = null) =>
            descending ? source.OrderByDescending(selector, comparer) : source.OrderBy(selector, comparer);

        return (key switch
        {
            "isbn" => By(b => b.Isbn, StringComparer.Ordinal),
            "title" => By(b => b.Title, StringComparer.OrdinalIgnoreCase),
            "author" => By(b => b.Author ?? "", StringComparer.OrdinalIgnoreCase),
            "year" => By(b => b.Year),
            "status" => By(b => b.IsIssued),
            _ => By(b => b.Id, StringComparer.Ordinal)
        }).ThenBy(b => b.Id, StringComparer.Ordinal);
    }

    private static IOrderedEnumerable<BookEditionResponse> SortEditions(
        IEnumerable<BookEditionResponse> source, string key, bool descending)
    {
        IOrderedEnumerable<BookEditionResponse> By<TKey>(Func<BookEditionResponse, TKey> selector, IComparer<TKey>? comparer = null) =>
            descending ? source.OrderByDescending(selector, comparer) : source.OrderBy(selector, comparer);

        return (key switch
        {
            "isbn" => By(e => e.Isbn, StringComparer.Ordinal),
            "author" => By(e => e.Author ?? "", StringComparer.OrdinalIgnoreCase),
            "year" => By(e => e.Year),
            "copies" => By(e => e.TotalCopies),
            _ => By(e => e.Title, StringComparer.OrdinalIgnoreCase)
        }).ThenBy(e => e.Isbn, StringComparer.Ordinal);
    }
}
