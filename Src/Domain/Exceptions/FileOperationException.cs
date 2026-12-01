namespace FileManager.Domain.Exceptions;

/// <summary>Stable codes that hosts can localize at their application boundary.</summary>
public enum FileError
{
    Forbidden, NotFound, Conflict, Unavailable, InvalidUpload, TooLarge, LengthMismatch, DigestMismatch,
    UnsupportedFormat, SignatureMismatch, Expired, PrivateLinksUnsupported, InvalidRange, AttachmentProtected, InvalidRequest
}

public sealed class FileOperationException(FileError code, long? resourceLength = null) : Exception(code.ToString())
{
    public FileError Code { get; } = code;
    public long? ResourceLength { get; } = resourceLength;
}