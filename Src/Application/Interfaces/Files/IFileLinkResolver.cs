using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Files;

/// <summary>Provides a host-owned content URL for file metadata.</summary>
public interface IFileLinkResolver
{
    string? Resolve(Guid fileId, RepresentationSlot slot);
}