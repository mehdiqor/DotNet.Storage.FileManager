using Microsoft.Extensions.Logging;

namespace FilePorter.Infrastructure.Services;

internal sealed record FilePorterLogging(bool Enabled);

internal sealed class FilePorterLog<T>(FilePorterLogging options, ILogger<T>? logger = null)
{
    internal void Start(string operation, Guid? fileId = null, Guid? sessionId = null)
    {
        if (options.Enabled)
            logger?.LogInformation(
                "Starting {Operation} for file {FileId}, session {SessionId}",
                operation,
                fileId,
                sessionId);
    }

    internal void Done(string operation, Guid? fileId = null, Guid? sessionId = null)
    {
        if (options.Enabled)
            logger?.LogInformation(
                "Completed {Operation} for file {FileId}, session {SessionId}",
                operation,
                fileId,
                sessionId);
    }

    internal void Read(string operation, Guid? fileId = null, Guid? sessionId = null)
    {
        if (options.Enabled)
            logger?.LogDebug(
                "Reading {Operation} for file {FileId}, session {SessionId}",
                operation,
                fileId,
                sessionId);
    }

    internal void WorkerFailure()
    {
        if (options.Enabled)
            logger?.LogWarning("The FilePorter recovery scan iteration failed");
    }
}