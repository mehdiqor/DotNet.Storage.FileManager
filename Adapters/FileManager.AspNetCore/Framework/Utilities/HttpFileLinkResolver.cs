using FileManager.Application.Interfaces.Files;
using FileManager.AspNetCore.Framework.Controllers;
using FileManager.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace FileManager.AspNetCore.Framework.Utilities;

internal sealed class HttpFileLinkResolver(IHttpContextAccessor requests, LinkGenerator links) : IFileLinkResolver
{
    public string? Resolve(Guid fileId, RepresentationSlot slot) =>
        requests.HttpContext is { } context
            ? links.GetPathByName(context, FilesController.ContentRoute, new { fileId, representation = slot })
            : null;
}