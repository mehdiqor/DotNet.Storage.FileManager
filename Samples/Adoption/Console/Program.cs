using FileManager;
using Microsoft.Extensions.DependencyInjection;
#if PROVIDER_MongoDb
using FileManager.Persistence.MongoDb;
using MongoDB.Driver;
#else
using FileManager.Persistence.Relational;
#if PROVIDER_Sqlite
using FileManager.Persistence.Sqlite;
#elif PROVIDER_PostgreSql
using FileManager.Persistence.PostgreSql;
#elif PROVIDER_MySql
using FileManager.Persistence.MySql;
#elif PROVIDER_SqlServer
using FileManager.Persistence.SqlServer;
#endif
#endif

var connection = Environment.GetEnvironmentVariable("FM_DATABASE");
#if PROVIDER_MongoDb
using var mongo = new MongoClient(connection ?? throw new InvalidOperationException("Set FM_DATABASE."));
#elif PROVIDER_Sqlite
connection ??= "Data Source=adoption.sqlite";
#else
if (connection is null)
    throw new InvalidOperationException("Set FM_DATABASE.");
#endif

var registrations = new ServiceCollection().AddFileManager(files =>
{
    AdoptionScenario.Configure(files);
#if PROVIDER_MongoDb
    files.UseMongoDb(mongo, Environment.GetEnvironmentVariable("FM_MONGO_DATABASE") ?? "filemanager_adoption");
#else
    var options = new RelationalMetadataOptions(TablePrefix: Environment.GetEnvironmentVariable("FM_TABLE_PREFIX") ?? "adopt");
#if PROVIDER_Sqlite
    files.UseSqlite(connection, options);
#elif PROVIDER_PostgreSql
    files.UsePostgreSql(connection, options);
#elif PROVIDER_MySql
    files.UseMySql(connection, options);
#elif PROVIDER_SqlServer
    files.UseSqlServer(connection, options);
#else
#error Select Sqlite, PostgreSql, MySql, SqlServer, or MongoDb.
#endif
#endif
});

await using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
await using var scope = provider.CreateAsyncScope();
#if PROVIDER_MongoDb
await scope.ServiceProvider.GetRequiredService<IMongoMetadataMigrator>().MigrateAsync();
#else
await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
#endif
await AdoptionScenario.RunAsync(scope.ServiceProvider);