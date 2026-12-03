using System.Collections.Concurrent;
using FilePorter.Application.Contracts;
using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Contracts.Scanning;
using FilePorter.Application.Interfaces;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FileManager.Tests.Compact;

internal sealed class TestHost
{
    internal static readonly FileActor Actor = new("alice", "tenant");
    internal static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan Session = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan WriteLease = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan ScanLease = TimeSpan.FromSeconds(30);
    internal readonly TestStorage Storage = new();
    internal readonly TestClock Clock = new();
    internal readonly CaptureLogger Logs = new();
    internal readonly TestScanner Scanner = new();

    internal ServiceProvider Build(
        CatalogBackend backend,
        bool scan = false,
        bool logging = false,
        MediaOptimizationOptions? optimization = null,
        Action<IServiceCollection>? decorate = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IObjectStorage>(Storage);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddLogging(logger => logger.SetMinimumLevel(LogLevel.Debug).AddProvider(Logs));
        services.AddSingleton<IVirusScanningService>(Scanner);
        services.AddFilePorter(options =>
        {
            backend.Register(options);
            options.EnableLogging(logging).UseAuthorization<TestPolicy>()
                .ConfigureUploads(upload =>
                {
                    upload.SessionLifetime = Session;
                    var formats = new HashSet<string> { "application/octet-stream", "image/jpeg", "image/webp" };
                    upload.Purposes.Add("file", new((long)1024, (IReadOnlySet<string>)formats));
                    upload.Purposes.Add("convert", new((long)1024, (IReadOnlySet<string>)formats));
                })
                .ConfigureLifecycle(lifecycle =>
                {
                    lifecycle.MaximumDownloadLinkLifetime = Grace;
                    lifecycle.CleanupGracePeriod = Grace;
                    lifecycle.CleanupLease = WriteLease;
                });
            if (scan)
                options.EnableScanning(new FileScanningOptions("test", TimeSpan.FromMilliseconds(20), ScanLease));
            if (optimization is not null)
                options.ConfigureMediaOptimization(optimization).AddMediaOptimizer<TestOptimizer>("image/jpeg");
        });
        decorate?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    public sealed class TestPolicy : IFileAccessPolicy
    {
        public async Task<bool> IsAllowedAsync(
            FileAuthorizationRequest request,
            CancellationToken cancellationToken = default) =>
            await Task.FromResult(request.Actor.Subject != "denied");
    }

    internal sealed class TestClock : TimeProvider
    {
        private long _ticks = DateTimeOffset.UtcNow.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        internal void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    internal sealed class TestScanner : IVirusScanningService
    {
        internal Func<Stream, CancellationToken, Task<ScanResult>> Scan { get; set; } =
            (_, _) => Task.FromResult(new ScanResult(ScanVerdict.Unscanned));
        public async Task<ScanResult> ScanAsync(
            Stream content,
            string fileName,
            CancellationToken cancellationToken = default) =>
            await Scan(content, cancellationToken);
        public async Task<bool> HealthAsync(CancellationToken cancellationToken = default) => await Task.FromResult(true);
    }

    internal sealed class CaptureLogger : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<T>(T state) where T : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<T>(
            LogLevel logLevel,
            EventId eventId,
            T state,
            Exception? exception,
            Func<T, Exception?, string> formatter) =>
            Entries.Enqueue(formatter(state, exception));
    }
}