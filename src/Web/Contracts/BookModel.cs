using System.ComponentModel.DataAnnotations;
using LibraryApp.Contracts;

namespace Web.Contracts;

public sealed class BookModel : IValidatableObject
{
    public string Id { get; set; } = "";

    [Required(ErrorMessage = "ISBN обов'язковий."), StringLength(20, ErrorMessage = "ISBN: до 20 символів.")]
    public string Isbn { get; set; } = "";

    [StringLength(200, ErrorMessage = "Назва: до 200 символів.")]
    public string? Title { get; set; } = "";

    [StringLength(100, ErrorMessage = "Автор: до 100 символів.")]
    public string? Author { get; set; }

    public int? Year { get; set; }

    public bool IsIssued { get; set; }

    public bool HasMetadata =>
        !string.IsNullOrWhiteSpace(Title)
        || !string.IsNullOrWhiteSpace(Author)
        || Year.HasValue;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var isEdit = !string.IsNullOrWhiteSpace(Id);
        if (!isEdit || HasMetadata)
        {
            if (string.IsNullOrWhiteSpace(Title))
                yield return new ValidationResult("Назва обов'язкова.", [nameof(Title)]);

            if (Year is null or < 1000 or > 9999)
                yield return new ValidationResult("Рік має бути чотирицифровим.", [nameof(Year)]);
        }
    }

    public static BookModel From(BookResponse r) =>
        new() { Id = r.Id, Isbn = r.Isbn, Title = r.Title, Author = r.Author, Year = r.Year, IsIssued = r.IsIssued };

    public SaveBookRequest ToRequest() =>
        new(Isbn, Title ?? "", string.IsNullOrWhiteSpace(Author) ? null : Author, Year ?? 0);

    public UpdateCopyRequest ToUpdateCopyRequest() =>
        HasMetadata
            ? new(Isbn, Title, string.IsNullOrWhiteSpace(Author) ? null : Author, Year)
            : new(Isbn);
}

public sealed class EditionModel
{
    public string Isbn { get; set; } = "";

    [Required(ErrorMessage = "Назва обов'язкова."), StringLength(200, ErrorMessage = "Назва: до 200 символів.")]
    public string Title { get; set; } = "";

    [StringLength(100, ErrorMessage = "Автор: до 100 символів.")]
    public string? Author { get; set; }

    [Range(1000, 9999, ErrorMessage = "Рік має бути чотирицифровим.")]
    public int Year { get; set; }

    public int TotalCopies { get; set; }

    public static EditionModel From(BookEditionResponse r) =>
        new() { Isbn = r.Isbn, Title = r.Title, Author = r.Author, Year = r.Year, TotalCopies = r.TotalCopies };

    public UpdateEditionRequest ToRequest() =>
        new(Title, string.IsNullOrWhiteSpace(Author) ? null : Author, Year);
}

public sealed record ValidationProblemResponse(string? Title, Dictionary<string, string[]>? Errors);

public sealed record ProblemResponse(string? Title, string? Detail);
