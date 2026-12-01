using FileManager;
using FileManager.Application.Interfaces;
using FileManager.Storage.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class AdoptionScenario
{
    internal static readonly FileActor Actor = new("sample-user", "sample-scope");

    internal static void Configure(FileManagerBuilder files)
    {
        var storage = new ConfigurationManager();
        storage["ServiceUrl"] = Environment.GetEnvironmentVariable("FM_S3_URL");
        storage["BucketName"] = Environment.GetEnvironmentVariable("FM_S3_BUCKET") ?? "files";
        storage["AccessKey"] = Environment.GetEnvironmentVariable("FM_S3_ACCESS");
        storage["SecretKey"] = Environment.GetEnvironmentVariable("FM_S3_SECRET");
        storage["ForcePathStyle"] = "true";
        files.UseS3(storage).UseAuthorization<SamplePolicy>().ConfigureUploads(options => options.Purposes.Add(
            "sample", new(1024 * 1024, new HashSet<string> { "application/octet-stream" })));
    }

    internal static async Task<Guid> RunAsync(IServiceProvider services, CancellationToken ct = default)
    {
        if (Environment.GetEnvironmentVariable("FM_CREATE_BUCKET") == "1")
            await services.GetRequiredService<IObjectStorage>().EnsureBucketAsync(ct);

        var sdk = services.GetRequiredService<IFileManager>();
        using var content = new MemoryStream(new byte[] { 10, 20, 30 });
        var result = await sdk.Uploads.UploadAsync(Actor,
            new(Guid.NewGuid().ToString("N"), "sample", "example.bin", content, new("application/octet-stream")), ct);
        await using var opened = await sdk.Files.OpenAsync(Actor, result.FileId, range: "bytes=-1", cancellationToken: ct);
        if (opened.Content.ReadByte() != 30)
            throw new InvalidOperationException("Unexpected file bytes.");

        System.Console.WriteLine($"Verified file {result.FileId:D}");
        return result.FileId;
    }

    private sealed class SamplePolicy : IFileAccessPolicy
    {
        public Task<bool> IsAllowedAsync(FileAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(request.Actor == Actor && request.OwnerScope == Actor.OwnerScope);
        }
    }
}