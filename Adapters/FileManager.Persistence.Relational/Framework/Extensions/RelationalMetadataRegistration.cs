using System.Data.Common;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FileManager.Persistence.Relational.Infrastructure.Repositories;
using FilePorter.Application.Interfaces;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Persistence.Relational.Framework.Extensions;

public static class RelationalMetadataRegistration
{
    public static FilePorterBuilder UseOwnedRelationalConnection(this FilePorterBuilder builder, RelationalDialect dialect,
        Func<DbConnection> create, RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(create);
        var settings = Infrastructure.Data.RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(_ => new RelationalMetadataStore(settings, create, true));
        return builder;
    }

    public static FilePorterBuilder UseHostRelationalConnection(this FilePorterBuilder builder, RelationalDialect dialect,
        Func<IServiceProvider, DbConnection> resolve, RelationalMetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var settings = Infrastructure.Data.RelationalSettings.Create(dialect, options);
        builder.Services.AddScoped<IMetadataStore>(provider => new RelationalMetadataStore(settings, () => resolve(provider), false));
        return builder;
    }
}