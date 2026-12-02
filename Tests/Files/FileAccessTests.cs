using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using FileManager.Application.Contracts.Files;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.AspNetCore.Application.Contracts;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.Relational;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Files;

public sealed class FileAccessTests
{
    [Fact]
    public async Task HttpAndSdkAgreeOnRangesAvailabilityAndAccess()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        var fileId = await FileSdkFixture.UploadAsync(sdk, "ranges", payload, "نمونه data.bin");
        using var allowed = fixture.Client(FileSdkFixture.Alice);
        using var other = fixture.Client(FileSdkFixture.Bob);

        var meta = await allowed.GetFromJsonAsync<FileRes>($"/files/{fileId}");
        Assert.Equal(fileId, meta?.Content?.Id);
        Assert.Equal(payload.Length, meta?.Length);
        var path = $"/files/{fileId}/content";
        using var full = await allowed.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal(payload, await full.Content.ReadAsByteArrayAsync());
        Assert.Equal("نمونه data.bin", full.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.True(full.Headers.CacheControl?.Private);
        Assert.True(full.Headers.CacheControl?.NoStore);
        Assert.Contains("bytes", full.Headers.AcceptRanges);

        await VerifyRangeAsync(allowed, path, "bytes=1-2", HttpStatusCode.PartialContent, [2, 3], "bytes 1-2/5");
        await VerifyRangeAsync(allowed, path, "bytes=3-", HttpStatusCode.PartialContent, [4, 5], "bytes 3-4/5");
        await VerifyRangeAsync(allowed, path, "bytes=-1", HttpStatusCode.PartialContent, [5], "bytes 4-4/5");
        await VerifyRangeAsync(allowed, path, "bytes=0-0,2-2", HttpStatusCode.OK, payload);
        await VerifyRangeAsync(allowed, path, "bytes=2-3", HttpStatusCode.OK, payload, ifRange: "\"previous\"");

        using var badRange = await RequestAsync(allowed, path, "bytes=20-");
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, badRange.StatusCode);
        Assert.Equal("bytes */5", badRange.Content.Headers.ContentRange?.ToString());
        var error = await Assert.ThrowsAsync<FileOperationException>(() =>
            sdk.Files.OpenAsync(FileSdkFixture.Alice, fileId, range: "bytes=20-"));
        Assert.Equal(FileError.InvalidRange, error.Code);
        Assert.Equal(5, error.ResourceLength);

        using var forbidden = await other.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        Assert.Equal(nameof(FileError.NotFound), (await forbidden.Content.ReadFromJsonAsync<FileErrorRes>())?.Code);
        Assert.False(await sdk.Files.ExistsAsync(FileSdkFixture.Bob, fileId));
        var digest = Convert.ToHexString(SHA256.HashData(payload));
        Assert.Null(await sdk.Files.FindBySha256Async(FileSdkFixture.Bob, digest));
        using var hiddenDigest = await other.GetAsync($"/files/resolve?sha256={digest}");
        Assert.Equal(HttpStatusCode.NotFound, hiddenDigest.StatusCode);
        Assert.Equal(fileId, (await allowed.GetFromJsonAsync<FileRes>($"/files/resolve?sha256={digest}"))?.Id);
        using var lookup = await other.PostAsJsonAsync("/files/lookup", new FileIdsRequest([fileId, Guid.NewGuid()]));
        Assert.Empty(await lookup.Content.ReadFromJsonAsync<FileRes[]>() ?? []);
    }

    [Fact]
    public async Task StreamRoutesPublishAndSelectivelyReplaceWithReplay()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        using var http = fixture.Client(FileSdkFixture.Alice);
        using var upload = new HttpRequestMessage(HttpMethod.Post, "/files/stream?purpose=asset&name=main.bin")
        {
            Content = new ByteArrayContent([1, 2, 3])
        };
        upload.Headers.Add("Idempotency-Key", "http-stream");
        using var uploaded = await http.SendAsync(upload);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var original = Assert.IsType<UploadCompletionRes>(await uploaded.Content.ReadFromJsonAsync<UploadCompletionRes>());

        var session = Guid.NewGuid();
        var replacement = $"/files/{original.FileId}/stream/{session}?representation=Thumbnail&name=cover.bin&title=Cover";
        using var first = await http.PutAsync(replacement, new ByteArrayContent([4, 5]));
        using var replay = await http.PutAsync(replacement, new ByteArrayContent([4, 5]));
        using var changed = await http.PutAsync(replacement, new ByteArrayContent([4, 6]));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(await first.Content.ReadFromJsonAsync<UploadCompletionRes>(),
            await replay.Content.ReadFromJsonAsync<UploadCompletionRes>());

        var metadata = Assert.IsType<FileRes>(await http.GetFromJsonAsync<FileRes>($"/files/{original.FileId}"));
        Assert.Equal("Cover", metadata.Thumbnail?.Title);
        Assert.Equal("cover.bin", metadata.Thumbnail?.Name);
        var thumbnail = Assert.IsType<string>(metadata.Thumbnail?.Url);
        Assert.Equal(new byte[] { 4, 5 }, await http.GetByteArrayAsync(thumbnail));
        Assert.Equal(new byte[] { 1, 2, 3 }, await http.GetByteArrayAsync($"/files/{original.FileId}/content"));
    }

    [Fact]
    public async Task CompetingReplacementsOfAnEmptySlotCommitOneCompleteSet()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var seed = fixture.Services.CreateAsyncScope();
        var sdk = seed.ServiceProvider.GetRequiredService<IFileManager>();
        var ids = await Task.WhenAll(
            FileSdkFixture.UploadAsync(sdk, "competition-first", [11]),
            UploadInSeparateScopeAsync());

        var reference = new HostReference("invoice", "competing", "proof");
        await Task.WhenAll(ids.Select(id => Task.Run(async () =>
        {
            await using var worker = fixture.Services.CreateAsyncScope();
            var connection = worker.ServiceProvider.GetRequiredService<SqliteConnection>();
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var enlisted = worker.ServiceProvider.GetRequiredService<IRelationalMetadataStore>().Enlist(transaction);
            await worker.ServiceProvider.GetRequiredService<IFileManager>().References
                .ReplaceAsync(enlisted, FileSdkFixture.Alice, reference, [id]);
            await transaction.CommitAsync();
        })));

        var result = await sdk.Files.ListAsync(FileSdkFixture.Alice, new FileQuery(LinkedTo: reference));
        Assert.Contains(Assert.Single(result.Files).Id, ids);

        async Task<Guid> UploadInSeparateScopeAsync()
        {
            await using var second = fixture.Services.CreateAsyncScope();
            return await FileSdkFixture.UploadAsync(second.ServiceProvider.GetRequiredService<IFileManager>(),
                "competition-second", [22]);
        }
    }

    [Fact]
    public async Task AttachRollbackReplaceAndEntityDeletionAreStagedWithHost()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var sdk = services.GetRequiredService<IFileManager>();
        var store = services.GetRequiredService<IRelationalMetadataStore>();
        var one = await FileSdkFixture.UploadAsync(sdk, "reference-one", [1]);
        var two = await FileSdkFixture.UploadAsync(sdk, "reference-two", [2]);
        var reference = new HostReference("invoice", "1", "attachment");

        await Assert.ThrowsAsync<ArgumentException>(() => sdk.References.AttachAsync(store, FileSdkFixture.Alice, one, reference));
        var connection = services.GetRequiredService<SqliteConnection>();
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE host_invoice(id INT PRIMARY KEY)";
            await create.ExecuteNonQueryAsync();
        }

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT INTO host_invoice VALUES (1)";
            await insert.ExecuteNonQueryAsync();
            await sdk.References.AttachAsync(store.Enlist(transaction), FileSdkFixture.Alice, one, reference);
            await transaction.RollbackAsync();
        }

        Assert.Empty((await sdk.Files.ListAsync(FileSdkFixture.Alice, new FileQuery(LinkedTo: reference))).Files);
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var enlisted = store.Enlist(transaction);
            await sdk.References.AttachAsync(enlisted, FileSdkFixture.Alice, one, reference);
            await sdk.References.AttachAsync(enlisted, FileSdkFixture.Alice, one, reference);
            await sdk.References.ReplaceAsync(enlisted, FileSdkFixture.Alice, reference, [two]);
            await transaction.CommitAsync();
        }

        Assert.Equal(two, Assert.Single((await sdk.Files.ListAsync(FileSdkFixture.Alice, new FileQuery(LinkedTo: reference))).Files).Id);
        Assert.Equal(DeletionOutcome.RetainedByReference, (await sdk.Maintenance.DeleteAsync(FileSdkFixture.Alice, two)).Outcome);
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var deleted = await sdk.Maintenance.DeleteByEntityAsync(store.Enlist(transaction), FileSdkFixture.Alice,
                new FileEntity("invoice", "1"));
            Assert.Equal(DeletionOutcome.Scheduled, Assert.Single(deleted).Outcome);
            await transaction.RollbackAsync();
        }

        Assert.True(await sdk.Files.ExistsAsync(FileSdkFixture.Alice, two));
        Assert.Equal(DeletionOutcome.RetainedByReference, (await sdk.Maintenance.DeleteAsync(FileSdkFixture.Alice, two)).Outcome);
    }

    [Fact]
    public async Task SharedBlobSurvivesFirstDeletionAndIsCollectedAfterLastReference()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var sdk = services.GetRequiredService<IFileManager>();
        var metadata = services.GetRequiredService<IMetadataStore>();
        var storage = services.GetRequiredService<FixtureStorage>();
        var one = await FileSdkFixture.UploadAsync(sdk, "delete-one", [42]);
        var two = await FileSdkFixture.UploadAsync(sdk, "delete-two", [42]);
        var file = Assert.IsType<FileSnapshot>(await metadata.FindAsync(one));
        var blob = Assert.Single(file.Versions);
        var shared = Assert.Single(Assert.IsType<FileSnapshot>(await metadata.FindAsync(two)).Versions);
        Assert.Equal(blob.Key, shared.Key);

        Assert.Equal(DeletionOutcome.Scheduled, (await sdk.Maintenance.DeleteAsync(FileSdkFixture.Alice, one)).Outcome);
        Assert.False(await sdk.Files.ExistsAsync(FileSdkFixture.Alice, one));
        Assert.Equal(0, (await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice)).Deleted);
        Assert.NotNull(await storage.StatAsync(blob.Key));

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, (await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice)).Deleted);
        await using (var visible = await sdk.Files.OpenAsync(FileSdkFixture.Alice, two))
            Assert.Equal(42, visible.Content.ReadByte());

        Assert.Equal(DeletionOutcome.Scheduled, (await sdk.Maintenance.DeleteAsync(FileSdkFixture.Alice, two)).Outcome);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice);
        await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice);
        Assert.Null(await storage.StatAsync(blob.Key));

        var next = await FileSdkFixture.UploadAsync(sdk, "delete-three", [42]);
        var newBlob = Assert.Single(Assert.IsType<FileSnapshot>(await metadata.FindAsync(next)).Versions);
        Assert.NotEqual(blob.Key, newBlob.Key);
    }

    [Fact]
    public async Task OwnershipTransferRequiresDestinationApprovalAndChangesVisibility()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var fileId = await FileSdkFixture.UploadAsync(sdk, "transfer", [9]);
        Assert.Equal(FileError.Forbidden, (await Assert.ThrowsAsync<FileOperationException>(() =>
            sdk.Maintenance.TransferAsync(FileSdkFixture.Alice, fileId, "third-scope"))).Code);

        var transferred = await sdk.Maintenance.TransferScopeAsync(FileSdkFixture.Alice, FileSdkFixture.Bob.OwnerScope);
        Assert.Equal(new FileTransferResult(fileId, TransferOutcome.Transferred), Assert.Single(transferred.Files));
        Assert.False(await sdk.Files.ExistsAsync(FileSdkFixture.Alice, fileId));
        Assert.True(await sdk.Files.ExistsAsync(FileSdkFixture.Bob, fileId));
        using var client = fixture.Client(FileSdkFixture.Bob);
        Assert.Equal(new byte[] { 9 }, await client.GetByteArrayAsync($"/files/{fileId}/content"));
    }

    [Fact]
    public async Task ReconcileRecoversAfterStorageWriteAndMetadataEditReplays()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        var storage = fixture.Services.GetRequiredService<FixtureStorage>();
        storage.InterruptNextContentWrite = true;

        await using (var first = fixture.Services.CreateAsyncScope())
        {
            var sdk = first.ServiceProvider.GetRequiredService<IFileManager>();
            await Assert.ThrowsAsync<IOException>(() => FileSdkFixture.UploadAsync(sdk, "interrupted", [3, 5, 8]));
            Assert.Single((await sdk.Files.ListAsync(FileSdkFixture.Alice, new FileQuery(Status: FileLifecycle.Pending))).Files);
        }

        await using var resumed = fixture.Services.CreateAsyncScope();
        var restarted = resumed.ServiceProvider.GetRequiredService<IFileManager>();
        Assert.Equal(1, (await restarted.Uploads.ReconcileAsync(FileSdkFixture.Alice)).Completed);
        var file = Assert.Single((await restarted.Files.ListAsync(FileSdkFixture.Alice, new FileQuery())).Files);
        Assert.Equal(FileLifecycle.Available, file.Status);

        var edit = new FileMetadataEdit(Guid.NewGuid(), file.Revision, fixture.Clock.GetUtcNow(),
            "renamed.bin", "first title");
        await restarted.Uploads.EditAsync(FileSdkFixture.Alice, file.Id, edit);
        var updated = await restarted.Files.GetAsync(FileSdkFixture.Alice, file.Id);
        await restarted.Uploads.EditAsync(FileSdkFixture.Alice, file.Id, edit with
        {
            OperationId = Guid.NewGuid(),
            ExpectedRevision = updated.Revision,
            Title = "next title"
        });
        await restarted.Uploads.EditAsync(FileSdkFixture.Alice, file.Id, edit);

        var replayed = await restarted.Files.GetAsync(FileSdkFixture.Alice, file.Id);
        Assert.Equal("renamed.bin", replayed.Name);
        Assert.Equal("next title", replayed.Title);
        Assert.Equal(updated.Revision + 1, replayed.Revision);
        await using var download = await restarted.Files.OpenAsync(FileSdkFixture.Alice, file.Id);
        Assert.Equal(3, download.Content.ReadByte());
    }

    private static async Task VerifyRangeAsync(HttpClient client, string path, string range, HttpStatusCode status,
        byte[] bytes, string? contentRange = null, string? ifRange = null)
    {
        using var response = await RequestAsync(client, path, range, ifRange);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(contentRange, response.Content.Headers.ContentRange?.ToString());
        Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync());
    }

    private static async Task<HttpResponseMessage> RequestAsync(HttpClient client, string path, string range, string? ifRange = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Range", range);
        if (ifRange is not null)
            request.Headers.TryAddWithoutValidation("If-Range", ifRange);
        return await client.SendAsync(request);
    }
}