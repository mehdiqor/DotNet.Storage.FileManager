# Processing and logging

## Scan recovery

Register `UseClamAv(ClamAvOptions, FileScanningOptions)` or `UseScanner<T>(FileScanningOptions)`. Import `FilePorter.Processing.ClamAv.Common` for the ClamAV registration and `FilePorter.Processing.ClamAv.Contracts` for `ClamAvOptions`. `FileScanningOptions` belongs to `FilePorter.Application.Contracts`. A generic host starts one FilePorter recovery worker per process. Processes sharing a catalog should use the same scan policy. A bare service collection provides inline scanning. To run recovery in a console application, use the .NET generic host and initialize the catalog before starting it.

During scanner outages, verified bytes are marked `Unscanned` and can still be streamed by authorized actors, including ranges. Signing is refused while the representation is unscanned. After recovery, a clean verdict permits signing and an infected verdict blocks subsequent streams and signing for the affected slot. Already issued clean links retain their provider expiry.

## Inline optimization

Use `UseNativeMedia(MediaOptimizationOptions, NativeMediaOptions)` for ImageMagick and FFmpeg handlers, or register an `IMediaOptimizer` for a media type and call `ConfigureMediaOptimization`. Import `FilePorter.Processing.Media.Common` for the registration and `FilePorter.Processing.Media.Contracts` for `NativeMediaOptions`. The host supplies the tool binaries if it uses native processing. Set the allowed purposes, maximum input bytes, maximum concurrency, job timeout and minimum savings. Format conversion requires a `MediaConversion` rule for the specific purpose and input type. Both stream and direct uploads validate original declarations before applying any optimizer. The selected bytes are verified and scanned before publication. Invalid or insufficiently smaller candidates fall back to the original.

## Logging

FilePorter uses your `ILogger<T>` configuration when logging is enabled. Use `EnableLogging(false)` to turn off FilePorter operation and scan recovery logs. Host logging remains independently configured.