namespace LibraryApp.Contracts;

public sealed record UpdateCopyRequest(string Isbn, string? Title = null, string? Author = null, int? Year = null);
