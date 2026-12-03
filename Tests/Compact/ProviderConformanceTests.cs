using System.Security.Cryptography;
using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Enums;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using static FileManager.Tests.Compact.TestHost;

namespace FileManager.Tests.Compact;

public sealed class ProviderConformanceTests
{
    private const string Binary = "application/octet-stream";
    private static readonly byte[] Data = [1, 2, 3, 4, 5];
    private static readonly byte[] Changed = [5, 4, 3, 2, 1];

    public static IEnumerable<object[]> Engines()
    {
        yield return ["Sqlite"];
        foreach (var engine in new[] { "PostgreSql", "MySql", "SqlServer", "MongoDb" })
        {
            if (Environment.GetEnvironmentVariable($"FILEPORTER_TEST_{engine.ToUpperInvariant()}") is not null)
                yield return [engine];
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Fresh_compact_catalog_supports_streams_scope_links_and_host_retention(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        await using var provider = host.Build(catalog);
        await provider.InitializeFilePorterAsync();
        await provider.InitializeFilePorterAsync();
        Assert.Equal(["files", "schema_migrations", "upload_sessions"], await catalog.ObjectsAsync());

        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        using var invalidInput = new MemoryStream(Data);
        await ErrorAsync(FileError.InvalidUpload, () =>
            service.UploadAsync(Actor, new StreamUpload(
                "invalid-name",
                "file",
                "../document.bin",
                invalidInput,
                Declaration(Data))));
        await ErrorAsync(FileError.InvalidUpload, () =>
            service.BeginAsync(Actor, new DirectUpload("invalid-title", "file", "document.bin", Declaration(Data) with
            {
                Title = "unsafe\nname"
            })));

        var first = await UploadAsync(service, "first");
        Assert.Equal(first, await UploadAsync(service, "first"));
        await ErrorAsync(FileError.Conflict, () => UploadAsync(service, "first", Changed));
        var second = await UploadAsync(service, "another");
        Assert.NotEqual(first.FileId, second.FileId);
        Assert.Equal(2, host.Storage.Keys.Count());
        Assert.Equal(2, (await service.ListAsync(Actor)).Files.Count);
        Assert.Single((await service.ListAsync(Actor, limit: 1)).Files);
        Assert.Empty((await service.ListAsync(Actor with { OwnerScope = "other" })).Files);
        await ErrorAsync(FileError.NotFound, () => service.GetAsync(Actor with { Subject = "denied" }, first.FileId));

        await using var range = await service.OpenAsync(Actor, first.FileId, range: new(1, 3));
        Assert.Equal(new byte[] { 2, 3, 4 }, await BytesAsync(range.Content));
        await ErrorAsync(FileError.InvalidRange, () => service.OpenAsync(Actor, first.FileId, range: new(3, 5)));
        var key = TestStorage.Key(await service.GetLinkAsync(Actor, first.FileId, Grace));
        var references = new Dictionary<string, Guid> { ["invoice"] = first.FileId };
        Assert.Contains(first.FileId, references.Values);
        references.Remove("invoice");
        await service.DeleteAsync(Actor, first.FileId);
        await ErrorAsync(FileError.NotFound, () => service.OpenAsync(Actor, first.FileId));
        Assert.Equal(0, await service.CleanupAsync(Actor));
        Assert.Contains(key, host.Storage.Keys);

        host.Clock.Advance(Grace + TimeSpan.FromSeconds(1));
        Assert.Equal(1, await service.CleanupAsync(Actor));
        Assert.DoesNotContain(key, host.Storage.Keys);
        Assert.Equal(second.FileId, (await service.GetAsync(Actor, second.FileId)).Id);
        Assert.Empty(host.Logs.Entries);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Presigned_targets_pin_versions_race_replay_cancel_and_clean_staging(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        await using var provider = host.Build(catalog);
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var request = new DirectUpload("direct", "file", "document.bin", Declaration(Data), Declaration(Changed));
        var session = await service.BeginAsync(Actor, request);
        var replay = await service.BeginAsync(Actor, request);
        Assert.Equal(session.SessionId, replay.SessionId);
        Assert.Equal(session.Targets, replay.Targets);
        await ErrorAsync(FileError.Conflict, () => service.BeginAsync(Actor, request with { Name = "different.bin" }));
        await ErrorAsync(FileError.NotFound, () => service.GetSessionAsync(
            Actor with { Subject = "other" },
            session.FileId,
            session.SessionId));

        var main = session.Targets.Single(target => target.Slot == RepresentationSlot.Main);
        var key = TestStorage.Key(main.Url);
        var version = host.Storage.Stage(key, Data);
        var differentVersion = host.Storage.Stage(key, Changed);
        await ErrorAsync(FileError.DigestMismatch, () => CompleteAsync(service, session, main, differentVersion));

        using var queued = new SemaphoreSlim(0);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Storage.BeforePut = async (_, ct) =>
        {
            queued.Release();
            await release.Task.WaitAsync(ct);
        };
        var first = CompleteAsync(service, session, main, version);
        await queued.WaitAsync(TimeSpan.FromSeconds(10));
        await using var competitor = provider.CreateAsyncScope();
        try
        {
            await ErrorAsync(FileError.Conflict, () => CompleteAsync(Get(competitor), session, main, version));
        }
        finally
        {
            release.TrySetResult();
        }
        var result = await first;
        host.Storage.BeforePut = null;
        Assert.Equal(result, await CompleteAsync(Get(competitor), session, main, version));
        await ErrorAsync(FileError.Conflict, () => CompleteAsync(service, session, main, differentVersion));
        await ErrorAsync(FileError.Conflict, () => CompleteAsync(service, session, main));

        var thumbnail = session.Targets.Single(target => target.Slot == RepresentationSlot.Thumbnail);
        host.Storage.Stage(TestStorage.Key(thumbnail.Url), Changed);
        await service.CancelSessionAsync(Actor, session.FileId, session.SessionId);
        await ErrorAsync(FileError.Expired, () => CompleteAsync(service, session, thumbnail));
        Assert.True((await service.GetSessionAsync(Actor, session.FileId, session.SessionId)).Canceled);
        Assert.Null((await service.GetAsync(Actor, session.FileId)).Thumbnail);

        await using var read = await service.OpenAsync(Actor, session.FileId);
        Assert.Equal(Data, await BytesAsync(read.Content));
        host.Clock.Advance(Session + WriteLease + TimeSpan.FromSeconds(1));
        host.Storage.FailNextPurge();
        var failure = await Assert.ThrowsAsync<FilePorterProviderException>(() => service.CleanupAsync(Actor));
        Assert.Equal(FileError.StorageProviderFailure, failure.Code);
        Assert.IsType<IOException>(failure.InnerException);
        Assert.Equal(1, await service.CleanupAsync(Actor));
        Assert.Single(host.Storage.Keys);
        await ErrorAsync(FileError.NotFound, () => service.GetSessionAsync(Actor, session.FileId, session.SessionId));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Cancellation_replays_stream_and_direct_upload_without_reusing_final_attempt_key(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        await using var provider = host.Build(catalog);
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var session = await service.BeginAsync(Actor, new DirectUpload(
            "direct",
            "file",
            "document.bin",
            Declaration(Data)));
        var target = Assert.Single(session.Targets);
        host.Storage.Stage(TestStorage.Key(target.Url), Data);

        foreach (var upload in new Func<CancellationToken, Task<UploadCompletionRes>>[]
        {
            ct => UploadAsync(service, "stream", ct: ct),
            ct => service.CompleteAsync(Actor, session.FileId, session.SessionId, target.Id, cancellationToken: ct)
        })
        {
            using var cancel = new CancellationTokenSource();
            var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            host.Storage.BeforePut = async (key, ct) =>
            {
                entered.SetResult(key);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            };
            var interrupted = upload(cancel.Token);
            var prior = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);
            host.Storage.BeforePut = null;

            var committed = await upload(CancellationToken.None);
            Assert.NotEqual(prior, TestStorage.Key(await service.GetLinkAsync(Actor, committed.FileId, Grace)));
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Recovery_restarts_races_and_handles_clean_and_infected_without_growing_catalog(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        Guid cleanId;
        Guid infectedId;
        await using (var initial = host.Build(catalog, scan: true))
        {
            await initial.InitializeFilePorterAsync();
            await using var scope = initial.CreateAsyncScope();
            var service = Get(scope);
            cleanId = (await UploadAsync(service, "clean")).FileId;
            infectedId = (await UploadAsync(service, "infected", Changed)).FileId;
            Assert.Equal(ScanVerdict.Unscanned, (await service.GetAsync(Actor, cleanId)).Scan);
            await using var full = await service.OpenAsync(Actor, cleanId);
            Assert.Equal(Data, await BytesAsync(full.Content));
            await using var range = await service.OpenAsync(Actor, cleanId, range: new(0, 0));
            Assert.Equal(new byte[] { 1 }, await BytesAsync(range.Content));
            await ErrorAsync(FileError.Unavailable, () => service.GetLinkAsync(Actor, cleanId, Grace));
        }

        var count = 0;
        host.Scanner.Scan = async (stream, _) =>
        {
            Interlocked.Increment(ref count);
            return new ScanResult((await BytesAsync(stream))[0] == 1 ? ScanVerdict.Clean : ScanVerdict.Infected);
        };
        await using var first = host.Build(catalog, scan: true, logging: true);
        await using var second = host.Build(catalog, scan: true, logging: true);
        var workers = new[] { Worker(first), Worker(second) };
        await Task.WhenAll(workers.Select(worker => worker.StartAsync(CancellationToken.None)));
        try
        {
            await using var scope = first.CreateAsyncScope();
            var service = Get(scope);
            await WaitAsync(async () => (await service.GetAsync(Actor, cleanId)).Scan == ScanVerdict.Clean &&
                (await service.GetAsync(Actor, infectedId)).Scan == ScanVerdict.Infected);
            Assert.Equal(2, count);
            await service.GetLinkAsync(Actor, cleanId, Grace);
            await ErrorAsync(FileError.Unavailable, () => service.OpenAsync(Actor, infectedId));
            await ErrorAsync(FileError.Unavailable, () => service.GetLinkAsync(Actor, infectedId, Grace));
            Assert.Contains(host.Logs.Entries, entry => entry.Contains("Completed Apply recovery scan", StringComparison.Ordinal));
            Assert.Equal(["files", "schema_migrations", "upload_sessions"], await catalog.ObjectsAsync());
        }
        finally
        {
            await Task.WhenAll(workers.Select(worker => worker.StopAsync(CancellationToken.None)));
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Lease_expiry_replacement_and_delete_invalidate_stale_scan_results(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        await using var provider = host.Build(catalog, scan: true, logging: false);
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var interrupted = (await UploadAsync(service, "interrupted")).FileId;
        var worker = Worker(provider);
        using var entered = new SemaphoreSlim(0);
        host.Scanner.Scan = async (_, ct) =>
        {
            entered.Release();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new ScanResult(ScanVerdict.Infected);
        };
        await worker.StartAsync(CancellationToken.None);
        Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(10)));
        await worker.StopAsync(CancellationToken.None);

        await using var restarted = host.Build(catalog, scan: true);
        host.Scanner.Scan = (_, _) => Task.FromResult(new ScanResult(ScanVerdict.Clean));
        var recovery = Worker(restarted);
        await recovery.StartAsync(CancellationToken.None);
        Assert.Equal(ScanVerdict.Unscanned, (await service.GetAsync(Actor, interrupted)).Scan);
        host.Clock.Advance(ScanLease + TimeSpan.FromSeconds(1));
        await WaitAsync(async () => (await service.GetAsync(Actor, interrupted)).Scan == ScanVerdict.Clean);
        await recovery.StopAsync(CancellationToken.None);

        foreach (var delete in new[] { false, true })
        {
            host.Scanner.Scan = (_, _) => Task.FromResult(new ScanResult(ScanVerdict.Unscanned));
            var id = (await UploadAsync(service, $"original-{delete}")).FileId;
            using var running = new SemaphoreSlim(0);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            host.Scanner.Scan = async (stream, ct) =>
            {
                if ((await BytesAsync(stream))[0] == 5)
                    return new ScanResult(ScanVerdict.Clean);
                running.Release();
                await release.Task.WaitAsync(ct);
                return new ScanResult(ScanVerdict.Infected);
            };
            await using var scanning = host.Build(catalog, scan: true);
            var active = Worker(scanning);
            await active.StartAsync(CancellationToken.None);
            try
            {
                Assert.True(await running.WaitAsync(TimeSpan.FromSeconds(10)));
                if (delete)
                    await service.DeleteAsync(Actor, id);
                else
                {
                    using var bytes = new MemoryStream(Changed);
                    await service.ReplaceStreamsAsync(
                        Actor,
                        id,
                        new StreamReplacement(Guid.NewGuid(), new(bytes, Declaration(Changed))));
                }

                release.TrySetResult();
                await Task.Delay(100);
                if (delete)
                    await ErrorAsync(FileError.NotFound, () => service.GetAsync(Actor, id));
                else
                    Assert.Equal(ScanVerdict.Clean, (await service.GetAsync(Actor, id)).Scan);
            }
            finally
            {
                release.TrySetResult();
                await active.StopAsync(CancellationToken.None);
            }
        }
        Assert.Empty(host.Logs.Entries);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Inline_optimization_uses_validated_original_and_scans_exact_published_bytes(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        var options = new MediaOptimizationOptions(new HashSet<string> { "file", "convert" },
            Conversions: [new("convert", "image/jpeg", "image/webp")]);
        var scanned = new List<byte[]>();
        host.Scanner.Scan = async (stream, _) =>
        {
            scanned.Add(await BytesAsync(stream));
            return new ScanResult(ScanVerdict.Clean);
        };
        await using var provider = host.Build(catalog, scan: true, optimization: options);
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var original = new byte[128];
        original[0] = 255;
        original[1] = 216;
        original[2] = 255;

        using (var wrongLength = new MemoryStream(original))
            await ErrorAsync(FileError.LengthMismatch, () => service.UploadAsync(Actor, new StreamUpload(
                "invalid",
                "file",
                "image.jpg",
                wrongLength,
                new("image/jpeg", original.Length - 1))));
        Assert.Empty(scanned);

        using var input = new MemoryStream(original);
        var preserved = await service.UploadAsync(Actor, new StreamUpload(
            "preserve",
            "file",
            "image.jpg",
            input,
            Declaration(original, "image/jpeg")));
        await AssertPublishedAsync(preserved.FileId, TestOptimizer.SmallerJpeg, "image/jpeg");

        var session = await service.BeginAsync(Actor, new DirectUpload(
            "convert",
            "convert",
            "image.jpg",
            Declaration(original, "image/jpeg")));
        var target = Assert.Single(session.Targets);
        host.Storage.Stage(TestStorage.Key(target.Url), original, "image/jpeg");
        await CompleteAsync(service, session, target);
        await AssertPublishedAsync(session.FileId, TestOptimizer.WebP, "image/webp");
        Assert.Equal("image.webp", (await service.GetAsync(Actor, session.FileId)).Name);

        foreach (var selector in new byte[] { 1, 2 })
        {
            var fallback = (byte[])original.Clone();
            fallback[3] = selector;
            using var source = new MemoryStream(fallback);
            var result = await service.UploadAsync(Actor, new StreamUpload(
                $"fallback{selector}",
                "file",
                "image.jpg",
                source,
                Declaration(fallback, "image/jpeg")));
            await AssertPublishedAsync(result.FileId, fallback, "image/jpeg");
        }

        async Task AssertPublishedAsync(Guid id, byte[] expected, string mediaType)
        {
            var response = await service.GetAsync(Actor, id);
            Assert.Equal(mediaType, response.MediaType);
            Assert.Equal(expected.Length, response.Length);
            Assert.Equal(ScanVerdict.Clean, response.Scan);
            Assert.Equal(expected, scanned[^1]);
            await using var content = await service.OpenAsync(Actor, id);
            Assert.Equal(expected, await BytesAsync(content.Content));
            var repository = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
            Assert.Equal(Digest(expected), (await repository.FindFileAsync(id, CancellationToken.None))?.Main?.Sha256);
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Lost_publication_response_replays_and_cleanup_preserves_the_committed_key(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        var loss = 1;
        await using var provider = host.Build(catalog, decorate: services =>
            LostResponseStore.Decorate(services, () => Interlocked.Exchange(ref loss, 0) == 1));
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var first = await UploadAsync(service, "recover");
        Assert.Equal(0, loss);
        Assert.Equal(first, await UploadAsync(service, "recover"));
        var retired = TestStorage.Key(await service.GetLinkAsync(Actor, first.FileId, Grace));
        Interlocked.Exchange(ref loss, 1);
        using var replacement = new MemoryStream(Changed);
        var current = Assert.Single(await service.ReplaceStreamsAsync(
            Actor,
            first.FileId,
            new StreamReplacement(Guid.NewGuid(), new(replacement, Declaration(Changed)))));
        Assert.Equal(0, loss);
        Assert.NotEqual(first.RepresentationId, current.RepresentationId);
        Assert.Contains(retired, host.Storage.Keys);

        host.Clock.Advance(Session + WriteLease + TimeSpan.FromSeconds(1));
        Assert.Equal(2, await service.CleanupAsync(Actor));
        Assert.DoesNotContain(retired, host.Storage.Keys);
        Assert.Single(host.Storage.Keys);
        await using var opened = await service.OpenAsync(Actor, first.FileId);
        Assert.Equal(Changed, await BytesAsync(opened.Content));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Cleanup_fences_stale_publication_before_touching_staging(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        var host = new TestHost();
        await using var provider = host.Build(catalog);
        await provider.InitializeFilePorterAsync();
        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var session = await service.BeginAsync(Actor, new DirectUpload(
            "stale",
            "file",
            "document.bin",
            Declaration(Data)));
        host.Storage.Stage(TestStorage.Key(Assert.Single(session.Targets).Url), Data);
        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var stale = await metadata.FindSessionAsync(session.SessionId, CancellationToken.None);
        Assert.NotNull(stale);

        host.Clock.Advance(Session + WriteLease + TimeSpan.FromSeconds(1));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Storage.BeforePurge = async (_, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
        };

        var cleanup = service.CleanupAsync(Actor);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var publisher = provider.CreateAsyncScope();
            var competing = publisher.ServiceProvider.GetRequiredService<IMetadataStore>();
            Assert.False(await competing.CommitAsync(
                null,
                null,
                stale,
                stale with { Canceled = true },
                CancellationToken.None));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.InRange(await cleanup, 1, 2);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Invalid_catalog_payload_uses_the_package_base_exception(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        await using var provider = new TestHost().Build(catalog);
        await provider.InitializeFilePorterAsync();

        await using var scope = provider.CreateAsyncScope();
        var service = Get(scope);
        var file = await UploadAsync(service, "corrupt-catalog");
        await catalog.CorruptFilePayloadAsync(file.FileId);

        var error = await Assert.ThrowsAnyAsync<FilePorterException>(() => service.GetAsync(Actor, file.FileId));

        Assert.IsType<FilePorterCatalogException>(error);
        Assert.Equal(FileError.InvalidCatalogData, error.Code);
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(error.InnerException);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Legacy_prefix_is_rejected_before_creating_objects(string engine)
    {
        await using var catalog = new CatalogBackend(engine);
        await catalog.CreateLegacyAsync();
        var before = await catalog.ObjectsAsync();
        await using var provider = new TestHost().Build(catalog);
        var error = await Assert.ThrowsAnyAsync<FilePorterException>(() => provider.InitializeFilePorterAsync());
        Assert.IsType<FilePorterCatalogException>(error);
        Assert.Equal(FileError.LegacyCatalog, error.Code);
        Assert.Equal(before, await catalog.ObjectsAsync());
    }

    private static IFileService Get(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IFileService>();
    private static IHostedService Worker(IServiceProvider host) => host.GetServices<IHostedService>().Single();
    private static UploadContent Declaration(
        byte[] bytes,
        string mediaType = Binary) => new(mediaType, bytes.Length, Digest(bytes));
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static async Task<UploadCompletionRes> UploadAsync(
        IFileService service,
        string key,
        byte[]? bytes = null,
        CancellationToken ct = default)
    {
        using var stream = new NonSeekableStream(bytes ?? Data);
        return await service.UploadAsync(
            Actor,
            new StreamUpload(
                key,
                "file",
                "document.bin",
                stream,
                Declaration(bytes ?? Data)),
            ct);
    }

    private static async Task<UploadCompletionRes> CompleteAsync(
        IFileService service,
        UploadSessionRes session,
        UploadTargetRes target,
        string? version = null) =>
        await service.CompleteAsync(Actor, session.FileId, session.SessionId, target.Id, version);

    private static async Task ErrorAsync(FileError expected, Func<Task> operation)
    {
        var error = await Assert.ThrowsAnyAsync<FilePorterException>(operation);
        Assert.IsType<FileOperationException>(error);
        Assert.Equal(expected, error.Code);
    }

    private static async Task<byte[]> BytesAsync(Stream stream)
    {
        using var output = new MemoryStream();
        await stream.CopyToAsync(output);
        return output.ToArray();
    }

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition())
            await Task.Delay(20, timeout.Token);
    }

    private sealed class NonSeekableStream(byte[] content) : MemoryStream(content, writable: false)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin location) => throw new NotSupportedException();
    }
}