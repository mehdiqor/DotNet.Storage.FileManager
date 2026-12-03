using FilePorter.Application.Contracts.Operations;

namespace FilePorter.Application.Interfaces.Operations;

/// <summary>Returns a caller-owned candidate only after establishing format-specific equivalence.</summary>
public interface IMediaOptimizer
{
    Task<Stream?> OptimizeAsync(MediaOptimizationInput input, CancellationToken cancellationToken);

    /// <summary>Returns the verified output format and transfers output stream ownership to the caller.</summary>
    async Task<MediaOptimizationResult?> ProcessAsync(
        MediaOptimizationInput input,
        CancellationToken cancellationToken)
    {
        var content = await OptimizeAsync(input, cancellationToken);
        return content is null ? null : new MediaOptimizationResult(content, input.MediaType);
    }
}