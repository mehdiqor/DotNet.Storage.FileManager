using System.Runtime.CompilerServices;
using FileManager.Persistence;

namespace FileManager.Files;

internal static class FileCatalog
{
    internal static async IAsyncEnumerable<FileSnapshot> InScopeAsync(IMetadataStore metadata, string scope, Guid? after,
        [EnumeratorCancellation] CancellationToken ct)
    {
        const int pageSize = 100;
        while (true)
        {
            var page = await metadata.ListScopeAsync(scope, after, pageSize, ct);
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