namespace FilePorter.Domain.Exceptions;

/// <summary>An error reported by a file operation.</summary>
public sealed class FileOperationException : FilePorterException
{
    public FileOperationException(FileError code, long? resourceLength = null) : this(code, resourceLength, null)
    {
    }

    public FileOperationException(FileError code, long? resourceLength, Exception? innerException) :
        base(code, innerException: innerException)
    {
        ResourceLength = resourceLength;
    }

    public long? ResourceLength { get; }
}