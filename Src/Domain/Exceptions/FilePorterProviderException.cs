namespace FilePorter.Domain.Exceptions;

/// <summary>A metadata or object-storage provider failed while serving a FilePorter operation.</summary>
public sealed class FilePorterProviderException(
    FileError code,
    Exception innerException) : FilePorterException(code, innerException: innerException);