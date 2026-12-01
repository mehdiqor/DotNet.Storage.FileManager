using FileManager.Domain.Exceptions;
using FluentValidation;

namespace FileManager.Uploads;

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

internal sealed class UploadNameValidator : AbstractValidator<string>
{
    public UploadNameValidator()
    {
        RuleFor(name => name).Must(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
            name is not ("." or "..") && !name.Any(character => char.IsControl(character) || character is '/' or '\\'))
            .WithErrorCode(nameof(FileError.InvalidUpload));
    }
}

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
        if (!rule.MediaTypes.Contains(content.MediaType) || !FileSignature.IsKnown(content.MediaType))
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

internal static class FileSignature
{
    private static readonly HashSet<string> Formats = new(StringComparer.Ordinal)
    {
        "application/octet-stream", "application/pdf", "image/png", "image/jpeg", "image/gif", "image/webp", "video/mp4"
    };

    internal static bool IsKnown(string mediaType) => Formats.Contains(mediaType);

    internal static bool Matches(string mediaType, ReadOnlySpan<byte> prefix) => mediaType switch
    {
        "application/octet-stream" => true,
        "application/pdf" => prefix.StartsWith("%PDF-"u8),
        "image/png" => prefix.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/jpeg" => prefix.StartsWith(new byte[] { 255, 216, 255 }),
        "image/gif" => prefix.StartsWith("GIF87a"u8) || prefix.StartsWith("GIF89a"u8),
        "image/webp" => prefix.Length >= 12 && prefix[..4].SequenceEqual("RIFF"u8) && prefix[8..12].SequenceEqual("WEBP"u8),
        "video/mp4" => prefix.Length >= 12 && prefix[4..8].SequenceEqual("ftyp"u8),
        _ => false
    };
}