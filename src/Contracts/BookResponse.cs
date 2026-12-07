namespace LibraryApp.Contracts;

public sealed record BookResponse(string Id, string Isbn, string Title, string? Author, int Year, bool IsIssued);
