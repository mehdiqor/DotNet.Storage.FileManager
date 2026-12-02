using System.Diagnostics;
using FileManager.Application.Contracts.Operations;
using FileManager.Application.Contracts.Uploads;
using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Operations;
using FileManager.Application.Services.Operations;
using FileManager.Infrastructure.Repositories;
using FileManager.Processing.Media;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Files;

public sealed class OperationsTests
{
    [Fact]
    public async Task MigrationRejectsEqualLengthWrongBytesAndResumesAfterAWrite()
    {
        var target = new FixtureStorage("destination");
        await using var fixture = await FileSdkFixture.CreateAsync(files => files.AddStorageLocation(_ => target), captureEvents: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var sdk = provider.GetRequiredService<IFileManager>();
        var store = provider.GetRequiredService<IMetadataStore>();
        var migration = provider.GetRequiredService<IStorageMigration>();
        var id = await FileSdkFixture.UploadAsync(sdk, "moving", [7, 8, 9]);
        var old = Assert.IsType<FileSnapshot>(await store.FindAsync(id));
        var request = new StorageMigrationRequest(Guid.NewGuid(), "fixture", "destination", RetireSource: true);
        Assert.Equal(MigrationOutcome.Planned, Assert.Single((await migration.RunAsync(FileSdkFixture.Alice, request)).Objects).Outcome);

        target.CorruptNextWrite = true;
        var write = request with { DryRun = false };
        Assert.Equal(MigrationOutcome.VerificationFailed, Assert.Single((await migration.RunAsync(FileSdkFixture.Alice, write)).Objects).Outcome);
        Assert.Equal(old.ActiveBlobId, (await store.FindAsync(id))?.ActiveBlobId);
        await foreach (var entry in target.ListAsync($"objects/{id:N}/migration/"))
            await target.DeleteAsync(entry.Key);

        target.InterruptNextWrite = true;
        await Assert.ThrowsAsync<IOException>(() => migration.RunAsync(FileSdkFixture.Alice, write));
        Assert.Equal(old.ActiveBlobId, (await store.FindAsync(id))?.ActiveBlobId);
        await using var restarted = fixture.Services.CreateAsyncScope();
        var resumed = restarted.ServiceProvider.GetRequiredService<IStorageMigration>();
        Assert.Equal(MigrationOutcome.Migrated, Assert.Single((await resumed.RunAsync(FileSdkFixture.Alice, write)).Objects).Outcome);
        Assert.Empty((await resumed.RunAsync(FileSdkFixture.Alice, write)).Objects);

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice);
        var current = Assert.IsType<FileSnapshot>(await store.FindAsync(id));
        Assert.Equal(old.References, current.References);
        Assert.Equal("destination", Assert.Single(current.Versions).Store);
        await using var download = await sdk.Files.OpenAsync(FileSdkFixture.Alice, id, range: "bytes=1-2");
        Assert.Equal(8, download.Content.ReadByte());
    }

    [Fact]
    public async Task RetirementResumesAfterBytesAreRemovedAndReaderKeepsDestination()
    {
        var target = new FixtureStorage("destination");
        var source = new FixtureStorage();
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.AddStorageLocation(_ => target);
            files.ConfigureUploads(options => options.Purposes.Add(
                "asset", new UploadPurpose(1024, new HashSet<string> { "application/octet-stream" })));
        }, persistedStorage: source);
        await using var scope = fixture.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var sdk = provider.GetRequiredService<IFileManager>();
        var id = await FileSdkFixture.UploadAsync(sdk, "retire", [70, 80]);
        var old = Assert.IsType<FileSnapshot>(await provider.GetRequiredService<IMetadataStore>().FindAsync(id));
        var migrations = provider.GetRequiredService<IStorageMigration>();

        var request = new StorageMigrationRequest(Guid.NewGuid(), source.Identity, target.Identity,
            DryRun: false, RetireSource: true);
        Assert.Equal(MigrationOutcome.Migrated, Assert.Single((await migrations.RunAsync(FileSdkFixture.Alice, request)).Objects).Outcome);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        source.InterruptNextDelete = true;
        await Assert.ThrowsAsync<IOException>(() => sdk.Maintenance.CleanupAsync(FileSdkFixture.Alice));
        Assert.Null(await source.StatAsync(Assert.Single(old.Versions).Key));
        await using (var read = await sdk.Files.OpenAsync(FileSdkFixture.Alice, id))
            Assert.Equal(70, read.Content.ReadByte());

        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        await using var restarted = fixture.Services.CreateAsyncScope();
        var service = restarted.ServiceProvider.GetRequiredService<IFileManager>();
        await service.Maintenance.CleanupAsync(FileSdkFixture.Alice);
        var latest = Assert.IsType<FileSnapshot>(await restarted.ServiceProvider.GetRequiredService<IMetadataStore>().FindAsync(id));
        Assert.Single(latest.Versions);
        Assert.Empty(latest.Work);
    }

    [Fact]
    public async Task OptimizationEnforcesBoundsAndRetainsOriginalOnFailure()
    {
        var processor = new ControlledOptimizer();
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.Services.AddSingleton(processor);
            files.UseMediaOptimizer<ControlledOptimizer>(new MediaOptimizationOptions(new HashSet<string> { "asset" }, MaximumInputBytes: 32));
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var optimize = scope.ServiceProvider.GetRequiredService<IRepresentationOptimizer>();
        var first = await FileSdkFixture.UploadAsync(sdk, "media", new byte[32]);
        var oversized = await FileSdkFixture.UploadAsync(sdk, "oversized", new byte[33]);
        Assert.Equal(OptimizationOutcome.Skipped, await optimize.RunAsync(FileSdkFixture.Alice, oversized));
        processor.Throw = true;
        Assert.Equal(OptimizationOutcome.Failed, await optimize.RunAsync(FileSdkFixture.Alice, first));
        Assert.Equal(32, (await sdk.Files.GetAsync(FileSdkFixture.Alice, first)).Length);
        processor.Throw = false;
        processor.OutputLength = 31;
        Assert.Equal(OptimizationOutcome.Skipped, await optimize.RunAsync(FileSdkFixture.Alice, first));
        processor.OutputLength = 12;
        Assert.Equal(OptimizationOutcome.Optimized, await optimize.RunAsync(FileSdkFixture.Alice, first));
        Assert.Equal(12, (await sdk.Files.GetAsync(FileSdkFixture.Alice, first)).Length);
        Assert.Equal(OptimizationOutcome.Skipped, await optimize.RunAsync(FileSdkFixture.Alice, first));
    }

    [Fact]
    public async Task HostedWorkerPicksUpCommittedUploads()
    {
        var processor = new ControlledOptimizer { OutputLength = 12 };
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.Services.AddSingleton(processor);
            files.UseMediaOptimizer<ControlledOptimizer>(new MediaOptimizationOptions(new HashSet<string> { "asset" },
                PollInterval: TimeSpan.FromMilliseconds(20)));
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var id = await FileSdkFixture.UploadAsync(sdk, "worker-media", new byte[100]);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while ((await sdk.Files.GetAsync(FileSdkFixture.Alice, id, timeout.Token)).Length != 12)
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
    }

    [NativeFact]
    public async Task ImageMagickRecompressesLosslessFixture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"filemanager-native-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ProcessStartInfo("magick") { UseShellExecute = false };
            foreach (var argument in new[] { "-size", "512x512", "gradient:#001020-#80ff90", "-define",
                         "png:exclude-chunk=date,time", "-define", "png:compression-level=0", $"PNG24:{path}" })
                settings.ArgumentList.Add(argument);
            using var tool = Process.Start(settings) ?? throw new InvalidOperationException("ImageMagick did not start.");
            await tool.WaitForExitAsync();
            Assert.Equal(0, tool.ExitCode);
            await using var file = File.OpenRead(path);
            var stopwatch = Stopwatch.StartNew();
            var optimizer = new PngOptimizer(new NativeMediaOptions());
            await using var output = await optimizer.OptimizeAsync(new MediaOptimizationInput(file, "image/png", file.Length), CancellationToken.None);
            Assert.NotNull(output);
            Assert.True(output.Length < file.Length / 2);
            Console.WriteLine($"png-gradient-512: {file.Length} -> {output.Length} bytes in {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [NativeFact]
    public async Task JpegConversionProducesVerifiedSmallerWebP()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fileporter-native-{Guid.NewGuid():N}.jpg");
        try
        {
            var settings = new ProcessStartInfo("magick") { UseShellExecute = false };
            foreach (var argument in new[]
            {
                "-size", "512x512", "gradient:#001020-#80ff90", "-strip", "-quality", "100", path
            })
                settings.ArgumentList.Add(argument);

            using var tool = Process.Start(settings) ?? throw new InvalidOperationException("ImageMagick did not start.");
            await tool.WaitForExitAsync();
            Assert.Equal(0, tool.ExitCode);
            await using var file = File.OpenRead(path);
            var optimizer = new JpegOptimizer(new NativeMediaOptions());
            Assert.Null(await optimizer.ProcessAsync(new MediaOptimizationInput(file, "image/jpeg", file.Length), CancellationToken.None));
            var converted = Assert.IsType<MediaOptimizationResult>(await optimizer.ProcessAsync(
                new MediaOptimizationInput(file, "image/jpeg", file.Length, "image/webp"), CancellationToken.None));
            await using var output = converted.Content;
            Assert.Equal("image/webp", converted.MediaType);
            Assert.True(output.Length < file.Length / 2);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [NativeFact]
    public async Task FfmpegRemuxPreservesPacketsOfPaddedFixture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"filemanager-native-{Guid.NewGuid():N}.mp4");
        try
        {
            var settings = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
            foreach (var argument in new[] { "-v", "error", "-f", "lavfi", "-i", "color=c=blue:s=64x64:r=10",
                         "-t", "1", "-c:v", "mpeg4", path })
                settings.ArgumentList.Add(argument);
            using var tool = Process.Start(settings) ?? throw new InvalidOperationException("FFmpeg did not start.");
            await tool.WaitForExitAsync();
            Assert.Equal(0, tool.ExitCode);
            await using (var append = new FileStream(path, FileMode.Append))
            {
                var padding = new byte[512 * 1024];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(padding, padding.Length);
                "free"u8.CopyTo(padding.AsSpan(4, 4));
                await append.WriteAsync(padding);
            }

            await using var file = File.OpenRead(path);
            var stopwatch = Stopwatch.StartNew();
            var optimizer = new Mp4Optimizer(new NativeMediaOptions());
            await using var output = await optimizer.OptimizeAsync(new MediaOptimizationInput(file, "video/mp4", file.Length), CancellationToken.None);
            Assert.NotNull(output);
            Assert.True(output.Length < file.Length / 2);
            Console.WriteLine($"mp4-padded-64: {file.Length} -> {output.Length} bytes in {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OutputFormatChangesOnlyForTheConfiguredPurposeAndCandidateOrphansAreReconciled()
    {
        var storage = new FixtureStorage();
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.ConfigureUploads(options =>
            {
                options.Purposes.Add("gallery", new UploadPurpose(4096, new HashSet<string> { "image/jpeg" }));
                options.Purposes.Add("archive", new UploadPurpose(4096, new HashSet<string> { "image/jpeg" }));
            });
            files.ConfigureMediaOptimization(new MediaOptimizationOptions(new HashSet<string> { "gallery", "archive" }, Conversions:
                [new MediaConversion("gallery", "image/jpeg", "image/webp")])).AddMediaOptimizer<ConversionFixture>("image/jpeg");
        }, persistedStorage: storage);
        await using var scope = fixture.Services.CreateAsyncScope();
        var sdk = scope.ServiceProvider.GetRequiredService<IFileManager>();
        var optimizer = scope.ServiceProvider.GetRequiredService<IRepresentationOptimizer>();
        var inventory = scope.ServiceProvider.GetRequiredService<IStorageInventory>();
        var jpeg = new byte[100];
        jpeg[0] = 255;
        jpeg[1] = 216;
        jpeg[2] = 255;
        var archive = await UploadAsync("archive");
        var gallery = await UploadAsync("gallery");
        Assert.Equal(OptimizationOutcome.Skipped, await optimizer.RunAsync(FileSdkFixture.Alice, archive));

        storage.InterruptNextWrite = true;
        Assert.Equal(OptimizationOutcome.Failed, await optimizer.RunAsync(FileSdkFixture.Alice, gallery));
        Assert.Equal("image/jpeg", (await sdk.Files.GetAsync(FileSdkFixture.Alice, gallery)).MediaType);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(OptimizationOutcome.Optimized, await optimizer.RunAsync(FileSdkFixture.Alice, gallery));
        var reconciled = await inventory.ReconcileAsync(FileSdkFixture.Alice, gallery, storage.Identity, dryRun: false);
        Assert.Single(reconciled.Objects, value => value.Removed && value.Key.Contains("/optimized/", StringComparison.Ordinal));

        await using var converted = await sdk.Files.OpenAsync(FileSdkFixture.Alice, gallery);
        Assert.Equal("image/webp", converted.MediaType);
        Assert.Equal("sample.webp", converted.Name);
        await using var preserved = await sdk.Files.OpenAsync(FileSdkFixture.Alice, archive);
        Assert.Equal("image/jpeg", preserved.MediaType);
        Assert.Equal("sample.jpg", preserved.Name);

        async Task<Guid> UploadAsync(string purpose)
        {
            using var input = new MemoryStream(jpeg);
            var result = await sdk.Uploads.UploadAsync(FileSdkFixture.Alice,
                new StreamUpload(purpose, purpose, "sample.jpg", input, new UploadContent("image/jpeg")));
            return result.FileId;
        }
    }

    private sealed class ConversionFixture : IMediaOptimizer
    {
        public Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(null);

        public Task<MediaOptimizationResult?> ProcessAsync(MediaOptimizationInput input, CancellationToken cancellationToken) =>
            Task.FromResult<MediaOptimizationResult?>(new MediaOptimizationResult(new MemoryStream("RIFF0000WEBP"u8.ToArray()), "image/webp"));
    }

    private sealed class ControlledOptimizer : IMediaOptimizer
    {
        internal bool Throw { get; set; }
        internal int OutputLength { get; set; }
        public Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken) =>
            Throw ? Task.FromException<Stream?>(new IOException("fixture")) :
                Task.FromResult<Stream?>(new MemoryStream(new byte[OutputLength]));
    }

    private sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("FILEMANAGER_TEST_NATIVE") != "1")
                Skip = "Set FILEMANAGER_TEST_NATIVE=1 to run the native media fixture.";
        }
    }
}