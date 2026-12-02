using FileManager.Application.Contracts;
using FileManager.Application.Contracts.Operations;

namespace FileManager.Application.Interfaces.Operations;

public interface IRepresentationOptimizer
{
    Task<OptimizationPage> RunPageAsync(
        FileActor actor,
        Guid? after = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<OptimizationOutcome> RunAsync(
        FileActor actor,
        Guid fileId,
        CancellationToken cancellationToken = default);
}