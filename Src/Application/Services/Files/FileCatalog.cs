using System.Runtime.CompilerServices;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Files;

internal static class FileCatalog
{
    internal static async IAsyncEnumerable<FileSnapshot> InScopeAsync(IMetadataStore metadata, string scope, Guid? after,
        [EnumeratorCancellation] CancellationToken ct, MetadataLookup? filter = null)
    {
        const int pageSize = 100;
        while (true)
        {
            var page = filter is null
                ? await metadata.ListScopeAsync(scope, after, pageSize, ct)
                : await metadata.ListMatchingAsync(scope, filter, after, pageSize, ct);
            foreach (var file in page)
            {
                if (!file.Upload.IsContentAnchor && file.Upload.OwnerScope == scope)
                    yield return file;
            }

            if (page.Count < pageSize)
                yield break;

            after = page[^1].Id;
        }
    }
}