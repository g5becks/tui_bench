using Benchmarks.Instrumentation;

namespace Benchmarks.Workloads;

public static class BenchmarkResultWriter
{
    public static void Save(
        string framework,
        string version,
        BenchmarkRunOptions opts,
        BenchmarkSessionTracker tracker,
        string? notes = null)
    {
        if (string.IsNullOrWhiteSpace(opts.MetricsOutPath))
            return;

        var d = tracker.CompleteDetailed();
        var result = new BenchmarkRunResult(
            Framework: framework,
            PackageVersion: version,
            Scenario: opts.Scenario,
            WatchlistCount: opts.WatchlistCount,
            HistoryCount: opts.HistoryCount,
            CandleCount: opts.CandleCount,
            ConfiguredUpdatesPerSecond: opts.UpdatesPerSecond,
            DurationSeconds: d.TotalDurationSec,
            StartupToFirstRenderMs: d.FirstRenderMs,
            InitialWorkingSetBytes: d.Initial.WorkingSetBytes,
            PeakWorkingSetBytes: d.PeakWorkingSet,
            FinalWorkingSetBytes: d.Final.WorkingSetBytes,
            FinalManagedHeapBytes: d.Final.ManagedHeapBytes,
            TotalAllocatedBytes: d.Final.TotalAllocatedBytes - d.Initial.TotalAllocatedBytes,
            Gen0Delta: d.Final.Gen0Collections - d.Initial.Gen0Collections,
            Gen1Delta: d.Final.Gen1Collections - d.Initial.Gen1Collections,
            Gen2Delta: d.Final.Gen2Collections - d.Initial.Gen2Collections,
            TotalCpuSeconds: Math.Round(d.Final.CpuTimeSeconds - d.Initial.CpuTimeSeconds, 4),
            AverageCpuPercent: d.TotalDurationSec > 0 ? Math.Round(((d.Final.CpuTimeSeconds - d.Initial.CpuTimeSeconds) / d.TotalDurationSec) * 100.0, 2) : 0,
            EventsReceived: d.EventsReceived,
            FramesRendered: d.FramesRendered,
            RenderDurationMs: d.RenderStats,
            Notes: notes,
            WarmupSeconds: opts.WarmupSeconds,
            StartupToFirstMeaningfulScreenMs: d.FirstMeaningfulScreenMs,
            EventApplyDurationMs: d.EventApplyStats.Count > 0 ? d.EventApplyStats : null,
            ChartDrawDurationMs: d.ChartDrawStats.Count > 0 ? d.ChartDrawStats : null,
            InputToScreenDurationMs: d.InputToScreenStats.Count > 0 ? d.InputToScreenStats : null,
            GeneratedQuoteUpdates: d.GeneratedQuoteUpdates,
            GeneratedQuoteBatches: d.GeneratedQuoteBatches,
            ConsumedQuoteUpdates: d.ConsumedQuoteUpdates,
            ConsumedQuoteBatches: d.ConsumedQuoteBatches,
            ConsumedControlEvents: d.ConsumedControlEvents,
            DroppedQuoteBatches: d.DroppedQuoteBatches,
            DroppedControlEvents: d.DroppedControlEvents);

        ProcessResourceMonitor.WriteReport(opts.MetricsOutPath, WorkloadsJsonContext.Default.BenchmarkRunResult, result);
    }
}
