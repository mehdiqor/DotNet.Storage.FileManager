using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Import;
using FileManager.Application.Services.Import;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Interfaces.Import;

public interface IHistoricalFileImport
{
    Task<PreparedHistoricalFile> VerifyAsync(
        FileActor actor,
        HistoricalFile record,
        long maximumBytes,
        CancellationToken cancellationToken = default);

    Task<MetadataOutcome> StageAsync(
        IMetadataStore transaction,
        FileActor actor,
        PreparedHistoricalFile prepared,
        CancellationToken cancellationToken = default);
}