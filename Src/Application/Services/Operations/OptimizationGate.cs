namespace FileManager.Application.Services.Operations;

internal sealed class OptimizationGate(int concurrency) : IDisposable
{
    internal SemaphoreSlim Slots { get; } = new(concurrency);
    public void Dispose() => Slots.Dispose();
}