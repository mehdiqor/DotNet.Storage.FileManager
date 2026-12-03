using FluentValidation;
using FileManager.Domain.Exceptions;

namespace FileManager.Application.Validators.Uploads;

internal sealed class UploadIntentValidator : AbstractValidator<(string Key, string? Title, bool HasContent)>
{
    public UploadIntentValidator()
    {
        RuleFor(value => value.Key).NotEmpty().MaximumLength(200).Must(key => key is not null && !key.Any(char.IsControl))
            .WithErrorCode(nameof(FileError.InvalidUpload));
        RuleFor(value => value.Title).Must(title => title is null || title.Length <= 512 && !title.Any(char.IsControl))
            .WithErrorCode(nameof(FileError.InvalidUpload));
        RuleFor(value => value.HasContent).Equal(true).WithErrorCode(nameof(FileError.InvalidUpload));
    }
}