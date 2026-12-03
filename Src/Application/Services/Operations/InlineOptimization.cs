using FilePorter.Application.Contracts.Operations;
using FilePorter.Application.Contracts.Uploads;
using FilePorter.Application.Interfaces.Operations;
using FilePorter.Application.Services.Uploads;
using FilePorter.Domain.Exceptions;

namespace FilePorter.Application.Services.Operations;

internal sealed class InlineOptimization(
    UploadSpool spool,
    Func<string, IMediaOptimizer?> resolve,
    OptimizationLimits? limits = null)
{
    internal async Task<(VerifiedUpload Bytes, string MediaType)?> TryAsync(
        VerifiedUpload original,
        string purpose,
        string type,
        CancellationToken ct)
    {
        if (limits is null || !limits.Options.Purposes.Contains(purpose) ||
            original.Length > limits.Options.MaximumInputBytes || resolve(type) is not { } optimizer ||
            !await limits.Slots.WaitAsync(0, ct))
            return null;

        var options = limits.Options;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.JobTimeout ?? TimeSpan.FromSeconds(30));
        try
        {
            var conversion = options.Conversions?.SingleOrDefault(rule => rule.Purpose == purpose && rule.SourceMediaType == type);
            original.Stream.Position = 0;
            var input = new MediaOptimizationInput(
                original.Stream,
                type,
                original.Length,
                conversion?.TargetMediaType);
            var result = await optimizer.ProcessAsync(input, timeout.Token);
            if (result is null || ReferenceEquals(result.Content, original.Stream))
                return null;

            await using var candidate = result.Content;
            if (result.MediaType != type && result.MediaType != conversion?.TargetMediaType)
                return null;

            var policy = new UploadPurpose(original.Length, new HashSet<string> { result.MediaType });
            var verified = await spool.VerifyAsync(
                candidate,
                new UploadContent(result.MediaType),
                policy,
                timeout.Token);
            if (verified.Length < original.Length && 1 - (double)verified.Length / original.Length >= options.MinimumSavings)
                return (verified, result.MediaType);

            await verified.DisposeAsync();
            return null;
        }
        catch (Exception exception) when (!ct.IsCancellationRequested &&
            exception is FileOperationException or IOException or TimeoutException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            limits.Slots.Release();
        }
    }
}

internal sealed class OptimizationLimits(MediaOptimizationOptions options) : IDisposable
{
    internal MediaOptimizationOptions Options { get; } = options;
    internal SemaphoreSlim Slots { get; } = new(options.ConcurrentJobs);
    public void Dispose() => Slots.Dispose();
}