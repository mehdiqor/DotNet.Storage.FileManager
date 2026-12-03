# FilePorter

FilePorter is a .NET 10 SDK for private file storage. A file has a logical ID scoped to its owner. Your application stores that ID alongside its own business records and controls who may access or delete it.

## Install

```sh
dotnet add package FilePorter.Persistence.Sqlite --prerelease
dotnet add package FilePorter.Storage.S3 --prerelease
dotnet add package Microsoft.Extensions.DependencyInjection
```

## Quickstart

Pass an already configured S3 client and a private bucket. Register your implementation of `IFileAccessPolicy` and supply the authenticated subject and owner scope from your application.

```csharp
using Amazon.S3;
using FileManager.Persistence.Sqlite.Framework.Extensions;
using FileManager.Storage.S3.Framework.Extensions;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;

static async Task<Guid> StoreInvoiceAsync<TPolicy>(
    IAmazonS3 s3Client, FileActor actor, string retryKey, Stream pdf)
    where TPolicy : class, IFileAccessPolicy
{
    var services = new ServiceCollection();
    services.AddFilePorter(options => options
        .UseSqlite("Data Source=files.db")
        .UseS3(s3Client, bucketName: "private-files")
        .UseAuthorization<TPolicy>()
        .ConfigureUploads(upload =>
            upload.Purposes.Add("invoice", new(10_000_000, new HashSet<string> { "application/pdf" })))
        .EnableLogging(false));

    await using var container = services.BuildServiceProvider();
    await container.InitializeFilePorterAsync();
    await using var scope = container.CreateAsyncScope();
    var files = scope.ServiceProvider.GetRequiredService<IFileService>();
    var uploaded = await files.UploadAsync(actor,
        new StreamUpload(retryKey, "invoice", "invoice.pdf", pdf, new("application/pdf")));

    return uploaded.FileId;
}
```

Record the returned ID in the host transaction that saves the invoice. Before requesting deletion, check whether any host records still retain the ID.

## Guides

- [Public operations, host-owned references and exception handling](Docs/public-api.md)
- [Provider setup and three-object catalog](Docs/providers.md)
- [Scanning, optimization and logging](Docs/processing.md)
- [Release and adoption verification](Docs/release-notes.md)
- [Behavior specification and F01–F12 checks](Docs/source.md)