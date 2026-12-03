using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using FilePorter.Infrastructure.Services;

namespace FilePorter.Application.Contracts;

/// <summary>Owns both the content stream and the underlying provider response.</summary>
public sealed class StorageRead(Stream content, IDisposable? response = null) : IAsyncDisposable
{
    public Stream Content { get; } = content;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Content.DisposeAsync();
        }
        finally
        {
            response?.Dispose();
        }
    }

    internal StorageRead WithProviderErrorHandling() =>
        new(new GuardedStorageStream(Content), response is null ? null : new GuardedResponse(response));

    private sealed class GuardedResponse(IDisposable response) : IDisposable
    {
        public void Dispose() => ProviderErrors.Run(FileError.StorageProviderFailure, response.Dispose);
    }
}