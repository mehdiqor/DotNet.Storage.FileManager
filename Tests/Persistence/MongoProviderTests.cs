using FileManager.Application.Interfaces.Events;
using FileManager.Application.Services.Events;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.MongoDb;
using FileManager.Storage.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace FileManager.Tests.Persistence;

public sealed class MongoProviderTests
{
    private const string Replica = "FILEMANAGER_TEST_MONGO";
    private const string Standalone = "FILEMANAGER_TEST_MONGO_STANDALONE";

    [MongoFact(Replica)]
    public async Task ReplicaSetSupportsConformanceAndHostTransactions()
    {
        var url = Environment.GetEnvironmentVariable(Replica);
        using var client = new MongoClient(url);
        var database = $"fm_tests_{Guid.NewGuid():N}";

        try
        {
            FileSnapshot original;
            await using (var first = Register(client, database))
            {
                await MigrateAsync(first);
                await MetadataConformance.VerifyVersioningAsync(first);
                await MetadataConformance.VerifyCleanupRaceAsync(first);
                await MetadataConformance.VerifyPaginationAsync(first);
                await MetadataConformance.VerifyScanFencingAsync(first);
                await using var scope = first.CreateAsyncScope();
                original = await MetadataConformance.SeedAvailableAsync(scope.ServiceProvider.GetRequiredService<IMetadataStore>());
            }

            // Recreate the DI container and run migration on a populated catalog.
            await client.GetDatabase(database).GetCollection<BsonDocument>("fm_work")
                .Indexes.DropOneAsync("file_work");
            await client.GetDatabase(database).GetCollection<BsonDocument>("fm_files").UpdateOneAsync(
                new BsonDocument("_id", original.Id.ToString("N")),
                new BsonDocument("$unset", new BsonDocument("OwnerKey", 1)));
            using var restarted = new MongoClient(url);
            await using var reopened = Register(restarted, database);
            await MigrateAsync(reopened);
            await using (var scope = reopened.CreateAsyncScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
                Assert.Equal(original.Id, Assert.Single(await store.ListScopeAsync(original.Upload.OwnerScope, null, 2)).Id);
            }
            await VerifyHostTransactionsAsync(reopened, restarted, client, database);
        }
        finally
        {
            await client.DropDatabaseAsync(database);
        }
    }

    [MongoFact(Standalone)]
    public async Task StandaloneIsRejectedBeforeStagingWrites()
    {
        using var client = new MongoClient(Environment.GetEnvironmentVariable(Standalone));
        await using var provider = Register(client, "fm_unsupported");
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.ApplyAsync(MetadataConformance.NewUpload()));
        Assert.Contains("replica set", error.Message);
    }

    private static async Task VerifyHostTransactionsAsync(
        IServiceProvider services, IMongoClient client, IMongoClient otherClient, string database)
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMongoMetadataStore>();
        var file = await MetadataConformance.SeedAvailableAsync(store);
        var now = MetadataConformance.Now;
        var reference = new HostReference("test", "1", "attachment");
        var attach = new AddReference(file.Id, Guid.NewGuid(), file.Revision, now, reference);
        var work = new ScheduleWork(file.Id, Guid.NewGuid(), file.Revision + 1, now,
            Guid.NewGuid(), MetadataWorkKind.Verify, now);
        var hostCollection = client.GetDatabase(database).GetCollection<BsonDocument>("host_records");
        using var session = await client.StartSessionAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => store.EnlistAsync(session));

        using var other = await otherClient.StartSessionAsync();
        other.StartTransaction();
        await Assert.ThrowsAsync<ArgumentException>(() => store.EnlistAsync(other));
        await other.AbortTransactionAsync();

        session.StartTransaction();
        Assert.Equal(MetadataOutcome.Applied, (await StageAsync(session, CancellationToken.None)).Outcome);
        await session.AbortTransactionAsync();

        Assert.Equal(0, await hostCollection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IFileEventStore>()
            .NextAsync(file.Id, file.Revision, CancellationToken.None));
        var dispatched = scope.ServiceProvider.GetRequiredService<List<MetadataEvent>>();
        for (var index = 0; index < 3; index++)
            await scope.ServiceProvider.GetRequiredService<IFileEventDispatcher>().DispatchAsync();
        Assert.DoesNotContain(dispatched, message => message.Id == attach.OperationId);
        Assert.Empty(Assert.IsType<FileSnapshot>(await store.FindAsync(file.Id)).References);
        Assert.Empty(Assert.IsType<FileSnapshot>(await store.FindAsync(file.Id)).Work);

        Assert.Equal(MetadataOutcome.Applied, (await session.WithTransactionAsync(StageAsync)).Outcome);
        Assert.Equal(MetadataOutcome.Replayed, (await session.WithTransactionAsync(StageAsync)).Outcome);
        var committed = Assert.IsType<FileSnapshot>(await store.FindAsync(file.Id));
        var message = await scope.ServiceProvider.GetRequiredService<IFileEventStore>()
            .NextAsync(file.Id, file.Revision, CancellationToken.None);
        Assert.Equal(attach.OperationId, message?.Id);
        Assert.Equal("ReferenceAdded", message?.Kind);
        for (var index = 0; index < 3; index++)
            await scope.ServiceProvider.GetRequiredService<IFileEventDispatcher>().DispatchAsync();
        Assert.Single(dispatched, value => value.Id == attach.OperationId);
        Assert.Equal(reference, Assert.Single(committed.References));
        Assert.Equal(work.WorkId, Assert.Single(committed.Work).Id);
        Assert.Equal(1, await hostCollection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

        await using var competingScope = services.CreateAsyncScope();
        var competing = competingScope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var lease = new ClaimWork(file.Id, Guid.NewGuid(), committed.Revision, now,
            work.WorkId, Guid.NewGuid(), now.AddMinutes(1));
        var outcomes = await Task.WhenAll(store.ApplyAsync(lease),
            competing.ApplyAsync(lease with { OperationId = Guid.NewGuid(), LeaseId = Guid.NewGuid() }));
        Assert.Single(outcomes, result => result.Outcome == MetadataOutcome.Applied);
        Assert.Single(outcomes, result => result.Outcome == MetadataOutcome.Conflict);

        async Task<MetadataResult> StageAsync(IClientSessionHandle active, CancellationToken ct)
        {
            var enlisted = await store.EnlistAsync(active, ct);
            await hostCollection.UpdateOneAsync(active, new BsonDocument("_id", "1"),
                new BsonDocument("$set", new BsonDocument("name", "fixture")), new UpdateOptions { IsUpsert = true }, ct);
            var outcome = await enlisted.ApplyAsync(attach, ct);
            var scheduled = await enlisted.ApplyAsync(work, ct);
            Assert.Equal(outcome.Outcome, scheduled.Outcome);
            return outcome;
        }
    }

    private static async Task MigrateAsync(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMongoMetadataMigrator>().MigrateAsync();
    }

    private static ServiceProvider Register(IMongoClient client, string database)
    {
        var configuration = new ConfigurationManager();
        configuration["AccessKey"] = "test";
        configuration["SecretKey"] = "test";
        var dispatched = new List<MetadataEvent>();
        return new ServiceCollection().AddSingleton(dispatched)
            .AddFileManager(files => files.UseMongoDb(client, database, new MongoDbMetadataOptions(CaptureEvents: true)).UseS3(configuration)
                .AddEventHandler("test", (_, message, _) =>
                {
                    dispatched.Add(message);
                    return Task.CompletedTask;
                }))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private sealed class MongoFactAttribute : FactAttribute
    {
        public MongoFactAttribute(string variable)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
                Skip = $"Set {variable} to run against MongoDB.";
        }
    }
}