namespace FilePorter.Domain.Exceptions;

/// <summary>An error reported by a file operation.</summary>
public sealed class FileOperationException(
    FileError code,
    long? resourceLength = null) : FilePorterException(code)
{
    public long? ResourceLength { get; } = resourceLength;
}