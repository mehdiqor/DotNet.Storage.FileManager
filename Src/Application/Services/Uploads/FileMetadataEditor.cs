using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FileManager.Application.Services.Uploads;

internal sealed class FileMetadataEditor(IMetadataStore metadata, FileAccess access, UploadValidation validation, ILogger<FileMetadataEditor>? logger = null)
{
    private readonly ILogger<FileMetadataEditor> _logger = logger ?? NullLogger<FileMetadataEditor>.Instance;

    internal async Task EditAsync(FileActor actor, Guid fileId, FileMetadataEdit request,
        CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Edit, cancellationToken);
        validation.ValidateName(request.Name, request.Title);
        if (request.OperationId == Guid.Empty || request.ExpectedRevision <= 0 ||
            request.OccurredAt.Offset != TimeSpan.Zero)
            throw new FileOperationException(FileError.InvalidUpload);

        if (request.ExpectedRevision > file.Revision)
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Editing file metadata {FileId}", file.Id);
        var result = await metadata.ApplyAsync(new EditFileMetadata(fileId, request.OperationId,
            request.ExpectedRevision, request.OccurredAt, request.Name, request.Title), cancellationToken);
        if (result.Outcome is not (MetadataOutcome.Applied or MetadataOutcome.Replayed))
            throw new FileOperationException(FileError.Conflict);

        _logger.LogInformation("Edited file metadata {FileId}", file.Id);
    }
}