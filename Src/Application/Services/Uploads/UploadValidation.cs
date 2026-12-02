using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Validators.Uploads;
using FileManager.Domain.Exceptions;

namespace FileManager.Application.Services.Uploads;

internal sealed class UploadValidation(FileUploadOptions options)
{
    private readonly UploadContentValidator _content = new();
    private readonly UploadNameValidator _name = new();

    internal UploadPurpose GetPurpose(string purpose)
    {
        if (!options.Purposes.TryGetValue(purpose, out var rule) || rule.MaximumBytes <= 0)
            throw new FileOperationException(FileError.InvalidUpload);

        return rule;
    }

    internal void ValidateName(string name, string? title = null)
    {
        Demand(_name.Validate(name));
        if (title is { } value && (value.Length > 512 || value.Any(char.IsControl)))
            throw new FileOperationException(FileError.InvalidUpload);
    }

    internal void ValidateContent(UploadContent content, UploadPurpose rule)
    {
        Demand(_content.Validate(content));
        if (content.Name is { } name)
            ValidateName(name, content.Title);
        else if (content.Title is { } title && (title.Length > 512 || title.Any(char.IsControl)))
            throw new FileOperationException(FileError.InvalidUpload);
        if (!rule.MediaTypes.Contains(content.MediaType) || (!MediaFormatCatalog.IsKnown(content.MediaType) && !options.CustomSignatures.ContainsKey(content.MediaType)))
            throw new FileOperationException(FileError.UnsupportedFormat);
        if (content.DeclaredLength > rule.MaximumBytes)
            throw new FileOperationException(FileError.TooLarge);
    }

    private static void Demand(FluentValidation.Results.ValidationResult validation)
    {
        if (validation.Errors.FirstOrDefault() is { } failure)
            throw new FileOperationException(Enum.Parse<FileError>(failure.ErrorCode));
    }
}