using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Validators.Uploads;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;

namespace FilePorter.Application.Services.Uploads;

internal sealed class UploadValidation(FileUploadOptions options)
{
    private readonly UploadContentValidator _content = new();
    private readonly UploadIntentValidator _intent = new();

    internal void ValidateIntent(
        string key,
        string name,
        string? title,
        UploadContent? main,
        UploadContent? thumbnail,
        string purpose)
    {
        _intent.Validate((key, name, title, main is not null || thumbnail is not null)).RequireValid();
        var policy = GetPurpose(purpose);

        if (main is not null)
            ValidateContent(main, policy);

        if (thumbnail is not null)
            ValidateContent(thumbnail, policy);
    }

    internal UploadPurpose GetPurpose(string purpose)
    {
        if (!options.Purposes.TryGetValue(purpose, out var rule) || rule.MaximumBytes <= 0)
            throw new FileOperationException(FileError.InvalidUpload);

        return rule;
    }

    internal void ValidateContent(UploadContent content, UploadPurpose rule)
    {
        _content.Validate(content).RequireValid();
        var mediaType = content.MediaType;
        var knownFormat = MediaFormatCatalog.IsKnown(mediaType) || options.CustomSignatures.ContainsKey(mediaType);

        if (!rule.MediaTypes.Contains(mediaType) || !knownFormat)
            throw new FileOperationException(FileError.UnsupportedFormat);

        if (content.DeclaredLength > rule.MaximumBytes)
            throw new FileOperationException(FileError.TooLarge);
    }
}