using FileManager.Application.Contracts;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Persistence;

internal static class MetadataConformance
{
    internal static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static ClaimUpload NewUpload() => new(Guid.NewGuid(), Guid.NewGuid(), Now,
        new UploadSession(Guid.NewGuid().ToString("N"), "upload", "fixture", "example.bin", Now.AddHours(1)));

    internal static BlobVersion NewBlob() => new(Guid.NewGuid(), "test", Guid.NewGuid().ToString("N"),
        new string('A', 64), 100, "application/octet-stream", Now);

    internal static async Task VerifyVersioningAsync(IServiceProvider services)
    {
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        var store = first.ServiceProvider.GetRequiredService<IMetadataStore>();
        var competingStore = second.ServiceProvider.GetRequiredService<IMetadataStore>();

        var upload = NewUpload();
        var otherClaim = upload with { FileId = Guid.NewGuid(), OperationId = Guid.NewGuid() };
        var claims = await RaceAsync(() => store.ApplyAsync(upload), () => competingStore.ApplyAsync(otherClaim));
        Assert.Single(claims, result => result.Outcome == MetadataOutcome.Applied);
        Assert.Single(claims, result => result.Outcome == MetadataOutcome.Conflict);

        var winner = claims.Single(result => result.Outcome == MetadataOutcome.Applied);
        var original = winner.FileId == upload.FileId ? upload : otherClaim;
        var found = Assert.IsType<FileSnapshot>(await store.FindUploadAsync(
            upload.Session.OwnerScope, upload.Session.IdempotencyKey));
        Assert.Equal(winner.FileId, found.Id);
        Assert.Null(await store.FindUploadAsync(upload.Session.OwnerScope, "UPLOAD"));

        var attach = new AttachVerifiedBlob(found.Id, Guid.NewGuid(), found.Revision, Now, NewBlob());
        var attachments = await RaceAsync(() => store.ApplyAsync(attach), () => competingStore.ApplyAsync(attach));
        var attached = Assert.Single(attachments, result => result.Outcome == MetadataOutcome.Applied);
        Assert.Equal(attached with { Outcome = MetadataOutcome.Replayed },
            Assert.Single(attachments, result => result.Outcome == MetadataOutcome.Replayed));

        var another = NewUpload();
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(another)).Outcome);
        var duplicateBlob = attach.Blob with { Id = Guid.NewGuid() };
        var duplicateLocation = new AttachVerifiedBlob(another.FileId, Guid.NewGuid(), 1, Now, duplicateBlob);
        Assert.Equal(MetadataOutcome.Conflict, (await competingStore.ApplyAsync(duplicateLocation)).Outcome);
        Assert.Equal(1, (await competingStore.FindAsync(another.FileId))?.Revision);

        var replace = new SwitchRepresentation(found.Id, Guid.NewGuid(), 2, Now, NewBlob());
        var refToRecord = new HostReference("test", "record", "primary");
        var add = new AddReference(found.Id, Guid.NewGuid(), 2, Now, refToRecord);
        var writes = await RaceAsync(() => store.ApplyAsync(replace), () => competingStore.ApplyAsync(add));
        Assert.Single(writes, result => result.Outcome == MetadataOutcome.Applied);
        Assert.Single(writes, result => result.Outcome == MetadataOutcome.Conflict);

        Assert.Equal(new MetadataResult(MetadataOutcome.Replayed, found.Id, 1), await competingStore.ApplyAsync(original));
        Assert.Equal(attached with { Outcome = MetadataOutcome.Replayed }, await competingStore.ApplyAsync(attach));
        Assert.Equal(MetadataOutcome.Conflict, (await competingStore.ApplyAsync(attach with { Blob = NewBlob() })).Outcome);

        var current = Assert.IsType<FileSnapshot>(await competingStore.FindAsync(found.Id));
        Assert.Equal(3, current.Revision);
        if (writes[0].Outcome == MetadataOutcome.Applied)
        {
            Assert.Equal(2, current.Versions.Length);
            Assert.Equal(replace.Blob.Id, current.ActiveBlobId);
        }
        else
        {
            Assert.Equal(attach.Blob.Id, current.ActiveBlobId);
            Assert.Equal(refToRecord, Assert.Single(current.References));
        }
    }

    internal static async Task VerifyCleanupRaceAsync(IServiceProvider services)
    {
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        var store = first.ServiceProvider.GetRequiredService<IMetadataStore>();
        var competingStore = second.ServiceProvider.GetRequiredService<IMetadataStore>();

        var file = await SeedAvailableAsync(store);
        var workId = Guid.NewGuid();
        var leaseId = Guid.NewGuid();
        var scheduled = await store.ApplyAsync(new ScheduleWork(file.Id, Guid.NewGuid(), file.Revision, Now,
            workId, MetadataWorkKind.Cleanup, Now));
        Assert.Equal(MetadataOutcome.Applied, scheduled.Outcome);

        var reference = new HostReference("test", "record", "primary");
        var add = new AddReference(file.Id, Guid.NewGuid(), 3, Now, reference);
        var claim = new ClaimWork(file.Id, Guid.NewGuid(), 3, Now, workId, leaseId, Now.AddMinutes(1));

        var results = await RaceAsync(() => store.ApplyAsync(add), () => competingStore.ApplyAsync(claim));
        Assert.Single(results, result => result.Outcome == MetadataOutcome.Applied);

        if (results[0].Outcome == MetadataOutcome.Applied)
        {
            Assert.Equal(MetadataOutcome.Blocked,
                (await store.ApplyAsync(claim with { ExpectedRevision = 4, OperationId = Guid.NewGuid() })).Outcome);
            Assert.Equal(MetadataOutcome.Applied,
                (await store.ApplyAsync(new RemoveReference(file.Id, Guid.NewGuid(), 4, Now, reference))).Outcome);
            Assert.Equal(MetadataOutcome.Applied,
                (await store.ApplyAsync(claim with { ExpectedRevision = 5, OperationId = Guid.NewGuid() })).Outcome);
        }

        var deleting = Assert.IsType<FileSnapshot>(await store.FindAsync(file.Id));
        Assert.Equal(FileLifecycle.Deleting, deleting.State);
        Assert.Empty(deleting.References);
        Assert.Equal(MetadataOutcome.Blocked, (await store.ApplyAsync(add with
        {
            ExpectedRevision = deleting.Revision,
            OperationId = Guid.NewGuid()
        })).Outcome);

        var later = Now.AddMinutes(2);
        var stale = new ReleaseWork(file.Id, Guid.NewGuid(), deleting.Revision, later, workId, leaseId, true);
        Assert.Equal(MetadataOutcome.Blocked, (await store.ApplyAsync(stale)).Outcome);

        var newLease = Guid.NewGuid();
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new ClaimWork(
            file.Id, Guid.NewGuid(), deleting.Revision, later, workId, newLease, later.AddMinutes(1)))).Outcome);
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new ReleaseWork(
            file.Id, Guid.NewGuid(), deleting.Revision + 1, later, workId, newLease, true))).Outcome);

        var deleted = Assert.IsType<FileSnapshot>(await store.FindAsync(file.Id));
        Assert.Equal(FileLifecycle.Deleted, deleted.State);
        Assert.Empty(deleted.Work);
        Assert.Null(deleted.ActiveBlobId);
    }

    internal static async Task VerifyPaginationAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var files = new[] { NewUpload(), NewUpload(), NewUpload() };
        foreach (var file in files)
            Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(file)).Outcome);

        var observed = new List<Guid>();
        Guid? cursor = null;
        while (true)
        {
            var page = await store.ListAsync(cursor, 1);
            if (page.Count == 0)
                break;

            var fileId = Assert.Single(page).Id;
            Assert.DoesNotContain(fileId, observed);
            observed.Add(fileId);
            cursor = fileId;
        }

        Assert.Equal(observed.Order(), observed);
        Assert.All(files, file => Assert.Contains(file.FileId, observed));
    }

    private static async Task<MetadataResult[]> RaceAsync(
        Func<Task<MetadataResult>> first, Func<Task<MetadataResult>> second)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new[] { first, second }.Select(operation => Task.Run(async () =>
        {
            await start.Task;
            return await operation();
        })).ToArray();
        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    internal static async Task VerifyScanFencingAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var upload = NewUpload();
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(upload)).Outcome);
        var blob = NewBlob() with { Scan = new BlobScan("fixture/v1", ScanVerdict.Unscanned, ScanReason.ScannerUnavailable, Now) };
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new AttachVerifiedBlob(
            upload.FileId, Guid.NewGuid(), 1, Now, blob))).Outcome);

        var now = Now.AddMinutes(1);
        var lease = Guid.NewGuid();
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new ClaimWork(
            upload.FileId, Guid.NewGuid(), 2, now, blob.Id, lease, now.AddMinutes(1)))).Outcome);
        Assert.Equal(MetadataOutcome.Blocked, (await store.ApplyAsync(new RequestDeletion(
            upload.FileId, Guid.NewGuid(), 3, now, Guid.NewGuid(), now))).Outcome);
        var renewed = now.AddSeconds(10);
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new RenewScanLease(
            upload.FileId, Guid.NewGuid(), 3, renewed, blob.Id, lease, renewed.AddMinutes(1)))).Outcome);
        var verdict = new BlobScan("fixture/v1", ScanVerdict.Clean, null, renewed);
        Assert.Equal(MetadataOutcome.Blocked, (await store.ApplyAsync(new RecordScan(
            upload.FileId, Guid.NewGuid(), 4, renewed, blob.Id, Guid.NewGuid(), verdict, renewed))).Outcome);
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new RecordScan(
            upload.FileId, Guid.NewGuid(), 4, renewed, blob.Id, lease, verdict, renewed))).Outcome);
        var updated = Assert.IsType<FileSnapshot>(await store.FindAsync(upload.FileId));
        Assert.Equal(verdict, Assert.Single(updated.Versions).Scan);
        Assert.Empty(updated.Work);

        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new RequestDeletion(
            upload.FileId, Guid.NewGuid(), updated.Revision, renewed, Guid.NewGuid(), renewed))).Outcome);
        Assert.Equal(MetadataOutcome.Blocked, (await store.ApplyAsync(new RecordScan(
            upload.FileId, Guid.NewGuid(), updated.Revision + 1, renewed, blob.Id, lease, verdict, renewed))).Outcome);
    }

    internal static async Task<FileSnapshot> SeedAvailableAsync(IMetadataStore store)
    {
        var upload = NewUpload();
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(upload)).Outcome);
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new AttachVerifiedBlob(
            upload.FileId, Guid.NewGuid(), 1, Now, NewBlob()))).Outcome);
        return Assert.IsType<FileSnapshot>(await store.FindAsync(upload.FileId));
    }
}