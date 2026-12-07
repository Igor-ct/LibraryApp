using System.ComponentModel.DataAnnotations;

namespace LibraryApp.Contracts;

public sealed record UpdateEditionRequest(
    [Required(ErrorMessage = "Назва обов'язкова.")]
    [StringLength(200, ErrorMessage = "Назва не може перевищувати 200 символів.")]
    string Title,

    [StringLength(100, ErrorMessage = "Автор не може перевищувати 100 символів.")]
    string? Author,

    [Range(1000, 9999, ErrorMessage = "Рік має бути чотирицифровим.")]
    int Year);
