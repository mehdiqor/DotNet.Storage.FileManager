using FilePorter.Application.Contracts.Operations;

namespace FilePorter.Application.Interfaces;

public interface IMediaOptimizer
{
    Task<Stream?> OptimizeAsync(
        MediaOptimizationInput input,
        CancellationToken cancellationToken);

    async Task<MediaOptimizationResult?> ProcessAsync(
        MediaOptimizationInput input,
        CancellationToken cancellationToken)
    {
        var content = await OptimizeAsync(input, cancellationToken);
        return content is null ? null : new MediaOptimizationResult(content, input.MediaType);
    }
}