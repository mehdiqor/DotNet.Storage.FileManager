using System.Globalization;

namespace FileManager.Application.Services.Operations;

internal sealed record OptimizationObjectKey(Guid WorkId, Guid LeaseToken, long CreatedAtTicks)
{
    internal string Format(Guid fileId, Guid blobId) =>
        $"objects/{fileId:N}/optimized/{WorkId:N}/{LeaseToken:N}/{CreatedAtTicks}/{blobId:N}";

    internal static OptimizationObjectKey? Parse(string key)
    {
        var parts = key.Split('/');
        if (parts.Length != 7 || parts[0] != "objects" || parts[2] != "optimized")
            return null;

        if (!Guid.TryParseExact(parts[3], "N", out var workId) ||
            !Guid.TryParseExact(parts[4], "N", out var leaseToken) ||
            !long.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out var created))
            return null;

        return new OptimizationObjectKey(workId, leaseToken, created);
    }
}