using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Exceptions;
using FluentValidation;

namespace FileManager.Application.Validators.Uploads;

internal sealed class UploadContentValidator : AbstractValidator<UploadContent>
{
    public UploadContentValidator()
    {
        RuleFor(content => content.MediaType).NotEmpty().WithErrorCode(nameof(FileError.UnsupportedFormat));
        RuleFor(content => content.DeclaredLength).GreaterThan(0).When(content => content.DeclaredLength.HasValue)
            .WithErrorCode(nameof(FileError.InvalidUpload));
        RuleFor(content => content.Sha256).Must(value => value is { Length: 64 } && value.All(Uri.IsHexDigit))
            .When(content => content.Sha256 is not null).WithErrorCode(nameof(FileError.DigestMismatch));
    }
}