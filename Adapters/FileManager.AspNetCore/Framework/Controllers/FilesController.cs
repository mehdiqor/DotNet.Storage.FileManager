using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.AspNetCore.Application.Contracts;
using FileManager.AspNetCore.Application.Interfaces;
using FileManager.AspNetCore.Framework.Utilities;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FileManager.AspNetCore.Framework.Controllers;

[ApiController]
[Authorize]
[Route("files")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status403Forbidden)]
public sealed class FilesController(IFileManager files, IFileHttpActor resolver) : ControllerBase
{
    internal const string ContentRoute = "FilePorter.Content";

    [HttpGet("{fileId:guid}")]
    [EndpointSummary("Read file metadata")]
    [EndpointDescription("Returns authorized metadata for the logical ID, including pending files.")]
    [ProducesResponseType(typeof(FileRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAsync([FromRoute] Guid fileId, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Files.GetAsync(actor, fileId, cancellationToken)), cancellationToken);

    [HttpGet]
    [EndpointSummary("List files in the caller's scope")]
    [EndpointDescription("Returns a cursor page filtered by lifecycle state and optional host entity.")]
    [ProducesResponseType(typeof(FilePage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListAsync(
        [FromQuery] Guid? after, [FromQuery] int limit = 100, [FromQuery] FileLifecycle? status = null,
        [FromQuery] string? entityKind = null, [FromQuery] string? entityId = null, CancellationToken cancellationToken = default)
    {
        return await RespondAsync(async actor =>
        {
            if ((entityKind is null) != (entityId is null))
                throw new FileOperationException(FileError.InvalidRequest);
            var entity = entityKind is not null && entityId is not null ? new FileEntity(entityKind, entityId) : null;
            return Ok(await files.Files.ListAsync(actor, new FileQuery(after, limit, status, Entity: entity), cancellationToken));
        }, cancellationToken);
    }

    [HttpPost("lookup")]
    [EndpointSummary("Read metadata for several file IDs")]
    [EndpointDescription("Returns visible matches. Missing and unauthorized IDs are omitted.")]
    [ProducesResponseType(typeof(IReadOnlyList<FileRes>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetManyAsync([FromBody] FileIdsRequest request, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Files.GetManyAsync(actor, request.FileIds, cancellationToken)),
            cancellationToken);

    [HttpGet("resolve")]
    [EndpointSummary("Resolve an active storage key or digest")]
    [EndpointDescription("Returns the first authorized match in the caller's scope. Supply exactly one lookup value.")]
    [ProducesResponseType(typeof(FileRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResolveAsync([FromQuery] string? key, [FromQuery] string? sha256,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor =>
        {
            if (string.IsNullOrWhiteSpace(key) == string.IsNullOrWhiteSpace(sha256))
                throw new FileOperationException(FileError.InvalidRequest);

            var file = !string.IsNullOrWhiteSpace(key)
                ? await files.Files.FindByKeyAsync(actor, key, cancellationToken)
                : await files.Files.FindBySha256Async(actor, sha256 ?? string.Empty, cancellationToken);
            return file is null ? Error(new FileOperationException(FileError.NotFound)) : Ok(file);
        }, cancellationToken);

    [HttpGet("{fileId:guid}/content", Name = ContentRoute)]
    [EndpointSummary("Stream file content")]
    [EndpointDescription("Streams main or thumbnail content. Supports a single byte range. If-Range and multiple ranges return the full body.")]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status206PartialContent, "application/octet-stream")]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status416RangeNotSatisfiable)]
    public async Task<IActionResult> OpenAsync([FromRoute] Guid fileId,
        [FromHeader(Name = "Range")] string? range, [FromHeader(Name = "If-Range")] string? ifRange,
        [FromQuery] RepresentationSlot representation = RepresentationSlot.Main, CancellationToken cancellationToken = default) =>
        await RespondAsync(async actor => new FileDownloadResult(
            await files.Files.OpenAsync(actor, fileId, representation, range, ifRange, cancellationToken)), cancellationToken);

    [HttpGet("{fileId:guid}/link")]
    [EndpointSummary("Issue a private download link")]
    [EndpointDescription("Returns a time-limited provider URL for the authorized representation.")]
    [ProducesResponseType(typeof(SignedFileLinkRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> GetLinkAsync([FromRoute] Guid fileId, [FromQuery] int seconds = 300,
        [FromQuery] RepresentationSlot representation = RepresentationSlot.Main, CancellationToken cancellationToken = default) =>
        await RespondAsync(async actor => Ok(new SignedFileLinkRes(
            await files.Files.GetLinkAsync(actor, fileId, TimeSpan.FromSeconds(seconds), representation, cancellationToken))),
            cancellationToken);

    [HttpPost("uploads")]
    [EndpointSummary("Start a direct upload")]
    [EndpointDescription("Allocates stable staging targets for the main file and an optional thumbnail.")]
    [ProducesResponseType(typeof(UploadSessionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> BeginUploadAsync([FromBody] DirectUpload request, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Uploads.BeginAsync(actor, request, cancellationToken)), cancellationToken);

    [HttpPost("stream")]
    [EndpointSummary("Upload a file stream")]
    [EndpointDescription("Reads the request body as file bytes. Reuse the idempotency key and the same content to replay the upload.")]
    [ProducesResponseType(typeof(UploadCompletionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> UploadStreamAsync(
        [FromHeader(Name = "Idempotency-Key")] string idempotencyKey, [FromQuery] string purpose,
        [FromQuery] string name, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Uploads.UploadAsync(actor,
            new StreamUpload(idempotencyKey, purpose, name, Request.Body,
                new UploadContent(Request.ContentType ?? "application/octet-stream", Request.ContentLength)), cancellationToken)),
            cancellationToken);

    [HttpPut("{fileId:guid}/stream/{sessionId:guid}")]
    [EndpointSummary("Replace a file representation with a stream")]
    [EndpointDescription("Reads the request body as file bytes for the selected representation. Reuse the session ID and same bytes to retry.")]
    [ProducesResponseType(typeof(UploadCompletionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status410Gone)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> ReplaceStreamAsync([FromRoute] Guid fileId, [FromRoute] Guid sessionId,
        [FromQuery] RepresentationSlot representation, [FromQuery] string? name, [FromQuery] string? title,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor =>
        {
            if (!Enum.IsDefined(representation))
                throw new FileOperationException(FileError.InvalidRequest);

            var content = new StreamUploadPart(Request.Body,
                new UploadContent(Request.ContentType ?? "application/octet-stream", Request.ContentLength, Name: name, Title: title));
            var request = representation == RepresentationSlot.Main
                ? new StreamReplacement(sessionId, Main: content)
                : new StreamReplacement(sessionId, Thumbnail: content);
            var results = await files.Uploads.ReplaceStreamsAsync(actor, fileId, request, cancellationToken);
            return Ok(results[0]);
        }, cancellationToken);

    [HttpPatch("{fileId:guid}")]
    [EndpointSummary("Edit file metadata")]
    [EndpointDescription("Changes name and title. Resend the same operation ID, revision and UTC timestamp to replay an edit.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> EditAsync([FromRoute] Guid fileId, [FromBody] FileMetadataEdit request,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor =>
        {
            await files.Uploads.EditAsync(actor, fileId, request, cancellationToken);
            return NoContent();
        }, cancellationToken);

    [HttpPost("{fileId:guid}/uploads")]
    [EndpointSummary("Start a selective file replacement")]
    [EndpointDescription("Allocates upload targets for selected representations under the same logical file ID.")]
    [ProducesResponseType(typeof(UploadSessionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> ReplaceUploadAsync([FromRoute] Guid fileId, [FromBody] ReplaceUpload request,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Uploads.BeginReplacementAsync(actor, fileId, request,
            cancellationToken)), cancellationToken);

    [HttpPost("{fileId:guid}/uploads/{sessionId:guid}/{targetId:guid}/complete")]
    [EndpointSummary("Verify a direct upload target")]
    [EndpointDescription("Verifies object version, length and digest and publishes the selected representation.")]
    [ProducesResponseType(typeof(UploadCompletionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status410Gone)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> CompleteUploadAsync([FromRoute] Guid fileId, [FromRoute] Guid sessionId,
        [FromRoute] Guid targetId, [FromBody] CompleteUploadRequest request, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Uploads.CompleteAsync(actor, fileId, sessionId, targetId,
            request.ExpectedVersion, cancellationToken)), cancellationToken);

    [HttpGet("{fileId:guid}/uploads/{sessionId:guid}")]
    [EndpointSummary("Read direct upload status")]
    [EndpointDescription("Returns the current session status and links for unfinished, eligible targets.")]
    [ProducesResponseType(typeof(UploadSessionRes), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUploadSessionAsync([FromRoute] Guid fileId, [FromRoute] Guid sessionId,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Uploads.GetSessionAsync(actor, fileId, sessionId,
            cancellationToken)), cancellationToken);

    [HttpDelete("{fileId:guid}/uploads/{sessionId:guid}")]
    [EndpointSummary("Cancel a direct upload session")]
    [EndpointDescription("Stops publication of unfinished targets. Provider URLs remain valid until their expiry.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelUploadSessionAsync([FromRoute] Guid fileId, [FromRoute] Guid sessionId,
        CancellationToken cancellationToken) =>
        await RespondAsync(async actor =>
        {
            await files.Uploads.CancelSessionAsync(actor, fileId, sessionId, cancellationToken);
            return NoContent();
        }, cancellationToken);

    [HttpDelete("{fileId:guid}")]
    [EndpointSummary("Schedule a file for deletion")]
    [EndpointDescription("Hides the logical file and schedules cleanup after the configured grace period. Active host references protect the file.")]
    [ProducesResponseType(typeof(FileDeletionResult), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteAsync([FromRoute] Guid fileId, CancellationToken cancellationToken) =>
        await RespondAsync(async actor =>
        {
            var result = await files.Maintenance.DeleteAsync(actor, fileId, cancellationToken);
            return result.Outcome switch
            {
                DeletionOutcome.Scheduled => Accepted(value: result),
                DeletionOutcome.Missing => Error(new FileOperationException(FileError.NotFound)),
                DeletionOutcome.RetainedByReference => Error(new FileOperationException(FileError.AttachmentProtected)),
                _ => Error(new FileOperationException(FileError.Conflict))
            };
        }, cancellationToken);

    [HttpPost("deletions")]
    [EndpointSummary("Schedule several files for deletion")]
    [EndpointDescription("Returns an independent result for each requested ID. Missing and unauthorized IDs have the same outcome.")]
    [ProducesResponseType(typeof(IReadOnlyList<FileDeletionResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(FileErrorRes), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> DeleteManyAsync([FromBody] FileIdsRequest request, CancellationToken cancellationToken) =>
        await RespondAsync(async actor => Ok(await files.Maintenance.DeleteManyAsync(actor, request.FileIds, cancellationToken)),
            cancellationToken);

    private async Task<IActionResult> RespondAsync(Func<FileActor, Task<IActionResult>> action, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        try
        {
            return await action(await resolver.ResolveAsync(HttpContext, ct));
        }
        catch (FileOperationException exception)
        {
            return Error(exception);
        }
    }

    private IActionResult Error(FileOperationException exception)
    {
        if (exception.Code == FileError.InvalidRange && exception.ResourceLength is { } length)
        {
            Response.Headers.AcceptRanges = "bytes";
            Response.Headers.ContentRange = $"bytes */{length}";
        }

        var status = exception.Code switch
        {
            FileError.Forbidden => StatusCodes.Status403Forbidden,
            FileError.NotFound => StatusCodes.Status404NotFound,
            FileError.Unavailable or FileError.Conflict or FileError.AttachmentProtected => StatusCodes.Status409Conflict,
            FileError.Expired => StatusCodes.Status410Gone,
            FileError.TooLarge => StatusCodes.Status413PayloadTooLarge,
            FileError.InvalidRange => StatusCodes.Status416RangeNotSatisfiable,
            FileError.PrivateLinksUnsupported => StatusCodes.Status501NotImplemented,
            _ => StatusCodes.Status400BadRequest
        };
        return StatusCode(status, new FileErrorRes(exception.Code.ToString()));
    }
}