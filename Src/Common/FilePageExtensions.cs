using FilePorter.Application.Contracts;

namespace FilePorter.Common;

internal static class FilePageExtensions
{
    extension(IReadOnlyList<FileRes> files)
    {
        internal FilePage ToPage(Guid? cursor) => new(files, cursor);
    }
}