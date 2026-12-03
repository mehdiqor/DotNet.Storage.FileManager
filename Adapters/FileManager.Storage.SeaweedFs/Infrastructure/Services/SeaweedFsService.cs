using System.Net;
using System.Net.Http.Headers;
using FileManager.Storage.SeaweedFs.Application.Contracts;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;

namespace FileManager.Storage.SeaweedFs.Infrastructure.Services;

/// <summary>Server-side file access through the private SeaweedFS filer.</summary>
internal sealed class SeaweedFsService : IObjectStorage, IDisposable
{
    private readonly HttpClient _client;
    private readonly string _root;

    private readonly Uri _address;
    private readonly bool _ownsClient;

    public SeaweedFsService(SeaweedFsOptions settings, HttpClient? client, Uri address)
    {
        _address = address;
        _client = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds) };
        _ownsClient = client is null;
        _root = $"/buckets/{Uri.EscapeDataString(settings.BucketName)}/";
        Identity = settings.StoreIdentity ?? $"filer:{_address.AbsoluteUri.TrimEnd('/')}{_root}";
    }

    public string Identity { get; }
    public bool SupportsPrivateLinks => false;

    public async Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, PathFor(key));
        using var response = await _client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return new StoredObject(
            response.Content.Headers.ContentLength ?? throw new FileOperationException(FileError.Unavailable),
            response.Headers.ETag?.ToString(),
            MediaType: response.Content.Headers.ContentType?.MediaType);
    }

    public async Task PutAsync(
        string key,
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

    public async Task<StorageRead> OpenAsync(
        string key,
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

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        using var response = await _client.DeleteAsync($"{PathFor(key)}?recursive=false", cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
            response.EnsureSuccessStatusCode();
    }

    public async Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await Task.FromException<Uri>(new FileOperationException(FileError.PrivateLinksUnsupported));

    public void Dispose()
    {
        if (_ownsClient)
            _client.Dispose();
    }

    private string PathFor(string key)
    {
        var segments = key.Split('/');
        if (segments.Any(segment => segment is "." or ".." || segment.Contains('\\')))
            throw new FileOperationException(FileError.InvalidRequest);

        return new Uri(_address, _root + string.Join('/', segments.Select(Uri.EscapeDataString))).AbsoluteUri;
    }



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