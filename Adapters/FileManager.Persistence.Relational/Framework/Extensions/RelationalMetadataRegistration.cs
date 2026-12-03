using FileManager.Application.Interfaces;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Persistence.Relational;

public static class RelationalMetadataRegistration
{
    public static FilePorterBuilder UseOwnedRelationalConnection(this FilePorterBuilder builder, RelationalDialect dialect,
        Func<DbConnection> create, RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(create);
        var settings = RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(_ => new RelationalMetadataStore(settings, create, true));
        return builder;
    }

    public static FilePorterBuilder UseHostRelationalConnection(this FilePorterBuilder builder, RelationalDialect dialect,
        Func<IServiceProvider, DbConnection> resolve, RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var settings = RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(provider => new RelationalMetadataStore(settings, () => resolve(provider), false));
        return builder;
    }
}