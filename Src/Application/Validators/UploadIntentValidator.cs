using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using FluentValidation;

namespace FilePorter.Application.Validators;

internal sealed class UploadIntentValidator : AbstractValidator<(string Key, string Name, string? Title, bool HasContent)>
{
    public UploadIntentValidator()
    {
        RuleFor(value => value.Key)
            .NotEmpty()
            .MaximumLength(200)
            .Must(key => key is not null && !key.Any(char.IsControl))
            .WithErrorCode(nameof(FileError.InvalidUpload));

        RuleFor(value => value.Title)
            .Must(UploadNamingRules.IsValidTitle)
            .WithErrorCode(nameof(FileError.InvalidUpload));

        RuleFor(value => value.HasContent)
            .Equal(true)
            .WithErrorCode(nameof(FileError.InvalidUpload));

        RuleFor(value => value.Name)
            .Must(UploadNamingRules.IsValidName)
            .WithErrorCode(nameof(FileError.InvalidUpload));
    }
}