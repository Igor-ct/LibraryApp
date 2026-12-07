namespace LibraryApp.Contracts;

public sealed record BookEditionResponse(
    string Isbn,
    string Title,
    string? Author,
    int Year,
    int TotalCopies,
    int AvailableCopies);
