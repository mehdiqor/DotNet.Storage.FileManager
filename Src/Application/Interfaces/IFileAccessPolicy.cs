using FilePorter.Application.Contracts;

namespace FilePorter.Application.Interfaces;

/// <summary>SDK authorization hook. Decisions about host identities and privileged operations belong here.</summary>
public interface IFileAccessPolicy
{
    Task<bool> IsAllowedAsync(
        FileAuthorizationRequest request,
        CancellationToken cancellationToken = default);
}