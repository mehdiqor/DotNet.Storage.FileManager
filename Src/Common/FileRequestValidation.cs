using FilePorter.Domain.Exceptions;
using FluentValidation;

namespace FilePorter.Common;

internal static class FileRequestValidation
{
    private static readonly InlineValidator<int> Limit = new()
    {
        validator => validator.RuleFor(limit => limit)
            .InclusiveBetween(1, 1000)
            .WithErrorCode(nameof(FileError.InvalidRequest))
    };

    private static readonly InlineValidator<Guid> Replacement = new()
    {
        validator => validator.RuleFor(id => id)
            .NotEmpty()
            .WithErrorCode(nameof(FileError.InvalidUpload))
    };

    internal static void ValidateLimit(int limit) => Limit.Validate(limit).RequireValid();

    internal static string ReplacementKey(Guid id)
    {
        Replacement.Validate(id).RequireValid();
        return id.ToString("N");
    }
}