using System.Net.Http.Headers;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Interfaces.Uploads;
using FileManager.Application.Services.Operations;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.Sqlite;
using FileManager.Persistence.MongoDb;
using MongoDB.Driver;
using FileManager.Persistence.Relational;
using FileManager.Storage.MinIo;
using FileManager.Storage.S3;
using FileManager.Storage.SeaweedFs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Uploads;

public sealed class UploadTests
{
    internal const string MediaType = "application/octet-stream";
    internal static readonly FileActor Actor = new("alice", "project");
    private const string MinIo = "FILEMANAGER_TEST_MINIO";
    private const string Filer = "FILEMANAGER_TEST_FILER";
    private const string Gateway = "FILEMANAGER_TEST_S3_GATEWAY";

    [StorageFact(MinIo)]
    public async Task MinIoSupportsStreamAndPrivateDirectUploads() =>
        await VerifyStoreAsync(MinIo, (files, configuration) => files.UseMinIo(configuration), true);

    [StorageFact(MinIo, "FILEMANAGER_TEST_MONGO")]
    public async Task MongoCatalogSupportsUploadAndDirectReplay() =>
        await VerifyStoreAsync(MinIo, (files, configuration) => files.UseMinIo(configuration), true, useMongo: true);

    [StorageFact(Gateway)]
    public async Task SeaweedS3GatewaySupportsStreamAndPrivateDirectUploads() =>
        await VerifyStoreAsync(Gateway, (files, configuration) => files.UseS3(configuration), true);

    [StorageFact(Filer)]
    public async Task SeaweedFilerSupportsPrivateServerStreaming() =>
        await VerifyStoreAsync(Filer, (files, configuration) => files.UseSeaweedFs(configuration), false);

    [StorageFact(MinIo, Gateway, "FILEMANAGER_TEST_MONGO")]
    public async Task MovesCommittedMongoContentFromMinIoToSeaweed()
    {
        var config = new ConfigurationManager();
        config["Endpoint"] = Environment.GetEnvironmentVariable(MinIo);
        config["AccessKey"] = "fmtestuser";
        config["SecretKey"] = "fmtestpassword";
        config["BucketName"] = $"fm-{Guid.NewGuid():N}";
        var target = S3Registration.CreateStorage(new S3Options
        {
            ServiceUrl = Environment.GetEnvironmentVariable(Gateway) ?? throw new InvalidOperationException("Set fixture endpoint."),
            AccessKey = "fmtestuser",
            SecretKey = "fmtestpassword",
            BucketName = $"fm-{Guid.NewGuid():N}",
            ForcePathStyle = true,
            StoreIdentity = "fixture-target"
        });
        using var targetLifetime = Assert.IsAssignableFrom<IDisposable>(target);
        await using var catalog = await UploadCatalog.CreateAsync(files =>
            files.UseMinIo(config).AddStorageLocation(_ => target), useMongo: true);
        await using var scope = catalog.Provider.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var source = provider.GetRequiredService<IObjectStorage>();
        await source.EnsureBucketAsync();
        await target.EnsureBucketAsync();
        var stored = await UploadGeneratedAsync(catalog.Provider, "cross-provider");
        var migration = provider.GetRequiredService<IStorageMigration>();
        var request = new StorageMigrationRequest(Guid.NewGuid(), source.Identity, target.Identity, DryRun: false);
        var moved = await migration.RunAsync(Actor, request);
        Assert.Equal(MigrationOutcome.Migrated, Assert.Single(moved.Objects).Outcome);
        Assert.Empty((await migration.RunAsync(Actor, request)).Objects);

        var snapshot = await provider.GetRequiredService<IMetadataStore>().FindAsync(stored.FileId);
        Assert.Equal(target.Identity, snapshot?.Versions.Single(blob => blob.Id == snapshot.ActiveBlobId).Store);
        await using var output = await provider.GetRequiredService<IFileManager>().Files.OpenAsync(Actor, stored.FileId, range: "bytes=-1");
        Assert.Equal(11, output.Content.ReadByte());
    }

    [Theory]
    [InlineData("image/png", null, 64, FileError.SignatureMismatch)]
    [InlineData(MediaType, null, 0, FileError.InvalidUpload)]
    [InlineData(MediaType, 65L, 64, FileError.LengthMismatch)]
    [InlineData(MediaType, null, 4000001, FileError.TooLarge)]
    public async Task RejectedInputNeverClaimsAFile(string type, long? declared, int count, FileError error)
    {
        await using var catalog = await UploadCatalog.CreateAsync(files => files.UseStorage<UnusedStorage>());
        await using var scope = catalog.Provider.CreateAsyncScope();
        var uploads = scope.ServiceProvider.GetRequiredService<IFileUploads>();
        using var source = new GeneratedStream(count);
        var request = new StreamUpload("reject", "asset", "sample.bin", source, new UploadContent(type, declared));
        Assert.Equal(error, (await Assert.ThrowsAsync<FileOperationException>(() => uploads.UploadAsync(Actor, request))).Code);

        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        Assert.Empty(await metadata.ListAsync(null, 10));
    }

    [Fact]
    public async Task BadDigestInvalidNameAndCancellationLeaveNoMetadata()
    {
        await using var catalog = await UploadCatalog.CreateAsync(files => files.UseStorage<UnusedStorage>());
        await using var scope = catalog.Provider.CreateAsyncScope();
        var uploads = scope.ServiceProvider.GetRequiredService<IFileUploads>();
        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        using var source = new GeneratedStream(256);
        var request = new StreamUpload("reject", "asset", "sample.bin", source, new UploadContent(MediaType, Sha256: new string('A', 64)));

        Assert.Equal(FileError.DigestMismatch, (await Assert.ThrowsAsync<FileOperationException>(
            () => uploads.UploadAsync(Actor, request))).Code);
        Assert.Equal(FileError.InvalidUpload, (await Assert.ThrowsAsync<FileOperationException>(
            () => uploads.UploadAsync(Actor, request with { Name = "../sample.bin" }))).Code);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => uploads.UploadAsync(Actor, request, new CancellationToken(canceled: true)));
        Assert.Empty(await metadata.ListAsync(null, 10));
    }

    private static async Task VerifyStoreAsync(string endpoint,
        Action<FileManagerBuilder, IConfiguration> register, bool supportsLinks, bool useMongo = false)
    {
        var address = Environment.GetEnvironmentVariable(endpoint);
        var config = new ConfigurationManager();
        config["Endpoint"] = address;
        config["ServiceUrl"] = address;
        config["FilerUrl"] = address;
        config["AccessKey"] = "fmtestuser";
        config["SecretKey"] = "fmtestpassword";
        config["ForcePathStyle"] = "true";
        config["BucketName"] = $"fm-{Guid.NewGuid():N}";

        await using var catalog = await UploadCatalog.CreateAsync(files => register(files, config), useMongo);
        await using var scope = catalog.Provider.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
        var uploads = scope.ServiceProvider.GetRequiredService<IFileUploads>();
        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        await storage.EnsureBucketAsync();
        Assert.True(await storage.HealthAsync());

        var tasks = new[] { UploadGeneratedAsync(catalog.Provider, "stream"), UploadGeneratedAsync(catalog.Provider, "stream") };
        var results = await Task.WhenAll(tasks);
        Assert.Equal(results[0], results[1]);

        var distinct = await UploadGeneratedAsync(catalog.Provider, "second");
        Assert.NotEqual(results[0].FileId, distinct.FileId);
        var firstFile = Assert.IsType<FileSnapshot>(await metadata.FindAsync(results[0].FileId));
        var secondFile = Assert.IsType<FileSnapshot>(await metadata.FindAsync(distinct.FileId));
        var firstBlob = Assert.Single(firstFile.Versions);
        Assert.Equal(firstBlob.Key, Assert.Single(secondFile.Versions).Key);
        Assert.NotNull(firstBlob.ContentAnchorId);

        using var changed = new GeneratedStream(20);
        Assert.Equal(FileError.Conflict, (await Assert.ThrowsAsync<FileOperationException>(() =>
            uploads.UploadAsync(Actor, new StreamUpload("stream", "asset", "sample.bin", changed, new UploadContent(MediaType))))).Code);

        await storage.CopyAsync(firstBlob.Key, "copy/sample.bin");
        var copy = Assert.IsType<StoredObject>(await storage.StatAsync("copy/sample.bin"));
        Assert.Equal(firstBlob.Length, copy.Length);
        await using (var range = await storage.OpenAsync("copy/sample.bin", new ObjectRange(5, 14), copy))
        {
            using var bytes = new MemoryStream();
            await range.Content.CopyToAsync(bytes);
            Assert.Equal(10, bytes.Length);
        }

        Assert.Single(await CollectAsync(storage.ListAsync("copy/")));
        await storage.DeleteManyAsync(["copy/sample.bin"]);
        Assert.Null(await storage.StatAsync("copy/sample.bin"));

        if (supportsLinks)
            await VerifyDirectAsync(catalog.Provider, storage);
        else
            Assert.Equal(FileError.PrivateLinksUnsupported, (await Assert.ThrowsAsync<FileOperationException>(() =>
                uploads.BeginAsync(Actor, new DirectUpload("no-links", "asset", "sample.bin", new UploadContent(MediaType))))).Code);
    }

    private static async Task VerifyDirectAsync(IServiceProvider provider, IObjectStorage storage)
    {
        UploadSessionRes session;
        using var client = new HttpClient();
        var request = new DirectUpload("direct", "asset", "photo.bin", new UploadContent(MediaType, 4), new UploadContent(MediaType, 2));
        await using (var first = provider.CreateAsyncScope())
        {
            var uploads = first.ServiceProvider.GetRequiredService<IFileUploads>();
            session = await uploads.BeginAsync(Actor, request);
            var replay = await uploads.BeginAsync(Actor, request);
            Assert.Equal(session.SessionId, replay.SessionId);
            Assert.Equal(session.Targets.Select(target => target.Id), replay.Targets.Select(target => target.Id));
        }

        var main = session.Targets.Single(target => target.Slot == RepresentationSlot.Main);
        var thumbnail = session.Targets.Single(target => target.Slot == RepresentationSlot.Thumbnail);
        await PutAsync(client, thumbnail, [1, 2]);
        await using var restarted = provider.CreateAsyncScope();
        var resumed = restarted.ServiceProvider.GetRequiredService<IFileUploads>();
        var metadata = restarted.ServiceProvider.GetRequiredService<IMetadataStore>();
        var key = $"staging/{session.FileId:N}/{session.SessionId:N}/{thumbnail.Id:N}";
        var stored = Assert.IsType<StoredObject>(await storage.StatAsync(key));
        var notice = new UploadNotice(storage.Identity, session.FileId, session.SessionId, thumbnail.Id,
            key, stored.ETag ?? throw new InvalidDataException("Expected ETag."));
        var preview = await resumed.AcceptNotificationAsync(Actor, notice);
        Assert.Equal(preview, await resumed.AcceptNotificationAsync(Actor, notice));
        Assert.Equal(FileLifecycle.Pending, (await metadata.FindAsync(session.FileId))?.State);

        await PutAsync(client, main, [1, 2, 3]);
        Assert.Equal(FileError.LengthMismatch, (await Assert.ThrowsAsync<FileOperationException>(() =>
            resumed.CompleteAsync(Actor, session.FileId, session.SessionId, main.Id))).Code);
        await PutAsync(client, main, [1, 2, 3, 4]);
        Assert.Equal(1, (await resumed.ReconcileAsync(Actor)).Completed);
        var file = Assert.IsType<FileSnapshot>(await metadata.FindAsync(session.FileId));
        Assert.Equal(FileLifecycle.Available, file.State);
        var published = file.Versions.Single(blob => blob.Id == file.ActiveBlobId);

        var reader = restarted.ServiceProvider.GetRequiredService<IFileManager>().Files;
        var link = await reader.GetLinkAsync(Actor, file.Id, TimeSpan.FromSeconds(4));
        var physical = Assert.IsType<FileSnapshot>(await metadata.FindAsync(published.ContentAnchorId ?? file.Id));
        var physicalBlob = physical.Versions.Single(blob => blob.Id == physical.ActiveBlobId);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(MetadataOutcome.Applied, (await metadata.ApplyAsync(new QuarantineVerifiedBlob(
            physical.Id, Guid.NewGuid(), physical.Revision, now, physicalBlob.Id, physicalBlob.Sha256,
            new BlobScan("fixture/v1", ScanVerdict.Infected, null, now)))).Outcome);
        Assert.Equal(FileError.Unavailable, (await Assert.ThrowsAsync<FileOperationException>(() =>
            reader.OpenAsync(Actor, file.Id))).Code);
        Assert.Equal(FileError.Unavailable, (await Assert.ThrowsAsync<FileOperationException>(() =>
            reader.GetLinkAsync(Actor, file.Id, TimeSpan.FromSeconds(4)))).Code);

        using var raw = await client.GetAsync(new UriBuilder(link) { Query = "" }.Uri);
        Assert.False(raw.IsSuccessStatusCode);
        using var signed = await client.GetAsync(link);
        Assert.True(signed.IsSuccessStatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await signed.Content.ReadAsByteArrayAsync());
        await Task.Delay(TimeSpan.FromSeconds(5));
        using var expired = await client.GetAsync(link);
        Assert.False(expired.IsSuccessStatusCode);

        var cancelled = await resumed.BeginReplacementAsync(Actor, file.Id,
            new ReplaceUpload(Guid.NewGuid(), Thumbnail: new UploadContent(MediaType, 4)));
        var cancelledTarget = Assert.Single(cancelled.Targets);
        await resumed.CancelSessionAsync(Actor, file.Id, cancelled.SessionId);
        await resumed.CancelSessionAsync(Actor, file.Id, cancelled.SessionId);
        var status = await resumed.GetSessionAsync(Actor, file.Id, cancelled.SessionId);
        Assert.True(status.Canceled);
        Assert.Null(Assert.Single(status.Targets).Url);
        await PutAsync(client, cancelledTarget, [21, 22, 23, 24]);
        Assert.Equal(FileError.Expired, (await Assert.ThrowsAsync<FileOperationException>(() =>
            resumed.CompleteAsync(Actor, file.Id, cancelled.SessionId, cancelledTarget.Id))).Code);

        var replacement = await resumed.BeginReplacementAsync(Actor, file.Id,
            new ReplaceUpload(Guid.NewGuid(), Main: new UploadContent(MediaType, 4)));
        var target = Assert.Single(replacement.Targets);
        await PutAsync(client, target, [5, 6, 7, 8]);
        await resumed.CompleteAsync(Actor, file.Id, replacement.SessionId, target.Id);
        Assert.Equal(file.ThumbnailBlobId, (await metadata.FindAsync(file.Id))?.ThumbnailBlobId);
        await using (var range = await reader.OpenAsync(Actor, file.Id, range: "bytes=1-2"))
        {
            using var bytes = new MemoryStream();
            await range.Content.CopyToAsync(bytes);
            Assert.Equal(new byte[] { 6, 7 }, bytes.ToArray());
        }
    }

    private static async Task PutAsync(HttpClient client, UploadTargetRes target, byte[] bytes)
    {
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(MediaType);
        using var result = await client.PutAsync(Assert.IsType<Uri>(target.Url, exactMatch: false), content);
        result.EnsureSuccessStatusCode();
    }

    private static async Task<List<ObjectEntry>> CollectAsync(IAsyncEnumerable<ObjectEntry> entries)
    {
        var values = new List<ObjectEntry>();
        await foreach (var entry in entries)
            values.Add(entry);
        return values;
    }

    private static async Task<UploadCompletionRes> UploadGeneratedAsync(IServiceProvider provider, string key)
    {
        await using var scope = provider.CreateAsyncScope();
        var uploads = scope.ServiceProvider.GetRequiredService<IFileUploads>();
        using var source = new GeneratedStream(3 * 1024 * 1024);
        var result = await uploads.UploadAsync(Actor, new StreamUpload(key, "asset", "sample.bin", source, new UploadContent(MediaType)));
        Assert.InRange(source.LargestBuffer, 1, 64 * 1024);
        return result;
    }

    private sealed class StorageFactAttribute : FactAttribute
    {
        public StorageFactAttribute(params string[] variables)
        {
            var missing = variables.FirstOrDefault(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)));
            if (missing is not null)
                Skip = $"Set {missing} to run the integration fixture.";
        }
    }

    private sealed class GeneratedStream(int length) : Stream
    {
        private int _remaining = length;
        internal int LargestBuffer { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            LargestBuffer = Math.Max(LargestBuffer, buffer.Length);
            var count = Math.Min(buffer.Length, _remaining);
            buffer[..count].Fill(11);
            _remaining -= count;
            return count;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

internal sealed class UploadCatalog(ServiceProvider provider, Func<Task> cleanup) : IAsyncDisposable
{
    internal ServiceProvider Provider => provider;

    internal static async Task<UploadCatalog> CreateAsync(Action<FileManagerBuilder> storage, bool useMongo = false)
    {
        var path = Path.Combine(Path.GetTempPath(), $"filemanager-upload-{Guid.NewGuid():N}.sqlite");
        var name = $"fm_upload_{Guid.NewGuid():N}";
        var client = useMongo ? new MongoClient(Environment.GetEnvironmentVariable("FILEMANAGER_TEST_MONGO")) : null;
        var provider = new ServiceCollection().AddFileManager(files =>
        {
            storage(files);
            if (client is null)
                files.UseSqlite($"Data Source={path};Pooling=false");
            else
                files.UseMongoDb(client, name);

            files.UseAuthorization<AllowFixtureActor>()
                .ConfigureUploads(options => options.Purposes.Add("asset", new UploadPurpose(4_000_000,
                    new HashSet<string> { UploadTests.MediaType, "image/png" }, ReuseVerifiedContent: true)));
        }).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var catalog = new UploadCatalog(provider, async () =>
        {
            if (client is null)
            {
                File.Delete(path);
                return;
            }

            using (client)
                await client.DropDatabaseAsync(name);
        });

        try
        {
            await using var scope = provider.CreateAsyncScope();
            if (client is null)
                await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
            else
                await scope.ServiceProvider.GetRequiredService<IMongoMetadataMigrator>().MigrateAsync();
            return catalog;
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Provider.DisposeAsync();
        await cleanup();
    }

    private sealed class AllowFixtureActor : IFileAccessPolicy
    {
        public Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(request.Actor == UploadTests.Actor);
        }
    }
}

internal sealed class UnusedStorage : IObjectStorage
{
    public string Identity => "unused";
    public bool SupportsPrivateLinks => false;
    public Task EnsureBucketAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<bool> HealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<StoredObject?> StatAsync(string key, CancellationToken cancellationToken = default, string? versionId = null) => throw new NotSupportedException();
    public Task PutAsync(string key, Stream content, long length, string mediaType, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
    public Task<StorageRead> OpenAsync(string key, ObjectRange? range = null, StoredObject? expected = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
    public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DeleteManyAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DeleteVersionAsync(string key, string versionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public IAsyncEnumerable<ObjectEntry> ListAsync(string prefix, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Uri> SignAsync(string key, ObjectLinkAccess access, DateTimeOffset expiresAt, string? mediaType = null,
        CancellationToken cancellationToken = default, string? versionId = null) => throw new NotSupportedException();
}