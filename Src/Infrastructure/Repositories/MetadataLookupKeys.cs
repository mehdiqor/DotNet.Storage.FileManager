using System.Security.Cryptography;
using System.Text.Json;

namespace FileManager.Infrastructure.Repositories;

/// <summary>Builds portable index keys from logical metadata. Providers maintain these in the same commit as the file.</summary>
public static class MetadataLookupKeys
{
    public static string For(string ownerScope, MetadataLookup filter) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { ownerScope, Filter = filter with { Digest = filter.Digest?.ToUpperInvariant() } })));

    public static IEnumerable<string> For(FileSnapshot file)
    {
        if (file.Upload.IsContentAnchor)
            yield break;

        var scope = file.Upload.OwnerScope;
        yield return For(scope, new MetadataLookup(Status: file.State));

        foreach (var reference in file.References)
        {
            yield return For(scope, new MetadataLookup(Reference: reference));
            yield return For(scope, new MetadataLookup(Reference: reference with { Slot = string.Empty }));
        }

        foreach (var blob in file.Versions)
        {
            if (blob.Id != file.ActiveBlobId && blob.Id != file.ThumbnailBlobId)
                continue;

            yield return For(scope, new MetadataLookup(StorageKey: blob.Key));
            yield return For(scope, new MetadataLookup(Digest: blob.Sha256));
        }
    }
}