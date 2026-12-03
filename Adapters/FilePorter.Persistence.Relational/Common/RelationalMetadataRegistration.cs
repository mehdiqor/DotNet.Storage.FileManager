using System.Data.Common;
using FilePorter.Persistence.Relational.Contracts;
using FilePorter.Persistence.Relational.Infrastructure;
using FilePorter.Application.Interfaces;
using FilePorter.Common;
using FilePorter.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FilePorter.Persistence.Relational.Common;

public static class RelationalMetadataRegistration
{
    /// <summary>Parses adapter settings and reports malformed input as a FilePorter configuration error.</summary>
    public static T ParseConnectionString<T>(string connectionString) where T : DbConnectionStringBuilder, new()
    {
        FilePorterConfigurationException.ThrowIfNullOrWhiteSpace(connectionString);
        try
        {
            return new T { ConnectionString = connectionString };
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            throw new FilePorterConfigurationException("The connection string is invalid.", nameof(connectionString), exception);
        }
    }

    public static FilePorterBuilder UseOwnedRelationalConnection(
        this FilePorterBuilder builder,
        RelationalDialect dialect,
        Func<DbConnection> create,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(create);
        var settings = RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(_ => new RelationalMetadataStore(settings, create, true));
        return builder;
    }

    public static FilePorterBuilder UseHostRelationalConnection(
        this FilePorterBuilder builder,
        RelationalDialect dialect,
        Func<IServiceProvider, DbConnection> resolve,
        RelationalMetadataOptions? options = null)
    {
        FilePorterConfigurationException.ThrowIfNull(resolve);
        var settings = RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(provider => new RelationalMetadataStore(
            settings,
            () => resolve(provider),
            false));
        return builder;
    }
}