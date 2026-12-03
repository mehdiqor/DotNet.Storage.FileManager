using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;

namespace FilePorter.Infrastructure.Services;

internal sealed class DenyFileAccess : IFileAccessPolicy
{
    public Task<bool> IsAllowedAsync(
        FileAuthorizationRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}