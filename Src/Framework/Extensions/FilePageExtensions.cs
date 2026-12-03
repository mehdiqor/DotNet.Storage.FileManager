using FilePorter.Application.Contracts.Files;

namespace FilePorter.Framework.Extensions;

internal static class FilePageExtensions
{
    extension(IReadOnlyList<FileRes> files)
    {
        internal FilePage ToPage(Guid? cursor) => new(files, cursor);
    }
}