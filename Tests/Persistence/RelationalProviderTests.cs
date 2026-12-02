using System.Data.Common;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.MySql;
using FileManager.Persistence.PostgreSql;
using FileManager.Persistence.Relational;
using FileManager.Persistence.Sqlite;
using FileManager.Persistence.SqlServer;
using FileManager.Storage.S3;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace FileManager.Tests.Persistence;

public sealed class RelationalProviderTests(ITestOutputHelper output)
{
    private const string SqlServerVariable = "FILEMANAGER_TEST_SQLSERVER";
    private const string MySqlVariable = "FILEMANAGER_TEST_MYSQL";
    private const string PostgreSqlVariable = "FILEMANAGER_TEST_POSTGRESQL";

    [Fact]
    public async Task SqliteFileSupportsMigrationReplayTransactionsAndContention()
    {
        var path = Path.Combine(Path.GetTempPath(), $"filemanager-{Guid.NewGuid():N}.sqlite");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true
        }.ConnectionString;

        try
        {
            await VerifyEngineAsync((files, options) => files.UseSqlite(connectionString, options),
                (files, options) => files.UseSqlite(services => (SqliteConnection)services.GetRequiredService<DbConnection>(), options),
                () => new SqliteConnection(connectionString), "SELECT sqlite_version()");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [DatabaseFact(SqlServerVariable)]
    public async Task SqlServerSupportsMigrationReplayTransactionsAndContention()
    {
        var connection = ConnectionString(SqlServerVariable);
        await VerifyEngineAsync((files, options) => files.UseSqlServer(connection, options),
            (files, options) => files.UseSqlServer(services => (SqlConnection)services.GetRequiredService<DbConnection>(), options),
            () => new SqlConnection(connection), "SELECT @@VERSION", "filemanager_tests");
    }

    [DatabaseFact(MySqlVariable)]
    public async Task MySqlSupportsMigrationReplayTransactionsAndContention()
    {
        var connection = ConnectionString(MySqlVariable);
        await VerifyEngineAsync((files, options) => files.UseMySql(connection, options),
            (files, options) => files.UseMySql(services => (MySqlConnection)services.GetRequiredService<DbConnection>(), options),
            () => new MySqlConnection(connection), "SELECT VERSION()");
    }

    [DatabaseFact(PostgreSqlVariable)]
    public async Task PostgreSqlSupportsMigrationReplayTransactionsAndContention()
    {
        var connection = ConnectionString(PostgreSqlVariable);
        await VerifyEngineAsync((files, options) => files.UsePostgreSql(connection, options),
            (files, options) => files.UsePostgreSql(services => (NpgsqlConnection)services.GetRequiredService<DbConnection>(), options),
            () => new NpgsqlConnection(connection), "SELECT version()", "filemanager_tests");
    }

    private async Task VerifyEngineAsync(
        Action<FileManagerBuilder, RelationalMetadataOptions> ownedRegistration,
        Action<FileManagerBuilder, RelationalMetadataOptions> hostRegistration,
        Func<DbConnection> createConnection,
        string versionQuery,
        string? schema = null)
    {
        var prefix = $"test_{Guid.NewGuid():N}"[..20];
        var options = new RelationalMetadataOptions(prefix, schema);
        var qualifiedPrefix = schema is null ? prefix : $"{schema}.{prefix}";

        try
        {
            ClaimUpload original;
            var blob = MetadataConformance.NewBlob();
            var legacyReference = new HostReference("test", "legacy", "document");
            await using (var v1 = Register(files => ownedRegistration(files, options)))
            {
                await using var scope = v1.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync(1);
                var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
                Assert.False(store.Capabilities.HasFlag(MetadataCapabilities.EventCapture));
                Assert.False(store.Capabilities.HasFlag(MetadataCapabilities.HostTransactions));
                var claim = MetadataConformance.NewUpload();
                original = claim with { Event = new MetadataEvent(Guid.NewGuid(), "FileClaimed", 1, claim.FileId, null, claim.At) };
                Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(original)).Outcome);
                Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new AttachVerifiedBlob(
                    original.FileId, Guid.NewGuid(), 1, original.At, blob))).Outcome);
                Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new AddReference(
                    original.FileId, Guid.NewGuid(), 2, original.At, legacyReference))).Outcome);
            }

            // A new provider and connection read the v1 data and migrate the populated catalog.
            var eventOptions = options with { CaptureEvents = true };
            await using var current = Register(files => ownedRegistration(files, eventOptions));
            await using (var scope = current.CreateAsyncScope())
            {
                var migrator = scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>();
                await migrator.MigrateAsync();
                await migrator.MigrateAsync();

                var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
                Assert.True(store.Capabilities.HasFlag(MetadataCapabilities.EventCapture));
                var upgraded = Assert.IsType<FileSnapshot>(await store.FindAsync(original.FileId));
                Assert.Equal(original.Session, upgraded.Upload);
                Assert.Equal(legacyReference, Assert.Single(upgraded.References));
                Assert.Equal(upgraded.Id, Assert.Single(await store.ListScopeAsync(original.Session.OwnerScope, null, 2)).Id);
                Assert.Equal(blob, Assert.Single(upgraded.Versions));
                Assert.Equal(3, upgraded.Revision);
                Assert.Equal(MetadataOutcome.Replayed, (await store.ApplyAsync(original)).Outcome);
            }

            await MetadataConformance.VerifyVersioningAsync(current);
            await MetadataConformance.VerifyCleanupRaceAsync(current);
            await MetadataConformance.VerifyPaginationAsync(current);
            await MetadataConformance.VerifyScanFencingAsync(current);
            await VerifyOrdinalClaimsAsync(current);

            var hostServices = new ServiceCollection().AddScoped<DbConnection>(_ => createConnection());
            await using var provider = Register(files => hostRegistration(files, eventOptions), hostServices);
            await using var host = provider.CreateAsyncScope();
            var connection = host.ServiceProvider.GetRequiredService<DbConnection>();
            await connection.OpenAsync();
            output.WriteLine($"Engine: {await ScalarAsync(connection, null, versionQuery)}");
            await VerifyHostTransactionAsync(host.ServiceProvider, current, connection, createConnection, qualifiedPrefix);

            var fresh = eventOptions with { TablePrefix = $"{prefix}_new" };
            await using var freshProvider = Register(files => ownedRegistration(files, fresh));
            await using var freshScope = freshProvider.CreateAsyncScope();
            await freshScope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
            var freshStore = freshScope.ServiceProvider.GetRequiredService<IMetadataStore>();
            Assert.Empty(await freshStore.ListAsync(null, 1));
            await MetadataConformance.SeedAvailableAsync(freshStore);
        }
        finally
        {
            await using var db = createConnection();
            await db.OpenAsync();
            foreach (var catalog in new[] { qualifiedPrefix, $"{qualifiedPrefix}_new" })
            {
                foreach (var table in new[] { "host", "event_positions", "events", "blobs", "operations", "scopes", "lookups", "reference_slots", "files", "migrations" })
                {
                    await ExecuteAsync(db, null, $"DROP TABLE IF EXISTS {catalog}_{table}");
                }
            }
        }
    }

    private static async Task VerifyOrdinalClaimsAsync(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var ordinal = new string('é', 2048);
        var input = MetadataConformance.NewUpload();
        var upload = input with { Session = input.Session with { IdempotencyKey = ordinal } };
        var upper = upload with
        {
            FileId = Guid.NewGuid(),
            OperationId = Guid.NewGuid(),
            Session = upload.Session with { IdempotencyKey = ordinal.ToUpperInvariant() }
        };
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(upload)).Outcome);
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(upper)).Outcome);
        Assert.Equal(upper.FileId, (await store.FindUploadAsync(upper.Session.OwnerScope, upper.Session.IdempotencyKey))?.Id);
    }

    private static async Task VerifyHostTransactionAsync(
        IServiceProvider host,
        IServiceProvider readers,
        DbConnection connection,
        Func<DbConnection> createConnection,
        string prefix)
    {
        var store = host.GetRequiredService<IRelationalMetadataStore>();
        Assert.True(store.Capabilities.HasFlag(MetadataCapabilities.HostTransactions));
        var hostTable = $"{prefix}_host";
        var eventTable = $"{prefix}_events";
        await ExecuteAsync(connection, null, $"CREATE TABLE {hostTable} (id INT NOT NULL PRIMARY KEY)");
        var file = await MetadataConformance.SeedAvailableAsync(store);
        var now = MetadataConformance.Now.AddTicks(7);
        var reference = new HostReference("test", "1", "attachment");
        var message = new MetadataEvent(Guid.NewGuid(), "FileAttached", 1, file.Id, file.ActiveBlobId, now);
        var attach = new AddReference(file.Id, Guid.NewGuid(), file.Revision, now, reference) { Event = message };

        await using (var wrongConnection = createConnection())
        {
            await wrongConnection.OpenAsync();
            await using var wrong = await wrongConnection.BeginTransactionAsync();
            Assert.Throws<ArgumentException>(() => store.Enlist(wrong));
            await wrong.RollbackAsync();
        }

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await ExecuteAsync(connection, transaction, $"INSERT INTO {hostTable} (id) VALUES (1)");
            var enlisted = store.Enlist(transaction);
            await enlisted.FenceReferenceAsync(file.Upload.OwnerScope, reference);
            Assert.Equal(MetadataOutcome.Applied, (await enlisted.ApplyAsync(attach)).Outcome);
            Assert.Equal(reference, Assert.Single((await enlisted.FindAsync(file.Id))?.References ?? []));
            await transaction.RollbackAsync();
        }

        Assert.Equal(0, Convert.ToInt32(await ScalarAsync(connection, null, $"SELECT COUNT(*) FROM {eventTable} WHERE event_id = '{message.Id:N}'")));
        Assert.Equal(0, Convert.ToInt32(await ScalarAsync(connection, null, $"SELECT COUNT(*) FROM {hostTable}")));
        Assert.Empty((await store.FindAsync(file.Id))?.References ?? []);
        Assert.Equal(0, Convert.ToInt32(await ScalarAsync(connection, null, $"SELECT COUNT(*) FROM {prefix}_reference_slots")));

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await ExecuteAsync(connection, transaction, $"INSERT INTO {hostTable} (id) VALUES (1)");
            var enlisted = store.Enlist(transaction);
            await enlisted.FenceReferenceAsync(file.Upload.OwnerScope, reference);
            Assert.Equal(MetadataOutcome.Applied, (await enlisted.ApplyAsync(attach)).Outcome);

            // Appending a duplicate event fails after the file update. The savepoint
            // restores only the failed command and leaves earlier host work intact.
            var remove = new RemoveReference(file.Id, Guid.NewGuid(), 3, now, reference) { Event = message };
            Assert.Equal(MetadataOutcome.Conflict, (await enlisted.ApplyAsync(remove)).Outcome);
            Assert.Equal(MetadataOutcome.Replayed, (await enlisted.ApplyAsync(attach)).Outcome);
            await transaction.CommitAsync();
        }

        Assert.Equal(1, Convert.ToInt32(await ScalarAsync(connection, null, $"SELECT COUNT(*) FROM {hostTable}")));
        Assert.Equal(1, Convert.ToInt32(await ScalarAsync(connection, null, $"SELECT COUNT(*) FROM {eventTable} WHERE event_id = '{message.Id:N}'")));
        Assert.Equal(now.UtcTicks, Convert.ToInt64(await ScalarAsync(connection, null, $"SELECT occurred_at FROM {eventTable} WHERE event_id = '{message.Id:N}'")));

        await using var scope = readers.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var committed = Assert.IsType<FileSnapshot>(await reader.FindAsync(file.Id));
        Assert.Equal(3, committed.Revision);
        Assert.Equal(reference, Assert.Single(committed.References));
        Assert.Equal(file.Id, Assert.Single(await reader.ListMatchingAsync(file.Upload.OwnerScope,
            new MetadataLookup(Reference: reference), null, 10)).Id);
        Assert.Equal(file.Id, Assert.Single(await reader.FindManyAsync([file.Id, Guid.NewGuid()])).Id);
        Assert.Equal(MetadataOutcome.Replayed, (await reader.ApplyAsync(attach)).Outcome);

        await VerifyHostCleanupRaceAsync(store, reader, connection, hostTable);
    }

    private static async Task VerifyHostCleanupRaceAsync(
        IRelationalMetadataStore store, IMetadataStore worker, DbConnection connection, string hostTable)
    {
        var file = await MetadataConformance.SeedAvailableAsync(store);
        var now = MetadataConformance.Now;
        var workId = Guid.NewGuid();
        var reference = new HostReference("test", "2", "attachment");
        Assert.Equal(MetadataOutcome.Applied, (await store.ApplyAsync(new ScheduleWork(
            file.Id, Guid.NewGuid(), file.Revision, now, workId, MetadataWorkKind.Cleanup, now))).Outcome);

        await using var transaction = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, transaction, $"INSERT INTO {hostTable} (id) VALUES (2)");
        var attach = new AddReference(file.Id, Guid.NewGuid(), 3, now, reference);
        Assert.Equal(MetadataOutcome.Applied, (await store.Enlist(transaction).ApplyAsync(attach)).Outcome);

        var claim = new ClaimWork(file.Id, Guid.NewGuid(), 3, now, workId, Guid.NewGuid(), now.AddMinutes(1));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanup = Task.Run(async () =>
        {
            started.SetResult();
            return await worker.ApplyAsync(claim);
        });
        await started.Task;
        await transaction.CommitAsync();
        Assert.Equal(MetadataOutcome.Conflict, (await cleanup).Outcome);

        var committed = Assert.IsType<FileSnapshot>(await worker.FindAsync(file.Id));
        Assert.Equal(FileLifecycle.Available, committed.State);
        Assert.Equal(reference, Assert.Single(committed.References));
        Assert.Equal(MetadataOutcome.Blocked, (await worker.ApplyAsync(claim with
        {
            OperationId = Guid.NewGuid(),
            ExpectedRevision = committed.Revision
        })).Outcome);
    }

    private static ServiceProvider Register(
        Action<FileManagerBuilder> register, IServiceCollection? services = null)
    {
        services ??= new ServiceCollection();
        var storage = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AccessKey"] = "test",
            ["SecretKey"] = "test"
        }).Build();

        return services.AddFileManager(files =>
        {
            register(files);
            files.UseS3(storage);
        }).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static string ConnectionString(string variable) =>
        Environment.GetEnvironmentVariable(variable) ?? throw new InvalidOperationException(variable);

    private static async Task<object?> ScalarAsync(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction? transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class DatabaseFactAttribute : FactAttribute
    {
        public DatabaseFactAttribute(string variable)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
                Skip = $"Set {variable} to run against a disposable test database.";
        }
    }
}