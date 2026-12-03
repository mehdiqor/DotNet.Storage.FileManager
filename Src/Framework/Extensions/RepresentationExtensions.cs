using FileManager.Application.Contracts.Files;
using FileManager.Domain.Entities;

namespace FileManager.Framework.Extensions;

internal static class RepresentationExtensions
{
    extension(Representation representation)
    {
        internal FileMiniRes ToMini(Guid fileId, string name, string? title) =>
            new(fileId, null, representation.Name ?? name, representation.Title ?? title);
    }
}