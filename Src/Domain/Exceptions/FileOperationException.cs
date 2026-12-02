namespace FileManager.Domain.Exceptions;

public sealed class FileOperationException(FileError code, long? resourceLength = null) : Exception(code.ToString())
{
    public FileError Code { get; } = code;
    public long? ResourceLength { get; } = resourceLength;
}