namespace LibraryApp.Contracts;

public sealed record SaveBookRequest(string Isbn, string Title, string? Author, int Year);
