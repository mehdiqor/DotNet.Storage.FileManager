namespace FilePorter.Domain.Exceptions;

public sealed class FilePorterProviderException(
    FileError code,
    Exception innerException) : FilePorterException(code, innerException: innerException);