using FileManager.Application.Contracts;
using FileManager.Application.Interfaces;

namespace FileManager.Application.Services;

internal sealed class DenyFileAccess : IFileAccessPolicy
{
    public Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}