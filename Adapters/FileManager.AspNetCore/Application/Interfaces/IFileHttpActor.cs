using FileManager.Application.Contracts;
using Microsoft.AspNetCore.Http;

namespace FileManager.AspNetCore.Application.Interfaces;

/// <summary>Maps the authenticated host request to an SDK actor.</summary>
public interface IFileHttpActor
{
    Task<FileActor> ResolveAsync(HttpContext context, CancellationToken cancellationToken);
}