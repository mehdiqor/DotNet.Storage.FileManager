using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using FileManager.Application.Contracts;
using FileManager.Application.Interfaces;
using FileManager.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace FileManager.Storage.SeaweedFs;

/// <summary>Server-side file access through the private SeaweedFS filer.</summary>
internal sealed class SeaweedFsService : IObjectStorage, IDisposable
{
    private readonly HttpClient _client;
    private readonly string _root;

    public SeaweedFsService(IOptions<SeaweedFsOptions> options, IHttpClientFactory factory)
    {
        var settings = options.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.BucketName);
        if (settings.BucketName.Contains('/'))
            throw new ArgumentException("Use one filer bucket path segment.", nameof(options));

        _client = factory.CreateClient("SeaweedFS");
        _client.BaseAddress = new Uri(settings.FilerUrl);
        _client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        _root = $"/buckets/{Uri.EscapeDataString(settings.BucketName)}/";
        Identity = settings.StoreIdentity ?? $"filer:{_client.BaseAddress.AbsoluteUri.TrimEnd('/')}{_root}";
    }

    public string Identity { get; }
    public bool SupportsPrivateLinks => false;

    public async Task EnsureBucketAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _root);
        using var response = await _client.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Conflict)
            response.EnsureSuccessStatusCode();
    }

    public async Task<bool> HealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _client.GetAsync("/", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<StoredObject?> StatAsync(string key, CancellationToken cancellationToken = default, string? versionId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, PathFor(key));
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return new StoredObject(response.Content.Headers.ContentLength ?? throw new FileOperationException(FileError.Unavailable),
            response.Headers.ETag?.ToString(), MediaType: response.Content.Headers.ContentType?.MediaType);
    }

    public async Task PutAsync(string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, PathFor(key));
        request.Content = new BorrowedStreamContent(content);
        request.Content.Headers.ContentLength = length;
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        using var response = await _client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<StorageRead> OpenAsync(string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, PathFor(key));
        if (range is { } bytes)
            request.Headers.Range = new RangeHeaderValue(bytes.Start, bytes.End);
        if (expected?.ETag is { } etag && EntityTagHeaderValue.TryParse(etag, out var tag))
            request.Headers.IfMatch.Add(tag);

        var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.PreconditionFailed)
                throw new FileOperationException(FileError.Unavailable);

            response.EnsureSuccessStatusCode();
            var received = response.Content.Headers.ContentRange;
            if ((range is { } part && (response.StatusCode != HttpStatusCode.PartialContent ||
                                       received?.From != part.Start || received?.To != part.End ||
                                       (expected is { } total && received?.Length != total.Length))) ||
                ((range?.Length ?? expected?.Length) is { } length && response.Content.Headers.ContentLength != length) ||
                (expected?.ETag is { } expectedTag && response.Headers.ETag?.ToString() != expectedTag))
                throw new FileOperationException(FileError.LengthMismatch);

            return new StorageRead(await response.Content.ReadAsStreamAsync(cancellationToken), response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        var source = Uri.UnescapeDataString(PathFor(sourceKey));
        using var response = await _client.PostAsync(
            $"{PathFor(destinationKey)}?cp.from={Uri.EscapeDataString(source)}", null, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        using var response = await _client.DeleteAsync($"{PathFor(key)}?recursive=false", cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
            response.EnsureSuccessStatusCode();
    }

    public async Task DeleteManyAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        foreach (var key in keys)
            await DeleteAsync(key, cancellationToken);
    }

    public async IAsyncEnumerable<ObjectEntry> ListAsync(string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var directories = new Stack<string>();
        directories.Push(string.Empty);
        var rootLength = Uri.UnescapeDataString(_root).Length;

        while (directories.TryPop(out var directory))
        {
            string? cursor = null;
            do
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{PathFor(directory)}?limit=256&lastFileName={Uri.EscapeDataString(cursor ?? "")}");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var response = await _client.SendAsync(request, cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    break;

                response.EnsureSuccessStatusCode();
                var listing = await response.Content.ReadFromJsonAsync<FilerListing>(cancellationToken);
                foreach (var entry in listing?.Entries ?? [])
                {
                    var key = entry.FullPath[rootLength..];
                    if ((entry.Mode & (1u << 31)) != 0)
                    {
                        if (prefix.StartsWith(key + "/", StringComparison.Ordinal) ||
                            key.StartsWith(prefix, StringComparison.Ordinal))
                            directories.Push(key + "/");
                    }
                    else if (key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        yield return new ObjectEntry(key, entry.FileSize);
                    }
                }

                cursor = listing?.ShouldDisplayLoadMore == true &&
                         !string.IsNullOrEmpty(listing.LastFileName) && listing.LastFileName != cursor
                    ? listing.LastFileName
                    : null;
            } while (cursor is not null);
        }
    }

    public Task<Uri> SignAsync(string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        Task.FromException<Uri>(new FileOperationException(FileError.PrivateLinksUnsupported));

    public Task DeleteVersionAsync(string key, string versionId, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException());

    public void Dispose() => _client.Dispose();

    private string PathFor(string key)
    {
        var segments = key.Split('/');
        if (segments.Any(segment => segment is "." or ".." || segment.Contains('\\')))
            throw new ArgumentException("Object keys cannot traverse the bucket path.", nameof(key));

        return _root + string.Join('/', segments.Select(Uri.EscapeDataString));
    }

    private sealed record FilerListing(FilerEntry[]? Entries, bool ShouldDisplayLoadMore, string? LastFileName);

    private sealed record FilerEntry(string FullPath, uint Mode, long FileSize);

    private sealed class BorrowedStreamContent(Stream stream) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            await stream.CopyToAsync(target);

        protected override async Task SerializeToStreamAsync(
            Stream target,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            await stream.CopyToAsync(target, cancellationToken);

        protected override bool TryComputeLength(out long length)
        {
            length = Headers.ContentLength ?? 0;
            return Headers.ContentLength.HasValue;
        }
    }
}