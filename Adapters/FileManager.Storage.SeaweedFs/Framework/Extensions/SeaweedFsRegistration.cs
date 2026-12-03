using FileManager.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.Storage.SeaweedFs;

public static class SeaweedFsRegistration
{
    public static FilePorterBuilder UseSeaweedFs(this FilePorterBuilder builder, SeaweedFsOptions options,
        Func<IServiceProvider, HttpClient>? client = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Uri.TryCreate(options.FilerUrl, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || options.TimeoutSeconds <= 0 ||
            string.IsNullOrWhiteSpace(options.BucketName) || options.BucketName.Contains('/'))
            throw new ArgumentException("Supply an HTTP or HTTPS filer endpoint, bucket path segment and positive timeout.", nameof(options));

        builder.Services.AddSingleton<IObjectStorage>(provider => new SeaweedFsService(options,
            client?.Invoke(provider), address));
        return builder;
    }
}