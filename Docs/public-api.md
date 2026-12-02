# FilePorter .NET 10 API

Install the core SDK, a metadata provider and an object storage provider. Configure them together with `AddFileManager`. The core package publishes portable persistence and object storage contracts. The selected providers supply their own drivers.

The previous application runtime and EF schema have been removed. The [persistence contract](persistence-contract.md) and [relational adapter guide](relational-providers.md) describe the current database ports and native transaction entry points.

Resolve `IFileManager` for upload, read, reference and maintenance operations. Uploads support streamed input, direct sessions and independent thumbnails under a stable logical ID. See [upload configuration and verification](storage-uploads.md).

The optional `FilePorter.AspNetCore` package exposes HTTP bindings. See [SDK access and host transactions](file-access.md).

Public extension contracts include `IMetadataStore`, `IObjectStorage`, `IFileAccessPolicy`, `IMediaOptimizer` and `IFileLinkResolver`. Concrete adapter services are registered through their provider extensions. Once a stable FilePorter package version is published, pass it as `PackageValidationBaselineVersion` when packing subsequent versions to enable .NET package compatibility comparison.