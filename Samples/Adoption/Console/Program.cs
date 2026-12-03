using Amazon.S3.Model;
using Amazon.S3;
using FileManager.Persistence.Sqlite.Framework.Extensions;
using FileManager.Storage.S3.Framework.Extensions;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;

if (args is not [var endpoint, var accessKey, var secretKey, var sqliteFile])
    throw new ArgumentException("Supply the S3-compatible endpoint, access key, secret key and local catalog path.");

using var s3 = new AmazonS3Client(accessKey, secretKey, new AmazonS3Config
{
    ServiceURL = endpoint,
    AuthenticationRegion = "us-east-1",
    ForcePathStyle = true
});
using var http = new HttpClient();
var bucket = $"fileporter-adoption-{Guid.NewGuid():N}";
await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket });
await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
{
    BucketName = bucket,
    VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled }
});

var services = new ServiceCollection();
var grace = TimeSpan.FromSeconds(8);
services.AddFilePorter(options => options
    .UseSqlite($"Data Source={sqliteFile}")
    .UseS3(s3, bucketName: bucket)
    .UseAuthorization<DemoAccess>()
    .EnableLogging(false)
    .ConfigureUploads(upload =>
    {
        upload.SessionLifetime = TimeSpan.FromSeconds(12);
        upload.Purposes.Add("invoice", new(1_000_000, new HashSet<string> { "application/pdf" }));
    })
    .ConfigureLifecycle(lifecycle =>
    {
        lifecycle.MaximumDownloadLinkLifetime = grace;
        lifecycle.CleanupGracePeriod = grace;
        lifecycle.CleanupLease = TimeSpan.FromSeconds(5);
    }));

await using var container = services.BuildServiceProvider();
await container.InitializeFilePorterAsync();
await using var scope = container.CreateAsyncScope();
var files = scope.ServiceProvider.GetRequiredService<IFileService>();
var actor = new FileActor("operator-1", "account-5");
const string pdf = "application/pdf";
var original = "%PDF-1.7\nfileporter sample"u8.ToArray();
using var input = new MemoryStream(original);
var uploaded = await files.UploadAsync(actor, new StreamUpload(
    "invoice-42",
    "invoice",
    "invoice.pdf",
    input,
    new(pdf)));

await using (var read = await files.OpenAsync(actor, uploaded.FileId, range: new(0, 4)))
{
    using var output = new MemoryStream();
    await read.Content.CopyToAsync(output);
    Check(output.ToArray().AsSpan().SequenceEqual("%PDF-"u8), "ranged stream");
}

var attachments = new Dictionary<string, Guid>
{
    ["invoice-42"] = uploaded.FileId,
    ["payment-9"] = uploaded.FileId
};
var originalLink = await files.GetLinkAsync(actor, uploaded.FileId, grace);
Check((await http.GetByteArrayAsync(originalLink)).SequenceEqual(original), "signed download");

var replacement = "%PDF-1.7\nreplacement"u8.ToArray();
var session = await files.BeginReplacementAsync(
    actor,
    uploaded.FileId,
    new ReplaceUpload(Guid.NewGuid(), new UploadContent(pdf, replacement.Length)));
var target = session.Targets.Single();
var staging = target.Url ?? throw new InvalidOperationException("The selected object store issued no write link.");
using var body = new ByteArrayContent(replacement);
body.Headers.ContentType = new(pdf);
using var put = await http.PutAsync(staging, body);
put.EnsureSuccessStatusCode();
var version = put.Headers.TryGetValues("x-amz-version-id", out var versions) ? versions.Single() : null;
Check(version is not null, "versioned staging");

using var overwrite = new ByteArrayContent(original);
overwrite.Headers.ContentType = new(pdf);
using var secondPut = await http.PutAsync(staging, overwrite);
secondPut.EnsureSuccessStatusCode();
await files.CompleteAsync(actor, uploaded.FileId, session.SessionId, target.Id, version);
Check((await http.GetByteArrayAsync(originalLink)).SequenceEqual(original), "retired content remains readable");
await using (var read = await files.OpenAsync(actor, uploaded.FileId))
{
    using var output = new MemoryStream();
    await read.Content.CopyToAsync(output);
    Check(output.ToArray().SequenceEqual(replacement), "completion uses the selected staging version");
}

attachments.Remove("invoice-42");
Check(attachments.ContainsValue(uploaded.FileId), "host retention");
attachments.Remove("payment-9");
if (!attachments.ContainsValue(uploaded.FileId))
    await files.DeleteAsync(actor, uploaded.FileId);

try
{
    await files.GetAsync(actor, uploaded.FileId);
    throw new InvalidOperationException("Requested deletion must hide metadata.");
}
catch (FileOperationException exception) when (exception.Code == FileError.NotFound)
{
}

await Task.Delay(TimeSpan.FromSeconds(18));
Check(await files.CleanupAsync(actor) == 3, "session and deletion cleanup");
var remaining = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
Check(remaining.Versions is null or { Count: 0 }, "versioned objects cleaned");
await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
Console.WriteLine("Packed SQLite and S3 adoption passed.");

static void Check(bool success, string operation)
{
    if (!success)
        throw new InvalidOperationException($"Verification failed for {operation}.");
}

sealed class DemoAccess : IFileAccessPolicy
{
    public async Task<bool> IsAllowedAsync(
        FileAuthorizationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.FromResult(request.Actor is { Subject: "operator-1", OwnerScope: "account-5" });
    }
}