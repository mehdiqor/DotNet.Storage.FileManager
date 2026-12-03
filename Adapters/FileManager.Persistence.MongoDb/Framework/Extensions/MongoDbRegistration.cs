using System.Text.RegularExpressions;
using FileManager.Persistence.MongoDb.Infrastructure.Data;
using FileManager.Persistence.MongoDb.Infrastructure.Repositories;
using FilePorter.Application.Interfaces;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb.Framework.Extensions;

public static partial class MongoDbRegistration
{
    /// <summary>Reuses the supplied host client for all catalog operations and sessions.</summary>
    public static FilePorterBuilder UseMongoDb(this FilePorterBuilder builder, IMongoClient client,
        string databaseName, MongoDbMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        return builder.UseMongoDb(_ => client, databaseName, options);
    }

    /// <summary>Resolves the host client from the DI container.</summary>
    public static FilePorterBuilder UseMongoDb(this FilePorterBuilder builder,
        Func<IServiceProvider, IMongoClient> client, string databaseName, MongoDbMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        if (!Identifier().IsMatch(databaseName))
            throw new ArgumentException("Use an ASCII database name of up to 63 characters.", nameof(databaseName));

        var settings = options ?? new MongoDbMetadataOptions();
        if (!Identifier().IsMatch(settings.CollectionPrefix) || settings.CollectionPrefix.Length > 24)
            throw new ArgumentException("Use an ASCII collection prefix of up to 24 characters.", nameof(options));

        builder.Services.AddScoped<IMetadataStore>(provider => new MongoMetadataStore(client(provider), databaseName, settings));
        return builder;
    }

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_-]{0,62}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}