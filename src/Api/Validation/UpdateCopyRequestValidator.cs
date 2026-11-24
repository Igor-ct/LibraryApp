using FluentValidation;
using LibraryApp.Contracts;

namespace Api.Validation;

public sealed class UpdateCopyRequestValidator : AbstractValidator<UpdateCopyRequest>
{
    public UpdateCopyRequestValidator()
    {
        RuleFor(x => x.Isbn)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("ISBN обов'язковий.")
            .MaximumLength(20).WithMessage("ISBN: до 20 символів.");

        When(HasMetadata, () =>
        {
            RuleFor(x => x.Title)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("Назва обов'язкова.")
                .MaximumLength(200).WithMessage("Назва: до 200 символів.");

            RuleFor(x => x.Author)
                .MaximumLength(100).WithMessage("Автор: до 100 символів.");

            RuleFor(x => x.Year)
                .NotNull().WithMessage("Рік видання обов'язковий.")
                .Must(y => y is >= 1000 && y <= DateTime.Now.Year)
                .WithMessage(_ => $"Рік має бути від 1000 до {DateTime.Now.Year}.");
        });
    }

    private static bool HasMetadata(UpdateCopyRequest x) =>
        !string.IsNullOrWhiteSpace(x.Title)
        || !string.IsNullOrWhiteSpace(x.Author)
        || x.Year.HasValue;
}
