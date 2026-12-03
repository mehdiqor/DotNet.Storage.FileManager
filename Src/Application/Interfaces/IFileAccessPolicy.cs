using FilePorter.Application.Contracts;

namespace FilePorter.Application.Interfaces;

public interface IFileAccessPolicy
{
    Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default);
}