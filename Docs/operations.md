# Media and object operations

Register a primary store and optional host-owned locations with `AddStorageLocation`. A location has one stable bucket identity. Configure Temporary and Permanent routing with `RouteStorageArea`; staging keeps its original location in the upload session, so reconfiguring routes does not break its callbacks. Use explicitly registered Raw or Quarantine locations as destinations for an operational move. Readers, rescans and retirement follow the persisted location. Keep a source registered until its retained versions and staging targets have been cleaned.

Run `IStorageMigration.RunAsync` with an authorized scope, source identity, destination identity and stable migration ID. Start in dry-run mode. Persist the cursor only after reviewing the per-object results. To retry a failed page, reuse its incoming cursor and migration ID. The worker verifies source and destination bytes and never overwrites an existing destination object that fails verification. It switches each main or thumbnail slot conditionally and preserves the logical file, references and definitive scan state. An unresolved scan is deferred. Optional source retirement waits for the cleanup grace period and releases a shared pin independently of other aliases. Interruption after writing a valid candidate can resume from that candidate. An interrupted or conflicted candidate remains private.

Run `Maintenance.CleanupAsync`, `Uploads.ReconcileAsync` and `IStorageInventory.ReconcileAsync` periodically with bounded pages. Inventory can remove expired staging keys or managed keys for a tombstoned file after checking the catalog again. It reports ambiguous permanent objects belonging to live files for review. In versioned buckets, configure lifecycle retention for abandoned noncurrent versions. New reads and links resolve the active catalog version rather than using a cached storage URL. Previously issued bearer links follow expiry and provider revocation.

## Native media

Install `FilePorter.Processing.Media` and provide trusted ImageMagick, FFmpeg and ffprobe binaries outside the package. Enable it with `UseNativeMedia`, defining allowed purposes, minimum fractional savings, input bytes, local concurrency, operation timeout, and optional start/end times with a time zone. The registered hosted service checks eligible files on its configured interval. Use `IRepresentationOptimizer.RunPageAsync` for an explicit pass. Work leases fence competing workers and recover after interruption. Input is verified, output is checked and freshly scanned when appropriate, and delayed retirement keeps the original through the grace period.

The bundled processor handles static PNG recompression and MP4 stream-copy remux. It validates metadata and pixel signatures for PNG and packet hashes, timings, stream properties and metadata for MP4. An ambiguous result or an unsupported format is skipped. Use the 18-extension `MediaFormatCatalog.Extensions` for upload profiles and add purpose-specific document signatures through `CustomSignatures`. A native worker should also use OS-level sandboxing and quotas where external process RSS and total disk usage must be strictly enforced. ImageMagick receives cache, dimension and decoding limits. FFmpeg uses bounded probe output, allocation size, output size and runtime. [ImageMagick resource limits](https://imagemagick.org/command-line-options/) · [ffprobe packet hashes](https://ffmpeg.org/ffprobe.html)

## Diagnostics and local measurements

Subscribe to the BCL meter and activity source named `FileManager`. Counters cover bytes, optimization savings, migration outcomes, retry and completed cleanup. The work lag histogram and recovery report show rescan age. `IStorageInventory.HealthAsync` probes registered locations. Telemetry omits object keys, credentials and presigned URLs.

Run `FILEMANAGER_TEST_NATIVE=1 dotnet test --filter FullyQualifiedName~OperationsTests --logger 'console;verbosity=detailed'` to regenerate the bounded fixtures. On macOS arm64 with ImageMagick 7.1.2-35 and FFmpeg 8.1.2, the 512×512 PNG gradient went from 787,477 to 2,489 bytes in 136 ms (5.5 MiB/s input), and the padded 64×64 MP4 went from 525,491 to 1,203 bytes in 213 ms (2.4 MiB/s input). Input-plus-output storage for these runs was 789,966 and 526,694 bytes. The local test command's peak RSS was recorded with `/usr/bin/time -l`; the complete local test command peaked at 180,256,768 bytes RSS including build and test-runner overhead.

### Built-in optimization coverage

| Format | Output | Verification |
| --- | --- | --- |
| PNG | PNG | Equivalent pixels and required image chunks |
| MP4 | MP4 | Equivalent packets, tracks and metadata |
| JPEG | WebP with an explicit purpose rule | Equivalent decoded pixels in a single sRGB image without profiles or comments |

Formats without an optimizer remain eligible for general storage under the host's upload policy. Register a format-specific plugin with `AddMediaOptimizer<T>(mediaType)`. Set `Conversions` to a sequence of `MediaConversion` rules when a purpose can deliver a new format. The download extension follows the active media type. Reconciliation can remove unpublished candidate bytes after the cleanup grace period and after fencing any expired writer.

### SQLite indexed lookup measurement

A local in-memory SQLite 3.50.4 fixture used the relational provider's lookup join and fetched one matching file. Each run used 500 warm queries with a cursor and page size of 100. The query plan searched the composite lookup index and then the primary file index.

| Unrelated entries | SQL statements per page | SQLite VM steps | Median query time | Peak Python client allocations |
| --- | --- | --- | --- | --- |
| 100 | 1 | 31 | 3.50 μs | 332 bytes |
| 100,000 | 1 | 31 | 3.67 μs | 364 bytes |

These measurements cover the SQLite statement and its local Python client. Production requests also include .NET mapping, authorization and any scan-state reads.