namespace FilePorter.Domain.Exceptions;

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
    InvalidRequest,
    InvalidConfiguration,
    LegacyCatalog,
    UnsupportedCatalogVersion,
    UnsupportedCatalogTopology,
    InvalidCatalogData,
    MetadataProviderFailure,
    StorageProviderFailure
}