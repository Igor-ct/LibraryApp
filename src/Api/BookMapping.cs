using Core.Domain;
using LibraryApp.Contracts;

namespace Api;

public static class BookMapping
{
    public static BookResponse ToResponse(this BookCopy b) =>
        new(b.Id, b.Isbn, b.Title, b.Author, b.Year, b.IsIssued);
}
