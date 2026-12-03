using FilePorter.Application.Contracts.Files;
using FilePorter.Domain.Entities;

namespace FilePorter.Framework.Extensions;

internal static class RepresentationExtensions
{
    extension(Representation representation)
    {
        internal FileMiniRes ToMini(Guid fileId, string name, string? title) =>
            new(fileId, null, representation.Name ?? name, representation.Title ?? title);
    }
}