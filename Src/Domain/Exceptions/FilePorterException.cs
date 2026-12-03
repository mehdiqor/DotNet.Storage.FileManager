namespace FilePorter.Domain.Exceptions;

public abstract class FilePorterException : Exception
{
    protected FilePorterException(
        FileError code,
        string? message = null,
        Exception? innerException = null) : base(message ?? code.ToString(), innerException)
    {
        Code = code;
    }

    /// <summary>A stable error code for host handling and localization.</summary>
    public FileError Code { get; }
}