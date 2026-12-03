namespace FileManager.Processing.Media.Application.Contracts;

/// <summary>Sets executable paths and resource limits for native format handlers.</summary>
public sealed record NativeMediaOptions(
    string ImageMagick = "magick",
    string FFmpeg = "ffmpeg",
    string FFprobe = "ffprobe",
    int MaximumDimension = 4096,
    long MaximumPixels = 16_777_216,
    long MemoryBytes = 128L * 1024 * 1024,
    long DiskBytes = 256L * 1024 * 1024,
    int MaximumProbeBytes = 4 * 1024 * 1024,
    TimeSpan? ProcessTimeout = null,
    string? ScratchDirectory = null);