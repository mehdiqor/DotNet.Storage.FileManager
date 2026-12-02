using System.Security.Cryptography;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Import;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Import;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.Relational;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Files;

public sealed class HistoricalImportTests
{
    [Fact]
    public async Task ExistingHostRecordAndAttachmentRollBackAndReplayTogether()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var importer = services.GetRequiredService<IHistoricalFileImport>();
        var metadata = services.GetRequiredService<IRelationalMetadataStore>();
        var storage = services.GetRequiredService<FixtureStorage>();
        var original = MakeFile(fixture, await PutAsync(storage, "historical/existing", [10, 20], false),
            reference: new HostReference("invoice", "42", "attachment"));
        var prepared = await importer.VerifyAsync(FileSdkFixture.Alice, original, 1024);
        var connection = services.GetRequiredService<SqliteConnection>();
        await connection.OpenAsync();
        using (var ddl = connection.CreateCommand())
        {
            ddl.CommandText = "CREATE TABLE historical_invoices (id INTEGER PRIMARY KEY)";
            await ddl.ExecuteNonQueryAsync();
        }

        Assert.Equal(MetadataOutcome.Applied, await StageAsync(commit: false));
        Assert.Null(await metadata.FindAsync(original.Id));
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM historical_invoices";
            Assert.Equal(0L, await check.ExecuteScalarAsync());
        }

        Assert.Equal(MetadataOutcome.Applied, await StageAsync(commit: true));
        Assert.Equal(MetadataOutcome.Replayed, await StageAsync(commit: true));
        var stored = Assert.IsType<FileSnapshot>(await metadata.FindAsync(original.Id));
        Assert.Equal(original.CreatedAt, stored.CreatedAt);
        Assert.Equal(original.Main.Id, stored.ActiveBlobId);
        Assert.Equal(original.References, stored.References.ToArray());
        var sdk = services.GetRequiredService<IFileManager>();
        await using var download = await sdk.Files.OpenAsync(FileSdkFixture.Alice, original.Id);
        Assert.Equal(10, download.Content.ReadByte());

        async Task<MetadataOutcome> StageAsync(bool commit)
        {
            await using var transaction = await connection.BeginTransactionAsync();
            using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT OR IGNORE INTO historical_invoices VALUES (42)";
            await command.ExecuteNonQueryAsync();
            var outcome = await importer.StageAsync(metadata.Enlist(transaction), FileSdkFixture.Alice, prepared);
            if (commit)
                await transaction.CommitAsync();
            else
                await transaction.RollbackAsync();

            return outcome;
        }
    }

    [Fact]
    public async Task HistoricalAliasesThumbnailsAndUnknownVerdictsSurviveReplay()
    {
        await using var fixture = await FileSdkFixture.CreateAsync();
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var importer = services.GetRequiredService<IHistoricalFileImport>();
        var metadata = services.GetRequiredService<IRelationalMetadataStore>();
        var storage = services.GetRequiredService<FixtureStorage>();
        var raw = await PutAsync(storage, "historical/shared", [1, 2, 3], true);
        raw = raw with { Scan = new BlobScan("historical/v1", ScanVerdict.Clean, null, fixture.Clock.GetUtcNow().AddDays(-90)) };
        var first = MakeFile(fixture, raw) with { Thumbnail = await PutAsync(storage, "historical/thumbnail", [4], false) };
        var second = MakeFile(fixture, raw with { Id = Guid.NewGuid() });
        var a = await importer.VerifyAsync(FileSdkFixture.Alice, first, 1024);
        var b = await importer.VerifyAsync(FileSdkFixture.Alice, second, 1024);
        var connection = services.GetRequiredService<SqliteConnection>();
        await connection.OpenAsync();

        for (var pass = 0; pass < 2; pass++)
        {
            await using var transaction = await connection.BeginTransactionAsync();
            var bound = metadata.Enlist(transaction);
            var expected = pass == 0 ? MetadataOutcome.Applied : MetadataOutcome.Replayed;
            Assert.Equal(expected, await importer.StageAsync(bound, FileSdkFixture.Alice, a));
            Assert.Equal(expected, await importer.StageAsync(bound, FileSdkFixture.Alice, b));
            await transaction.CommitAsync();
        }

        var one = Assert.IsType<FileSnapshot>(await metadata.FindAsync(first.Id));
        var two = Assert.IsType<FileSnapshot>(await metadata.FindAsync(second.Id));
        Assert.Equal(first.OwnerScope, one.Upload.OwnerScope);
        Assert.Equal(first.Thumbnail?.Id, one.ThumbnailBlobId);
        Assert.Equal(first.Main.Id, one.ActiveBlobId);
        var content = one.Versions.Single(blob => blob.Id == one.ActiveBlobId);
        Assert.NotNull(content.ContentAnchorId);
        Assert.Equal(content.ContentAnchorId, Assert.Single(two.Versions).ContentAnchorId);
        var sdk = services.GetRequiredService<IFileManager>();
        var result = await sdk.Files.GetAsync(FileSdkFixture.Alice, first.Id);
        Assert.Equal(ScanVerdict.Clean, result.Scan);
        Assert.Equal(ScanVerdict.Unscanned, result.ThumbnailScan);
        await using var preview = await sdk.Files.OpenAsync(FileSdkFixture.Alice, first.Id, RepresentationSlot.Thumbnail);
        Assert.Equal(4, preview.Content.ReadByte());
    }

    private static HistoricalFile MakeFile(FileSdkFixture fixture, HistoricalRepresentation representation, HostReference? reference = null) =>
        new(Guid.NewGuid(), FileSdkFixture.Alice.OwnerScope, "asset", "historical.bin",
            fixture.Clock.GetUtcNow().AddYears(-1), representation, References: reference is null ? [] : [reference]);

    private static async Task<HistoricalRepresentation> PutAsync(FixtureStorage storage, string key, byte[] bytes, bool shared)
    {
        using var content = new MemoryStream(bytes);
        await storage.PutAsync(key, content, bytes.Length, "application/octet-stream");
        return new HistoricalRepresentation(Guid.NewGuid(), storage.Identity, key, Convert.ToHexString(SHA256.HashData(bytes)),
            bytes.Length, "application/octet-stream", Shared: shared);
    }
}