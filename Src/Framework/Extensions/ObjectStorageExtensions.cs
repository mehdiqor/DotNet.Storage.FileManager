using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Exceptions;

namespace FilePorter.Framework.Extensions;

internal static class ObjectStorageExtensions
{
    extension(IObjectStorage storage)
    {
        internal void RequirePrivateLinks()
        {
            if (!storage.SupportsPrivateLinks)
                throw new FileOperationException(FileError.PrivateLinksUnsupported);
        }

        internal async Task<StoredObject> StatVerifiedAsync(Representation representation, CancellationToken ct)
        {
            var expected = representation.Object;
            var stored = await storage.StatAsync(representation.Key, ct, expected.VersionId);
            if (stored is null || stored.Length != expected.Length || expected.ETag is { } tag && stored.ETag != tag)
                throw new FileOperationException(FileError.Unavailable);

            return stored;
        }
    }
}