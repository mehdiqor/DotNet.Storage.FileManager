using System.Buffers;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using FileManager.Processing.ClamAv.Application.Contracts;
using FilePorter.Application.Contracts;
using FilePorter.Application.Interfaces;
using FilePorter.Domain.Exceptions;

namespace FileManager.Processing.ClamAv.Infrastructure.Services;

/// <summary>Streaming ClamAV protocol client. Reads a complete NUL-terminated verdict before trusting it.</summary>
internal sealed class ClamAvScanningService(ClamAvOptions options) : IVirusScanningService
{
    private readonly ClamAvOptions _options = options;

    public async Task<ScanResult> ScanAsync(
        Stream content,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (content is null)
            throw new FileOperationException(FileError.InvalidRequest);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.ScanTimeoutSeconds));
        var buffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        try
        {
            using var client = new TcpClient();
            await ConnectAsync(client, timeout.Token);
            await using var network = client.GetStream();
            await network.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);
            var length = new byte[4];
            var total = 0L;
            while (true)
            {
                var count = await content.ReadAsync(buffer.AsMemory(0, 32 * 1024), timeout.Token);
                if (count == 0)
                    break;

                total += count;
                if (_options.MaxFileSizeBytes > 0 && total > _options.MaxFileSizeBytes)
                    return new ScanResult(ScanVerdict.Unscanned, ScanReason.InputLimit);

                BinaryPrimitives.WriteInt32BigEndian(length, count);
                await network.WriteAsync(length, timeout.Token);
                await network.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
            }

            Array.Clear(length);
            await network.WriteAsync(length, timeout.Token);
            var result = await ReadReplyAsync(network, timeout.Token);
            if (string.Equals(result, "stream: OK", StringComparison.Ordinal))
                return new ScanResult(ScanVerdict.Clean);
            if (result is not null && result.StartsWith("stream: ", StringComparison.Ordinal) &&
                result.EndsWith(" FOUND", StringComparison.Ordinal))
                return new ScanResult(ScanVerdict.Infected);
            if (result?.Contains("size limit", StringComparison.OrdinalIgnoreCase) == true)
                return new ScanResult(ScanVerdict.Unscanned, ScanReason.InputLimit);

            return new ScanResult(ScanVerdict.Unscanned, ScanReason.ScannerUnavailable);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is IOException or SocketException or OperationCanceledException)
        {
            return new ScanResult(ScanVerdict.Unscanned, ScanReason.ScannerUnavailable);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    public async Task<bool> HealthAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.ConnectionTimeoutSeconds));
        try
        {
            using var client = new TcpClient();
            await ConnectAsync(client, timeout.Token);
            await using var network = client.GetStream();
            await network.WriteAsync("zPING\0"u8.ToArray(), timeout.Token);
            return await ReadReplyAsync(network, timeout.Token) == "PONG";
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is IOException or SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    private async Task ConnectAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.ConnectionTimeoutSeconds));
        await client.ConnectAsync(_options.Server, _options.Port, timeout.Token);
    }

    private static async Task<string?> ReadReplyAsync(Stream stream, CancellationToken ct)
    {
        var reply = new byte[4096];
        var total = 0;
        while (total < reply.Length)
        {
            var count = await stream.ReadAsync(reply.AsMemory(total), ct);
            if (count == 0)
                return null;

            var terminator = Array.IndexOf(reply, (byte)0, total, count);
            if (terminator >= 0)
                return Encoding.UTF8.GetString(reply, 0, terminator);

            total += count;
        }

        return null;
    }
}