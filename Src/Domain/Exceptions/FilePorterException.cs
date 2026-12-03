namespace FilePorter.Domain.Exceptions;

/// <summary>Base type for errors reported by FilePorter and its adapters.</summary>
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