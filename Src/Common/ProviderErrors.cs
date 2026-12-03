using FilePorter.Domain.Exceptions;

namespace FilePorter.Common;

internal static class ProviderErrors
{
    internal static bool ShouldWrap(Exception exception) =>
        exception is not (FilePorterException or OperationCanceledException or OutOfMemoryException or
            StackOverflowException or AccessViolationException);

    internal static T Run<T>(FileError code, Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (Exception exception) when (ShouldWrap(exception))
        {
            throw new FilePorterProviderException(code, exception);
        }
    }

    internal static void Run(FileError code, Action operation)
    {
        try
        {
            operation();
        }
        catch (Exception exception) when (ShouldWrap(exception))
        {
            throw new FilePorterProviderException(code, exception);
        }
    }

    internal static async Task<T> RunAsync<T>(FileError code, Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (ShouldWrap(exception))
        {
            throw new FilePorterProviderException(code, exception);
        }
    }

    internal static async Task RunAsync(FileError code, Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception exception) when (ShouldWrap(exception))
        {
            throw new FilePorterProviderException(code, exception);
        }
    }
}