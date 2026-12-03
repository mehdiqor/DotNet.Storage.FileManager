using System.Globalization;
using FileManager.Processing.Media.Application.Contracts;
using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Interfaces.Operations;

namespace FileManager.Processing.Media.Infrastructure.Services;

internal abstract class NativeMediaOptimizer(
    NativeMediaOptions options,
    string inputType,
    string inputExtension,
    string outputType,
    string outputExtension) : IMediaOptimizer
{
    protected NativeMediaOptions Options { get; } = options;

    protected abstract Task<bool> CreateCandidateAsync(
        string source,
        string destination,
        string directory,
        long length,
        CancellationToken cancellationToken);

    public async Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken)
    {
        var result = await ProcessAsync(input, cancellationToken);
        return result?.Content;
    }

    public async Task<MediaOptimizationResult?> ProcessAsync(
        MediaOptimizationInput input,
        CancellationToken cancellationToken)
    {
        if (input.MediaType != inputType || input.Length <= 0 || input.Length > Options.DiskBytes / 2 ||
            (inputType != outputType && input.AllowedOutputMediaType != outputType))
            return null;

        var root = Options.ScratchDirectory ?? Path.GetTempPath();
        Directory.CreateDirectory(root);
        var directory = Directory.CreateTempSubdirectory("filemanager-media-").FullName;
        if (Options.ScratchDirectory is not null)
        {
            var target = Path.Combine(root, Path.GetFileName(directory));
            Directory.Delete(directory);
            directory = OperatingSystem.IsWindows()
                ? Directory.CreateDirectory(target).FullName
                : Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        }

        var source = Path.Combine(directory, $"input.{inputExtension}");
        var candidate = Path.Combine(directory, $"output.{outputExtension}");
        try
        {
            await using (var file = File.Create(source))
            {
                await input.Content.CopyToAsync(file, cancellationToken);
                if (file.Length != input.Length)
                    return null;
            }

            var valid = await CreateCandidateAsync(source, candidate, directory, input.Length, cancellationToken);
            if (!valid || !File.Exists(candidate) || new FileInfo(candidate).Length >= input.Length)
                return null;

            // Move the verified output out of the scratch directory and give it delete-on-close ownership.
            var result = Path.Combine(root, $"filemanager-candidate-{Guid.NewGuid():N}.{outputExtension}");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(candidate, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(candidate, result);
            try
            {
                return new MediaOptimizationResult(new FileStream(
                    result,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    4096,
                    FileOptions.Asynchronous | FileOptions.DeleteOnClose), outputType);
            }
            catch
            {
                File.Delete(result);
                throw;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    protected string[] Limits() =>
        ["-limit", "thread", "1", "-limit", "memory", Number(Options.MemoryBytes), "-limit", "map", "0",
            "-limit", "disk", Number(Options.DiskBytes / 2), "-limit", "width", Number(Options.MaximumDimension),
            "-limit", "height", Number(Options.MaximumDimension), "-limit", "area", Number(Options.MaximumPixels)];

    protected static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}