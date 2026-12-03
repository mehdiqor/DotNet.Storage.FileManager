using FilePorter.Application.Interfaces;
using FilePorter.Common;
using FilePorter.Domain.Entities;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Infrastructure.Repositories;

internal sealed class GuardedMetadataStore(IServiceProvider services)
{
    private const FileError Failure = FileError.MetadataProviderFailure;
    private IMetadataStore? _store;

    private IMetadataStore Store => _store ??= services.GetService<IMetadataStore>()
        ?? throw new FilePorterConfigurationException("Register FilePorter before using the catalog.");

    internal async Task InitializeAsync(CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.InitializeAsync(ct));

    internal async Task<CatalogFile?> FindFileAsync(Guid id, CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.FindFileAsync(id, ct));

    internal async Task<UploadSession?> FindSessionAsync(Guid id, CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.FindSessionAsync(id, ct));

    internal async Task<UploadSession?> FindUploadAsync(string identity, CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.FindUploadAsync(identity, ct));

    internal async Task<IReadOnlyList<CatalogFile>> ListAsync(string scope, Guid? after, int limit, CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.ListAsync(scope, after, limit, ct));

    internal async Task<IReadOnlyList<CatalogFile>> DueScansAsync(DateTimeOffset now, int limit, CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.DueScansAsync(now, limit, ct));

    internal async Task<IReadOnlyList<CatalogFile>> DueDeletionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.DueDeletionsAsync(scope, now, limit, ct));

    internal async Task<IReadOnlyList<UploadSession>> DueSessionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.DueSessionsAsync(scope, now, limit, ct));

    internal async Task<bool> CommitAsync(
        CatalogFile? originalFile,
        CatalogFile? file,
        UploadSession? originalSession,
        UploadSession? session,
        CancellationToken ct) =>
        await ProviderErrors.RunAsync(Failure, () => Store.CommitAsync(originalFile, file, originalSession, session, ct));
}