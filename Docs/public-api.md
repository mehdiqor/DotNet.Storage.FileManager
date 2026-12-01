# FileManager .NET 10 API

Install the core SDK, a metadata provider and an object storage provider. Configure them together with `AddFileManager`. The core package publishes portable persistence and object storage contracts. The selected providers supply their own drivers.

The previous application runtime and EF schema have been removed. The [persistence contract](persistence-contract.md) and [relational adapter guide](relational-providers.md) describe the current database ports and native transaction entry points.

The upload entry point is `IFileUploads`. It supports streamed uploads, direct upload sessions, independent thumbnails and stable logical IDs. See [upload configuration and verification](storage-uploads.md).