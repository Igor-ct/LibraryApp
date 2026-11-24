using System.Collections.Generic;
using Core.Domain;

namespace Core.Abstractions;

public interface ILibraryStore
{
    IReadOnlyList<BookCopy> List();
    BookCopy? GetById(string id);
    void Add(BookCopy item);
    void Update(BookCopy item);
    bool Remove(string id);
    IReadOnlyList<BookCopy> Find(System.Func<BookCopy, bool> predicate);

    bool RemoveByIsbn(string isbn)
    {
        var ids = List()
            .Where(b => string.Equals(b.Isbn, isbn, StringComparison.Ordinal))
            .Select(b => b.Id)
            .ToList();

        if (ids.Count == 0) return false;

        foreach (var id in ids)
            Remove(id);

        return true;
    }

    bool UpdateEdition(string isbn, string title, string? author, int year)
    {
        var key = isbn.Trim().ToUpperInvariant();
        var copies = List()
            .Where(b => string.Equals(b.Isbn, key, StringComparison.Ordinal))
            .ToList();

        if (copies.Count == 0) return false;

        var normalizedAuthor = string.IsNullOrWhiteSpace(author) ? null : author.Trim();
        foreach (var copy in copies)
        {
            var updated = BookCopy.Create(copy.Id, key, title, year, normalizedAuthor, copy.IsIssued);
            Update(updated);
        }

        return true;
    }
}