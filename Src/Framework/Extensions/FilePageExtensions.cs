using FileManager.Application.Contracts.Files;

namespace FileManager.Framework.Extensions;

internal static class FilePageExtensions
{
    extension(IReadOnlyList<FileRes> files)
    {
        internal FilePage ToPage(Guid? cursor) => new(files, cursor);
    }
}