using FilePorter.Application.Interfaces;
using FilePorter.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Tests.Compact;

internal sealed class LostResponseStore(IMetadataStore inner, Func<bool> loseResponse) : IMetadataStore
{
    internal static void Decorate(IServiceCollection services, Func<bool> loseResponse)
    {
        var index = services.ToList().FindIndex(entry => entry.ServiceType == typeof(IMetadataStore));
        var existing = services[index].ImplementationFactory ?? throw new InvalidOperationException();
        services[index] = ServiceDescriptor.Scoped<IMetadataStore>(provider =>
            new LostResponseStore((IMetadataStore)existing(provider), loseResponse));
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default) =>
        await inner.InitializeAsync(cancellationToken);

    public async Task<CatalogFile?> FindFileAsync(Guid id, CancellationToken ct) => await inner.FindFileAsync(id, ct);

    public async Task<UploadSession?> FindSessionAsync(
        Guid id,
        CancellationToken ct) => await inner.FindSessionAsync(id, ct);

    public async Task<UploadSession?> FindUploadAsync(string identity, CancellationToken ct) =>
        await inner.FindUploadAsync(identity, ct);

    public async Task<IReadOnlyList<CatalogFile>> ListAsync(
        string scope,
        Guid? after,
        int limit,
        CancellationToken ct) =>
        await inner.ListAsync(scope, after, limit, ct);

    public async Task<IReadOnlyList<CatalogFile>> DueScansAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken ct) =>
        await inner.DueScansAsync(now, limit, ct);

    public async Task<IReadOnlyList<CatalogFile>> DueDeletionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken ct) =>
        await inner.DueDeletionsAsync(scope, now, limit, ct);

    public async Task<IReadOnlyList<UploadSession>> DueSessionsAsync(
        string scope,
        DateTimeOffset now,
        int limit,
        CancellationToken ct) =>
        await inner.DueSessionsAsync(scope, now, limit, ct);

    public async Task<bool> CommitAsync(
        CatalogFile? originalFile,
        CatalogFile? file,
        UploadSession? originalSession,
        UploadSession? session,
        CancellationToken ct)
    {
        var committed = await inner.CommitAsync(originalFile, file, originalSession, session, ct);
        if (committed && originalFile is not null && file is not null && file.Main != originalFile.Main &&
            originalSession is not null && session is not null && loseResponse())
            throw new IOException("Injected lost response after successful publication.");

        return committed;
    }
}