namespace FilePorter.Domain.Exceptions;

/// <summary>An incompatible, unsupported, or invalid persisted catalog.</summary>
public sealed class FilePorterCatalogException(
    FileError code,
    Exception? innerException = null) : FilePorterException(code, Describe(code), innerException)
{
    private static string Describe(FileError code) => code switch
    {
        FileError.LegacyCatalog => "The selected prefix contains a legacy or unrecognized FilePorter catalog.",
        FileError.UnsupportedCatalogVersion => "The FilePorter catalog version is unsupported.",
        FileError.UnsupportedCatalogTopology => "The metadata deployment does not support the required catalog transactions.",
        FileError.InvalidCatalogData => "The FilePorter catalog contains invalid data.",
        _ => code.ToString()
    };
}