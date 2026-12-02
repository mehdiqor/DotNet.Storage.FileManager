using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.AspNetCore.Application.Interfaces;
using FileManager.AspNetCore.Framework.Extensions;
using FileManager.Domain.Enums;
using FileManager.Domain.Exceptions;
using FileManager.Persistence.Relational;
using FileManager.Persistence.Sqlite;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FileManager.Tests.Files;

internal sealed class FileSdkFixture(WebApplication host, string path, FixtureClock clock, bool ownsDatabase) : IAsyncDisposable
{
    internal static readonly FileActor Alice = new("alice", "project");
    internal static readonly FileActor Bob = new("bob", "other");
    internal IServiceProvider Services => host.Services;
    internal FixtureClock Clock => clock;

    internal static async Task<FileSdkFixture> CreateAsync(Action<FileManagerBuilder>? configure = null, bool captureEvents = false,
        string? database = null, FixtureStorage? persistedStorage = null)
    {
        var path = database ?? Path.Combine(Path.GetTempPath(), $"filemanager-access-{Guid.NewGuid():N}.sqlite");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var clock = new FixtureClock();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(persistedStorage ?? new FixtureStorage());
        builder.Services.AddScoped(_ => new SqliteConnection($"Data Source={path};Pooling=false"));
        builder.Services.AddFileManager(files =>
        {
            files.Services.AddSingleton<IObjectStorage>(services => services.GetRequiredService<FixtureStorage>());
            files.UseSqlite(services => services.GetRequiredService<SqliteConnection>(), new RelationalMetadataOptions(CaptureEvents: captureEvents))
                .UseAuthorization<Policy>()
                .ConfigureUploads(options => options.Purposes.Add("asset",
                    new UploadPurpose(4096, new HashSet<string> { "application/octet-stream" }, ReuseVerifiedContent: true)))
                .ConfigureLifecycle(options =>
                {
                    options.CleanupGracePeriod = TimeSpan.FromMinutes(1);
                    options.MaximumDownloadLinkLifetime = TimeSpan.FromMinutes(1);
                });
            configure?.Invoke(files);
        });
        builder.Services.AddControllers().AddFileManagerHttp<ActorResolver>();
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization();

        var app = builder.Build();
        var fixture = new FileSdkFixture(app, path, clock, ownsDatabase: database is null);
        try
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();

            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    internal HttpClient Client(FileActor actor)
    {
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Subject", actor.Subject);
        client.DefaultRequestHeaders.Add("X-Fixture-Owner", actor.OwnerScope);
        return client;
    }

    internal static async Task<Guid> UploadAsync(IFileManager sdk, string key, byte[] bytes, string name = "fixture.bin")
    {
        using var source = new MemoryStream(bytes);
        var result = await sdk.Uploads.UploadAsync(Alice,
            new StreamUpload(key, "asset", name, source, new UploadContent("application/octet-stream")));
        return result.FileId;
    }

    public async ValueTask DisposeAsync()
    {
        await host.DisposeAsync();
        if (ownsDatabase)
            File.Delete(path);
    }

    private sealed class Policy : IFileAccessPolicy
    {
        public Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult((request.Actor == Alice || request.Actor == Bob) &&
                (request.Permission != FilePermission.Transfer || request.DestinationScope == Bob.OwnerScope));
        }
    }

    private sealed class ActorResolver : IFileHttpActor
    {
        public Task<FileActor> ResolveAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new FileActor(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
                context.User.FindFirstValue("owner") ?? ""));
    }

    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var subject = Request.Headers["X-Fixture-Subject"].ToString();
            var owner = Request.Headers["X-Fixture-Owner"].ToString();
            if (subject.Length == 0 || owner.Length == 0)
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, subject), new Claim("owner", owner) };
            var identity = new ClaimsIdentity(claims, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}

internal sealed class FixtureClock : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    internal void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);
}

internal sealed class FixtureStorage(string identity = "fixture") : IObjectStorage
{
    private readonly ConcurrentDictionary<string, (byte[] Bytes, StoredObject Metadata)> _objects = new();
    internal bool InterruptNextContentWrite { get; set; }
    internal bool CorruptNextWrite { get; set; }
    internal bool InterruptNextWrite { get; set; }
    internal bool InterruptNextDelete { get; set; }

    public string Identity => identity;
    public bool SupportsPrivateLinks => false;

    public Task EnsureBucketAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> HealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<StoredObject?> StatAsync(string key, CancellationToken cancellationToken = default, string? versionId = null) =>
        Task.FromResult(_objects.TryGetValue(key, out var value) ? value.Metadata : null);

    public async Task PutAsync(string key, Stream content, long length, string mediaType,
        CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        if (CorruptNextWrite)
        {
            CorruptNextWrite = false;
            bytes[0] ^= 0xFF;
        }

        _objects[key] = (bytes, new StoredObject(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)), MediaType: mediaType));
        if (InterruptNextWrite)
        {
            InterruptNextWrite = false;
            throw new IOException("Fixture lost the storage response after writing content.");
        }

        if (InterruptNextContentWrite && key.StartsWith("content/", StringComparison.Ordinal))
        {
            InterruptNextContentWrite = false;
            throw new IOException("Fixture lost the storage response after writing content.");
        }
    }

    public Task<StorageRead> OpenAsync(string key, ObjectRange? range = null, StoredObject? expected = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_objects.TryGetValue(key, out var value) || (expected is not null && expected != value.Metadata))
            throw new FileOperationException(FileError.Unavailable);

        var content = range is { } part
            ? new MemoryStream(value.Bytes, (int)part.Start, (int)part.Length, writable: false)
            : new MemoryStream(value.Bytes, writable: false);
        return Task.FromResult(new StorageRead(content));
    }

    public Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        _objects[destinationKey] = _objects[sourceKey];
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        _objects.TryRemove(key, out _);
        if (InterruptNextDelete)
        {
            InterruptNextDelete = false;
            throw new IOException("Fixture lost the storage response after deletion.");
        }

        return Task.CompletedTask;
    }

    public async Task DeleteManyAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken = default)
    {
        foreach (var key in keys)
            await DeleteAsync(key, cancellationToken);
    }

    public async IAsyncEnumerable<ObjectEntry> ListAsync(string prefix,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        foreach (var (key, value) in _objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                yield return new ObjectEntry(key, value.Bytes.Length);
        }
    }

    public Task<Uri> SignAsync(string key, ObjectLinkAccess access, DateTimeOffset expiresAt, string? mediaType = null,
        CancellationToken cancellationToken = default, string? versionId = null) => throw new NotSupportedException();

    public Task DeleteVersionAsync(string key, string versionId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}