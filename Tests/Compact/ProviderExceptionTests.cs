using System.Net;
using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using FileManager.Persistence.Sqlite.Framework.Extensions;
using FileManager.Storage.S3.Framework.Extensions;
using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static FileManager.Tests.Compact.TestHost;

namespace FileManager.Tests.Compact;

public sealed class ProviderExceptionTests
{
    [Fact]
    public async Task SQLite_initialization_preserves_the_original_driver_failure()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "files.db");
        var services = new ServiceCollection();
        services.AddSingleton<IObjectStorage>(new TestStorage());
        services.AddFilePorter(options => options.UseSqlite($"Data Source={path};Pooling=False"));
        await using var container = services.BuildServiceProvider();

        var failure = await Assert.ThrowsAsync<FilePorterProviderException>(() => container.InitializeFilePorterAsync());

        Assert.Equal(FileError.MetadataProviderFailure, failure.Code);
        Assert.IsType<SqliteException>(failure.InnerException);
    }

    [Fact]
    public async Task SQLite_read_failure_is_classified_as_a_metadata_failure()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        await using var container = new TestHost().Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();
        var file = await UploadAsync(files);
        await catalog.DropFilesAsync();

        var failure = await Assert.ThrowsAsync<FilePorterProviderException>(() => files.GetAsync(Actor, file.FileId));

        Assert.Equal(FileError.MetadataProviderFailure, failure.Code);
        Assert.IsType<SqliteException>(failure.InnerException);
    }

    [Fact]
    public async Task S3_failure_during_upload_preserves_the_original_driver_failure()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        var original = new AmazonS3Exception("Injected S3 service failure.") { StatusCode = HttpStatusCode.ServiceUnavailable };
        using var client = new FailingS3Client(original);
        var services = new ServiceCollection();
        services.AddFilePorter(options =>
        {
            catalog.Register(options);
            options.UseS3(client, "private-files")
                .UseAuthorization<TestPolicy>()
                .ConfigureUploads(upload => upload.Purposes.Add(
                    "file",
                    new(1024, new HashSet<string> { "application/octet-stream" })));
        });
        await using var container = services.BuildServiceProvider();
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();

        var failure = await Assert.ThrowsAsync<FilePorterProviderException>(() => UploadAsync(files));

        Assert.Equal(FileError.StorageProviderFailure, failure.Code);
        Assert.Same(original, failure.InnerException);
    }

    [Fact]
    public async Task Storage_cancellation_is_exposed_as_the_original_cancellation()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        var host = new TestHost();
        var original = new OperationCanceledException("Injected storage cancellation.");
        host.Storage.BeforePut = (_, _) => throw original;
        await using var container = host.Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();

        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UploadAsync(files));

        Assert.Same(original, canceled);
    }

    [Fact]
    public async Task Existing_FilePorter_exception_from_storage_is_not_wrapped_again()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        var host = new TestHost();
        var original = new FileOperationException(FileError.Unavailable);
        host.Storage.BeforePut = (_, _) => throw original;
        await using var container = host.Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();

        var failure = await Assert.ThrowsAsync<FileOperationException>(() => UploadAsync(files));

        Assert.Same(original, failure);
    }

    [Fact]
    public async Task Download_reads_and_disposal_preserve_original_storage_failures()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        var host = new TestHost();
        await using var container = host.Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();
        var file = await UploadAsync(files);

        var readFailure = new IOException("Injected storage read failure.");
        var disposeFailure = new IOException("Injected storage response disposal failure.");
        var response = new FailingResponse(disposeFailure);
        host.Storage.OpenRead = _ => new StorageRead(new FailingReadStream(readFailure), response);
        var download = await files.OpenAsync(Actor, file.FileId);

        var syncFailure = Assert.Throws<FilePorterProviderException>(() => download.Content.Read(new byte[1], 0, 1));
        Assert.Equal(FileError.StorageProviderFailure, syncFailure.Code);
        Assert.Same(readFailure, syncFailure.InnerException);

        var asyncFailure = await Assert.ThrowsAsync<FilePorterProviderException>(async () =>
            await download.Content.ReadExactlyAsync(new byte[1]));
        Assert.Same(readFailure, asyncFailure.InnerException);

        var disposal = await Assert.ThrowsAsync<FilePorterProviderException>(async () => await download.DisposeAsync());
        Assert.Equal(FileError.StorageProviderFailure, disposal.Code);
        Assert.Same(disposeFailure, disposal.InnerException);
    }

    [Fact]
    public async Task Download_stream_cancellation_is_exposed_as_the_original_cancellation()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        var host = new TestHost();
        await using var container = host.Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();
        var file = await UploadAsync(files);

        var original = new OperationCanceledException("Injected stream cancellation.");
        host.Storage.OpenRead = _ => new StorageRead(new FailingReadStream(original));
        await using var download = await files.OpenAsync(Actor, file.FileId);

        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await download.Content.ReadExactlyAsync(new byte[1]));

        Assert.Same(original, canceled);
    }

    [Fact]
    public async Task CopyToAsync_keeps_the_caller_destination_error_unchanged()
    {
        await using var catalog = new CatalogBackend("Sqlite");
        await using var container = new TestHost().Build(catalog);
        await container.InitializeFilePorterAsync();
        await using var scope = container.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();
        var file = await UploadAsync(files);
        await using var download = await files.OpenAsync(Actor, file.FileId);

        var original = new IOException("Injected destination write failure.");
        using var destination = new FailingDestination(original);
        var failure = await Assert.ThrowsAsync<IOException>(() => download.Content.CopyToAsync(destination));

        Assert.Same(original, failure);
    }

    private static async Task<UploadCompletionRes> UploadAsync(IFileService files)
    {
        using var content = new MemoryStream([1, 2, 3]);
        return await files.UploadAsync(Actor, new StreamUpload(
            "provider-error",
            "file",
            "file.bin",
            content,
            new UploadContent("application/octet-stream")));
    }

    private sealed class FailingS3Client(AmazonS3Exception failure) :
        AmazonS3Client("test-key", "test-secret", RegionEndpoint.USEast1)
    {
        public override async Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
            GetObjectMetadataRequest request,
            CancellationToken cancellationToken = default) =>
            await Task.FromException<GetObjectMetadataResponse>(failure);
    }

    private sealed class FailingReadStream(Exception failure) : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw failure;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            await ValueTask.FromException<int>(failure);
    }

    private sealed class FailingDestination(IOException failure) : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            await ValueTask.FromException(failure);
    }

    private sealed class FailingResponse(IOException failure) : IDisposable
    {
        public void Dispose() => throw failure;
    }
}