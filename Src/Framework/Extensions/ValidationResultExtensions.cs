using FilePorter.Domain.Exceptions;
using FluentValidation.Results;

namespace FilePorter.Framework.Extensions;

internal static class ValidationResultExtensions
{
    extension(ValidationResult validation)
    {
        internal void RequireValid()
        {
            if (validation.Errors.FirstOrDefault() is not { } failure)
                return;

            var error = Enum.TryParse<FileError>(failure.ErrorCode, out var code) ? code : FileError.InvalidUpload;
            throw new FileOperationException(error);
        }
    }
}