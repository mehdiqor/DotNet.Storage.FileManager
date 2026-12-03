using System.Collections.Concurrent;
using System.Security.Cryptography;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;

namespace FileManager.Tests.Compact;

internal sealed class TestStorage : IObjectStorage
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Item>> _objects = new();
    private readonly ConcurrentDictionary<string, string> _latest = new();
    private int _purgeFailures;

    internal Func<string, CancellationToken, Task>? BeforePut { get; set; }
    internal Func<string, CancellationToken, Task>? BeforePurge { get; set; }
    internal Func<byte[], StorageRead>? OpenRead { get; set; }
    internal IEnumerable<string> Keys => _latest.Keys;
    public string Identity => "test-storage";
    public bool SupportsPrivateLinks => true;

    public async Task<StoredObject?> StatAsync(
        string key,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await Task.FromResult(Find(key, versionId)?.Metadata);

    public async Task PutAsync(
        string key,
        Stream content,
        long length,
        string mediaType,
        CancellationToken cancellationToken = default)
    {
        if (BeforePut is { } hook)
            await hook(key, cancellationToken);

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        Stage(key, buffer.ToArray(), mediaType);
    }

    public async Task<StorageRead> OpenAsync(
        string key,
        ObjectRange? range = null,
        StoredObject? expected = null,
        CancellationToken cancellationToken = default)
    {
        var item = Find(key, expected?.VersionId) ?? throw new FileOperationException(FileError.Unavailable);
        if (expected is not null && item.Metadata != expected)
            throw new FileOperationException(FileError.Unavailable);

        var bytes = range is { } slice ? item.Bytes[(int)slice.Start..((int)slice.End + 1)] : item.Bytes;
        return await Task.FromResult(OpenRead?.Invoke(bytes) ?? new StorageRead(new MemoryStream(bytes, writable: false)));
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _purgeFailures, 0) > 0)
            throw new IOException("Injected cleanup interruption.");

        if (BeforePurge is { } hook)
            await hook(key, cancellationToken);

        _latest.TryRemove(key, out _);
        _objects.TryRemove(key, out _);
        await Task.CompletedTask;
    }

    public async Task<Uri> SignAsync(
        string key,
        ObjectLinkAccess access,
        DateTimeOffset expiresAt,
        string? mediaType = null,
        CancellationToken cancellationToken = default,
        string? versionId = null) =>
        await Task.FromResult(new Uri($"https://files.test/{key}"));

    internal string Stage(string key, byte[] bytes, string mediaType = "application/octet-stream")
    {
        var version = Guid.NewGuid().ToString("N");
        _objects.GetOrAdd(key, _ => new())[version] = new Item(bytes,
            new StoredObject(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)), version, mediaType));
        _latest[key] = version;
        return version;
    }

    internal void FailNextPurge() => Interlocked.Exchange(ref _purgeFailures, 1);
    internal static string Key(Uri? url) => (url ?? throw new InvalidOperationException()).AbsolutePath[1..];

    private Item? Find(string key, string? versionId) =>
        _objects.TryGetValue(key, out var versions) && (versionId ?? _latest.GetValueOrDefault(key)) is { } version
            ? versions.GetValueOrDefault(version)
            : null;

    private sealed record Item(byte[] Bytes, StoredObject Metadata);
}