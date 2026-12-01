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

        var (init, fin, peak, firstMs, evCount, frames, renderStats, dur) = tracker.Complete();
        var result = new BenchmarkRunResult(
            Framework: framework,
            PackageVersion: version,
            Scenario: opts.Scenario,
            WatchlistCount: opts.WatchlistCount,
            HistoryCount: opts.HistoryCount,
            CandleCount: opts.CandleCount,
            ConfiguredUpdatesPerSecond: opts.UpdatesPerSecond,
            DurationSeconds: dur,
            StartupToFirstRenderMs: firstMs,
            InitialWorkingSetBytes: init.WorkingSetBytes,
            PeakWorkingSetBytes: peak,
            FinalWorkingSetBytes: fin.WorkingSetBytes,
            FinalManagedHeapBytes: fin.ManagedHeapBytes,
            TotalAllocatedBytes: fin.TotalAllocatedBytes - init.TotalAllocatedBytes,
            Gen0Delta: fin.Gen0Collections - init.Gen0Collections,
            Gen1Delta: fin.Gen1Collections - init.Gen1Collections,
            Gen2Delta: fin.Gen2Collections - init.Gen2Collections,
            TotalCpuSeconds: Math.Round(fin.CpuTimeSeconds - init.CpuTimeSeconds, 4),
            AverageCpuPercent: dur > 0 ? Math.Round(((fin.CpuTimeSeconds - init.CpuTimeSeconds) / dur) * 100.0, 2) : 0,
            EventsReceived: evCount,
            FramesRendered: frames,
            RenderDurationMs: renderStats,
            Notes: notes);

        ProcessResourceMonitor.WriteReport(opts.MetricsOutPath, result);
    }
}
