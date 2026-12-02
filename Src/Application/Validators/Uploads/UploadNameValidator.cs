using FileManager.Domain.Exceptions;
using FluentValidation;

namespace FileManager.Application.Validators.Uploads;

internal sealed class UploadNameValidator : AbstractValidator<string>
{
    public UploadNameValidator()
    {
        RuleFor(name => name).Must(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
            name is not ("." or "..") && !name.Any(character => char.IsControl(character) || character is '/' or '\\'))
            .WithErrorCode(nameof(FileError.InvalidUpload));
    }
}