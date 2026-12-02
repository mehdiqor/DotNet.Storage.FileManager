namespace FileManager.Domain.Exceptions;

/// <summary>Stable codes that hosts can localize at their application boundary.</summary>
public enum FileError
{
    Forbidden,
    NotFound,
    Conflict,
    Unavailable,
    InvalidUpload,
    TooLarge,
    LengthMismatch,
    DigestMismatch,
    UnsupportedFormat,
    SignatureMismatch,
    Expired,
    PrivateLinksUnsupported,
    InvalidRange,
    AttachmentProtected,
    InvalidRequest
}