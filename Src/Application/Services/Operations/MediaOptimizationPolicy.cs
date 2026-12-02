using FileManager.Application.Contracts.Operations;
using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Services.Operations;

internal sealed class MediaOptimizationPolicy(MediaOptimizationOptions options, TimeProvider clock) : IDisposable
{
    internal MediaOptimizationOptions Options { get; } = options;
    internal SemaphoreSlim Slots { get; } = new(options.ConcurrentJobs);

    internal bool Allows(FileSnapshot file)
    {
        if (file.State != FileLifecycle.Available || file.Upload.IsContentAnchor ||
            !Options.Purposes.Contains(file.Upload.Purpose))
            return false;

        if (Options.Start is not { } start || Options.End is not { } end)
            return true;

        var localTime = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Options.TimeZone ?? TimeZoneInfo.Utc);
        var timeOfDay = TimeOnly.FromDateTime(localTime.DateTime);
        if (start < end)
            return timeOfDay >= start && timeOfDay < end;

        return timeOfDay >= start || timeOfDay < end;
    }

    public void Dispose() => Slots.Dispose();
}