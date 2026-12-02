using System.Net.Http.Headers;
using FileManager.Application.Contracts;
using FileManager.Domain.Exceptions;

namespace FileManager.Application.Services.Files;

internal static class FileRanges
{
    internal static ObjectRange? Parse(string? range, string? ifRange, long length)
    {
        if (range is null || ifRange is not null)
            return null;

        if (!RangeHeaderValue.TryParse(range, out var parsed) ||
            !parsed.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) || parsed.Ranges.Count == 0)
            throw new FileOperationException(FileError.InvalidRange, length);

        if (parsed.Ranges.Count > 1)
            return null;

        var item = parsed.Ranges.Single();
        if (length <= 0 ||
            (item.From is { } start && start >= length) ||
            (item.From is null && item.To is not > 0))
            throw new FileOperationException(FileError.InvalidRange, length);

        if (item.From is { } offset)
            return new ObjectRange(offset, Math.Min(item.To ?? length - 1, length - 1));

        var suffix = item.To.GetValueOrDefault();
        return new ObjectRange(Math.Max(0, length - suffix), length - 1);
    }
}