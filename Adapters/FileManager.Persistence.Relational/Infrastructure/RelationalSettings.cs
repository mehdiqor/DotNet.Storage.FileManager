using System.Text.RegularExpressions;
using FileManager.Persistence.Relational.Infrastructure.Data;
using FilePorter.Domain.Exceptions;

namespace FileManager.Persistence.Relational.Infrastructure;

internal sealed partial class RelationalSettings
{
    private RelationalSettings(RelationalDialect dialect, RelationalMetadataOptions options)
    {
        Dialect = dialect;
        Options = options;
    }

    internal RelationalDialect Dialect { get; }
    internal RelationalMetadataOptions Options { get; }

    internal static RelationalSettings Create(RelationalDialect dialect, RelationalMetadataOptions? options)
    {
        FilePorterConfigurationException.ThrowIfNull(dialect);
        options ??= new RelationalMetadataOptions();

        if (options.TablePrefix is null || !Identifier().IsMatch(options.TablePrefix))
            throw new FilePorterConfigurationException("The table prefix must be a lowercase SQL identifier up to 24 characters.", nameof(options));

        if (options.Schema is { } schema && (!dialect.SupportsSchemas || !Identifier().IsMatch(schema)))
            throw new FilePorterConfigurationException("The schema must be a supported lowercase SQL identifier up to 24 characters.", nameof(options));

        return new RelationalSettings(dialect, options with { Schema = options.Schema ?? dialect.DefaultSchema });
    }

    internal string Table(string name)
    {
        var table = $"{Options.TablePrefix}_{name}";
        return Options.Schema is { } schema ? Dialect.Qualify(schema, table) : table;
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9_]{0,23}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}