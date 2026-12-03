using System.Buffers;
using System.Diagnostics;
using System.Text;
using FileManager.Processing.Media.Application.Contracts;

namespace FileManager.Processing.Media.Infrastructure.Services;

internal static class NativeCommand
{
    internal static async Task<string?> RunAsync(
        string binary,
        IReadOnlyList<string> arguments,
        string directory,
        NativeMediaOptions options,
        CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.ProcessTimeout ?? TimeSpan.FromSeconds(45));
        var settings = new ProcessStartInfo(binary)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        settings.Environment["MAGICK_TEMPORARY_PATH"] = directory;
        settings.Environment["MAGICK_THREAD_LIMIT"] = "1";
        foreach (var argument in arguments)
            settings.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = settings };
        try
        {
            if (!process.Start())
                return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }

        try
        {
            var stdout = CaptureAsync(process.StandardOutput.BaseStream, options.MaximumProbeBytes, limit.Token);
            var stderr = DrainAsync(process.StandardError.BaseStream, limit.Token);
            await process.WaitForExitAsync(limit.Token);
            await stderr;
            var result = await stdout;
            return process.ExitCode == 0 ? result : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<string?> CaptureAsync(Stream input, int maximum, CancellationToken ct)
    {
        using var data = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        var overflow = false;
        try
        {
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) != 0)
            {
                if (read > maximum - data.Length)
                    overflow = true;
                if (!overflow)
                    data.Write(buffer, 0, read);
            }

            return overflow ? null : Encoding.UTF8.GetString(data.GetBuffer(), 0, (int)data.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static async Task DrainAsync(Stream source, CancellationToken ct) =>
        await source.CopyToAsync(Stream.Null, ct);
}