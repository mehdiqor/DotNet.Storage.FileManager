using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Interfaces.Operations;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class RepresentationOptimizer(
    IMetadataStore metadata,
    FileAccess access,
    RepresentationOptimizationRunner runner) : IRepresentationOptimizer
{
    public async Task<OptimizationPage> RunPageAsync(FileActor actor, Guid? after = null, int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await access.DemandAsync(actor, FilePermission.Maintain, actor.OwnerScope, null, null, cancellationToken);
        var page = await metadata.ListScopeAsync(actor.OwnerScope, after, limit, cancellationToken);
        var results = new List<OptimizationItem>();
        foreach (var file in page)
        {
            if (file.Upload.IsContentAnchor || file.State != FileLifecycle.Available ||
                !await access.AllowsAsync(actor, FilePermission.Maintain, file.Upload.OwnerScope, file.Id,
                    file.Upload.Purpose, cancellationToken))
                continue;
            try
            {
                results.Add(new OptimizationItem(file.Id, await RunAsync(actor, file.Id, cancellationToken)));
            }
            catch (FileOperationException exception) when (exception.Code == FileError.NotFound)
            {
            }
        }

        return new OptimizationPage(results, page.Count == limit ? page[^1].Id : null);
    }

    public async Task<OptimizationOutcome> RunAsync(FileActor actor, Guid fileId, CancellationToken cancellationToken = default)
    {
        var file = await access.FindAuthorizedAsync(metadata, actor, fileId, FilePermission.Maintain, cancellationToken);
        return await runner.RunAsync(file, RepresentationSlot.Main, cancellationToken);
    }
}