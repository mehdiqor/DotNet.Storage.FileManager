using System.Data.Common;
using FileManager.Persistence.MongoDb.Framework.Extensions;
using FileManager.Persistence.MongoDb.Infrastructure.Data;
using FileManager.Persistence.MySql.Framework.Extensions;
using FileManager.Persistence.PostgreSql.Framework.Extensions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FileManager.Persistence.Sqlite.Framework.Extensions;
using FileManager.Persistence.SqlServer.Framework.Extensions;
using FilePorter.Framework.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MongoDB.Bson;
using MongoDB.Driver;
using MySqlConnector;
using Npgsql;

namespace FileManager.Tests.Compact;

internal sealed class CatalogBackend : IAsyncDisposable
{
    private readonly string _engine;
    private readonly string _connection;
    private readonly string _prefix = $"fp_{Guid.NewGuid():N}"[..20];
    private readonly MongoClient? _mongo;
    private readonly string? _sqlite;

    internal CatalogBackend(string engine)
    {
        _engine = engine;
        if (engine == "Sqlite")
        {
            _sqlite = Path.Combine(Path.GetTempPath(), $"{_prefix}.db");
            _connection = $"Data Source={_sqlite};Pooling=False";
            return;
        }

        _connection = Environment.GetEnvironmentVariable($"FILEPORTER_TEST_{engine.ToUpperInvariant()}")
            ?? throw new InvalidOperationException($"Supply a test connection string for {engine}.");
        if (engine == "MongoDb")
            _mongo = new MongoClient(_connection);
    }

    private IMongoDatabase Mongo => (_mongo ?? throw new InvalidOperationException()).GetDatabase(_prefix);

    internal void Register(FilePorterBuilder builder)
    {
        var options = new RelationalMetadataOptions(_prefix);
        switch (_engine)
        {
            case "Sqlite":
                builder.UseSqlite(_connection, options);
                break;
            case "SqlServer":
                builder.UseSqlServer(_connection, options);
                break;
            case "PostgreSql":
                builder.UsePostgreSql(_connection, options);
                break;
            case "MySql":
                builder.UseMySql(_connection, options);
                break;
            case "MongoDb":
                builder.UseMongoDb(
                    _mongo ?? throw new InvalidOperationException(),
                    _prefix,
                    new MongoDbMetadataOptions(_prefix));
                break;
            default:
                throw new InvalidOperationException(_engine);
        }
    }

    internal async Task<string[]> ObjectsAsync()
    {
        if (_mongo is not null)
        {
            using var names = await Mongo.ListCollectionNamesAsync();
            return StripPrefix(await names.ToListAsync());
        }

        await using var connection = Connect();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = _engine switch
        {
            "Sqlite" => "SELECT name FROM sqlite_master WHERE type = 'table'",
            "SqlServer" => "SELECT name FROM sys.tables",
            "PostgreSql" => "SELECT tablename FROM pg_catalog.pg_tables WHERE schemaname = current_schema()",
            _ => "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE'"
        };
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));

        return StripPrefix(rows);
    }

    internal async Task CreateLegacyAsync()
    {
        if (_mongo is not null)
        {
            await Mongo.GetCollection<BsonDocument>($"{_prefix}_schema").InsertOneAsync(new BsonDocument("legacy", true));
            return;
        }

        await SqlAsync($"CREATE TABLE {_prefix}_migrations (version INT NOT NULL PRIMARY KEY)");
        await SqlAsync($"INSERT INTO {_prefix}_migrations (version) VALUES (6)");
    }

    internal async Task DropFilesAsync() =>
        await SqlAsync($"DROP TABLE {_prefix}_files");

    internal async Task CorruptFilePayloadAsync(Guid id)
    {
        if (_mongo is not null)
        {
            var files = Mongo.GetCollection<BsonDocument>($"{_prefix}_files");
            await files.UpdateOneAsync(
                new BsonDocument("_id", id.ToString("N")),
                Builders<BsonDocument>.Update.Set("payload", "{"));
            return;
        }

        await SqlAsync($"UPDATE {_prefix}_files SET payload = '{{' WHERE id = '{id:N}'");
    }

    public async ValueTask DisposeAsync()
    {
        if (_sqlite is not null)
        {
            File.Delete(_sqlite);
            return;
        }
        if (_mongo is not null)
        {
            await _mongo.DropDatabaseAsync(_prefix);
            _mongo.Dispose();
            return;
        }

        foreach (var name in await ObjectsAsync())
            await SqlAsync($"DROP TABLE {_prefix}_{name}");
    }

    private string[] StripPrefix(IEnumerable<string> names) => names
        .Where(name => name.StartsWith($"{_prefix}_", StringComparison.Ordinal))
        .Select(name => name[(_prefix.Length + 1)..]).Order().ToArray();

    private DbConnection Connect() => _engine switch
    {
        "Sqlite" => new SqliteConnection(_connection),
        "SqlServer" => new SqlConnection(_connection),
        "PostgreSql" => new NpgsqlConnection(_connection),
        "MySql" => new MySqlConnection(_connection),
        _ => throw new InvalidOperationException(_engine)
    };

    private async Task SqlAsync(string sql)
    {
        await using var connection = Connect();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}