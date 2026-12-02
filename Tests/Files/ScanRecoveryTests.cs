using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Scanning;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Events;
using FileManager.Application.Interfaces.Scanning;
using FileManager.Application.Services.Events;
using FileManager.Application.Services.Scanning;
using FileManager.Domain.Exceptions;
using FileManager.Infrastructure.Repositories;
using FileManager.Processing.ClamAv;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FileManager.Tests.Files;

public sealed class ScanRecoveryTests
{
    [Fact]
    public async Task OutageSurvivesHostRestartAndHostedWorkerRestoresCleanVerdictWithoutEvents()
    {
        var path = Path.Combine(Path.GetTempPath(), $"filemanager-scan-{Guid.NewGuid():N}.sqlite");
        var storage = new FixtureStorage();
        var scanner = new Scanner();
        var policy = new FileScanningOptions("fixture/v1", TimeSpan.FromMilliseconds(50));
        Guid id;
        try
        {
            await using (var offline = await FileSdkFixture.CreateAsync(Configure, database: path, persistedStorage: storage))
            {
                await using var scope = offline.Services.CreateAsyncScope();
                var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
                id = await FileSdkFixture.UploadAsync(sdk, "outage", [3, 5, 8]);
                var info = await sdk.Files.GetAsync(FileSdkFixture.Alice, id);
                Assert.Equal(FileLifecycle.Available, info.Status);
                Assert.Equal(ScanVerdict.Unscanned, info.Scan);
                Assert.Equal(ScanReason.ScannerUnavailable, info.ScanReason);
                await using var download = await sdk.Files.OpenAsync(FileSdkFixture.Alice, id);
                Assert.Equal(3, download.Content.ReadByte());
                Assert.Null(scope.ServiceProvider.GetService<IFileEventDispatcher>());
            }

            scanner.Result = new ScanResult(ScanVerdict.Clean);
            await using var reopened = await FileSdkFixture.CreateAsync(Configure, database: path, persistedStorage: storage);
            reopened.Clock.Advance(TimeSpan.FromMinutes(1));
            await using var reader = reopened.Services.CreateAsyncScope();
            var files = reader.ServiceProvider.GetRequiredService<IFileManager>().Files;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while ((await files.GetAsync(FileSdkFixture.Alice, id, timeout.Token)).Scan != ScanVerdict.Clean)
                await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
            Assert.True(await files.ExistsAsync(FileSdkFixture.Alice, id, timeout.Token));
        }
        finally
        {
            File.Delete(path);
        }

        void Configure(FileManagerBuilder files)
        {
            files.Services.AddSingleton<IVirusScanningService>(scanner);
            files.EnableScanning(policy);
        }
    }

    [Fact]
    public async Task CompetingWorkerQuarantinesSharedBytesAndLeavesReplacementReadable()
    {
        var scanner = new Scanner();
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.Services.AddSingleton<IVirusScanningService>(scanner);
            files.EnableScanning(new FileScanningOptions("fixture/v1"));
            var worker = files.Services.Single(item =>
                item.ServiceType == typeof(IHostedService) && item.ImplementationType?.Name == "ScanRecoveryWorker");
            files.Services.Remove(worker);
            files.AddEventHandler("test", (_, _, _) => Task.CompletedTask);
        }, captureEvents: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var metadata = scope.ServiceProvider.GetRequiredService<IMetadataStore>();
        var events = scope.ServiceProvider.GetRequiredService<IFileEventStore>();
        var file = await FileSdkFixture.UploadAsync(sdk, "one", [1, 2]);
        var alias = await FileSdkFixture.UploadAsync(sdk, "two", [1, 2]);
        var old = Assert.IsType<FileSnapshot>(await metadata.FindAsync(file));
        var blob = Assert.Single(old.Versions);
        var anchorId = Assert.IsType<Guid>(blob.ContentAnchorId);
        Assert.Null(await events.NextAsync(anchorId, 0, CancellationToken.None));
        Assert.Equal(ScanVerdict.Unscanned, (await sdk.Files.GetAsync(FileSdkFixture.Alice, alias)).Scan);

        scanner.Result = new ScanResult(ScanVerdict.Infected);
        scanner.Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await using var worker = fixture.Services.CreateAsyncScope();
        await using var competitor = fixture.Services.CreateAsyncScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var running = worker.ServiceProvider.GetRequiredService<IFileScanRecovery>().RunAsync(cancellationToken: timeout.Token);
        await scanner.Entered.Task.WaitAsync(timeout.Token);
        var competing = await competitor.ServiceProvider.GetRequiredService<IFileScanRecovery>().RunAsync(cancellationToken: timeout.Token);
        Assert.Equal(0, competing.Claimed);

        var storage = fixture.Services.GetRequiredService<FixtureStorage>();
        var newId = Guid.NewGuid();
        var key = $"replacement/{newId:N}";
        using var replacement = new MemoryStream([42]);
        await storage.PutAsync(key, replacement, 1, "application/octet-stream", timeout.Token);
        var now = fixture.Clock.GetUtcNow();
        var verified = new BlobVersion(newId, storage.Identity, key, new string('A', 64), 1, "application/octet-stream", now,
            Scan: new BlobScan("fixture/v1", ScanVerdict.Clean, null, now));
        Assert.Equal(MetadataOutcome.Applied, (await metadata.ApplyAsync(new SwitchRepresentation(
            file, Guid.NewGuid(), old.Revision, now, verified), timeout.Token)).Outcome);

        scanner.Release.SetResult();
        Assert.Equal(1, (await running).Resolved);
        Assert.Equal(ScanVerdict.Clean, (await sdk.Files.GetAsync(FileSdkFixture.Alice, file)).Scan);
        Assert.Equal(ScanVerdict.Infected, (await sdk.Files.GetAsync(FileSdkFixture.Alice, alias)).Scan);
        Assert.Equal(FileError.Unavailable, (await Assert.ThrowsAsync<FileOperationException>(() =>
            sdk.Files.OpenAsync(FileSdkFixture.Alice, alias))).Code);
        Assert.Equal(FileError.Unavailable, (await Assert.ThrowsAsync<FileOperationException>(() =>
            sdk.Files.GetLinkAsync(FileSdkFixture.Alice, alias, TimeSpan.FromMinutes(1)))).Code);
        await using var readable = await sdk.Files.OpenAsync(FileSdkFixture.Alice, file);
        Assert.Equal(42, readable.Content.ReadByte());
        var quarantined = await events.NextAsync(anchorId, 0, timeout.Token);
        Assert.Equal("RepresentationQuarantined", quarantined?.Kind);
        Assert.Equal(blob.ContentAnchorId, quarantined?.ContentId);
    }

    [ClamFact]
    public async Task RealClamAvDistinguishesCleanAndEicar()
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("FILEMANAGER_TEST_CLAMAV_PORT") ?? "3310");
        var scanner = new ClamAvScanningService(Options.Create(new ClamAvOptions { Server = "127.0.0.1", Port = port }));
        Assert.True(await scanner.HealthAsync());
        using var clean = new MemoryStream("plain fixture"u8.ToArray());
        using var marker = new MemoryStream(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"u8.ToArray());
        Assert.Equal(ScanVerdict.Clean, (await scanner.ScanAsync(clean, "clean")).Verdict);
        Assert.Equal(ScanVerdict.Infected, (await scanner.ScanAsync(marker, "fixture")).Verdict);
    }

    private sealed class Scanner : IVirusScanningService
    {
        internal ScanResult Result { get; set; } = new(ScanVerdict.Unscanned, ScanReason.ScannerUnavailable);
        internal TaskCompletionSource? Release { get; set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default)
        {
            if (Release is { } release)
            {
                Entered.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }

            if (Result.Verdict is ScanVerdict.Clean or ScanVerdict.Infected)
                await content.CopyToAsync(Stream.Null, cancellationToken);

            return Result;
        }

        public Task<bool> HealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Verdict != ScanVerdict.Unscanned);
    }

    private sealed class ClamFactAttribute : FactAttribute
    {
        public ClamFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FILEMANAGER_TEST_CLAMAV_PORT")))
                Skip = "Set FILEMANAGER_TEST_CLAMAV_PORT for a real local ClamAV daemon.";
        }
    }
}