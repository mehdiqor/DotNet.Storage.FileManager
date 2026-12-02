using System.Data.Common;
using FileManager.Application.Interfaces.Events;
using FileManager.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Persistence.Relational;

/// <summary>Building blocks used by the individual relational driver packages.</summary>
public static class RelationalMetadataRegistration
{
    /// <summary>Adds a connection factory whose connections are owned by the metadata adapter.</summary>
    public static FileManagerBuilder UseOwnedRelationalConnection(
        this FileManagerBuilder builder, RelationalDialect dialect, Func<DbConnection> createConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(createConnection);
        var settings = RelationalSettings.Create(dialect, options);

        return Register(builder, _ => new RelationalConnectionSource(settings, createConnection));
    }

    /// <summary>Adds a host-owned scoped connection that can be used to enlist a native transaction.</summary>
    public static FileManagerBuilder UseHostRelationalConnection(
        this FileManagerBuilder builder, RelationalDialect dialect, Func<IServiceProvider, DbConnection> resolveConnection,
        RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolveConnection);
        var settings = RelationalSettings.Create(dialect, options);

        return Register(builder, services => new RelationalConnectionSource(settings,
            new Lazy<DbConnection>(() => resolveConnection(services))));
    }

    private static FileManagerBuilder Register(
        FileManagerBuilder builder, Func<IServiceProvider, RelationalConnectionSource> source)
    {
        builder.Services.AddScoped(source);
        builder.Services.AddScoped<IRelationalMetadataStore, RelationalMetadataStore>();
        builder.Services.AddScoped<IMetadataStore>(services => services.GetRequiredService<IRelationalMetadataStore>());
        builder.Services.AddScoped<IFileEventStore, RelationalEventStore>();
        builder.Services.AddScoped<IRelationalMetadataMigrator, RelationalMetadataMigrator>();
        return builder;
    }
}