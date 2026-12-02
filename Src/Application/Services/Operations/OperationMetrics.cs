using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace FileManager.Application.Services.Operations;

internal static class OperationMetrics
{
    internal static readonly ActivitySource Traces = new("FileManager");
    private static readonly Meter Meter = new("FileManager");
    internal static readonly Counter<long> Uploaded = Meter.CreateCounter<long>("filemanager.upload.bytes", "By");
    internal static readonly Counter<long> Downloaded = Meter.CreateCounter<long>("filemanager.download.bytes", "By");
    internal static readonly Counter<long> Migration = Meter.CreateCounter<long>("filemanager.migration.objects");
    internal static readonly Counter<long> Savings = Meter.CreateCounter<long>("filemanager.optimization.saved", "By");
    internal static readonly Counter<long> Cleanup = Meter.CreateCounter<long>("filemanager.cleanup.completed");
    internal static readonly Histogram<double> WorkLag = Meter.CreateHistogram<double>("filemanager.work.lag", "s");
    internal static readonly Counter<long> Retries = Meter.CreateCounter<long>("filemanager.work.retry");
}