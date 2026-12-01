using System.Diagnostics;
using System.Text.Json;

namespace Benchmarks.Instrumentation;

public sealed record ResourceSample(
    double ElapsedSeconds,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    long ManagedHeapBytes,
    long TotalAllocatedBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    double CpuTimeSeconds,
    double CpuPercent);

public sealed record LatencySummary(
    int Count,
    double MinMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double MeanMs,
    double StdDevMs);

public sealed class LatencyRecorder
{
    private readonly List<double> _samplesMs = new(4096);
    private readonly object _lock = new();

    public void RecordTicks(long startTimestamp, long endTimestamp)
    {
        double ms = (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency;
        lock (_lock)
        {
            _samplesMs.Add(ms);
        }
    }

    public void RecordMs(double ms)
    {
        lock (_lock)
        {
            _samplesMs.Add(ms);
        }
    }

    public LatencySummary Summarize()
    {
        double[] copy;
        lock (_lock)
        {
            if (_samplesMs.Count == 0)
                return new LatencySummary(0, 0, 0, 0, 0, 0, 0, 0);
            copy = [.. _samplesMs];
        }

        Array.Sort(copy);
        int n = copy.Length;
        double mean = copy.Average();
        double variance = copy.Sum(x => (x - mean) * (x - mean)) / n;

        return new LatencySummary(
            Count: n,
            MinMs: Math.Round(copy[0], 4),
            P50Ms: Math.Round(Percentile(copy, 0.50), 4),
            P95Ms: Math.Round(Percentile(copy, 0.95), 4),
            P99Ms: Math.Round(Percentile(copy, 0.99), 4),
            MaxMs: Math.Round(copy[^1], 4),
            MeanMs: Math.Round(mean, 4),
            StdDevMs: Math.Round(Math.Sqrt(variance), 4));
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 1) return sorted[0];
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }
}

public sealed class ProcessResourceMonitor
{
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly Stopwatch _wallWatch = Stopwatch.StartNew();
    private TimeSpan _lastCpu;
    private double _lastWallSec;

    public ProcessResourceMonitor()
    {
        _lastCpu = _process.TotalProcessorTime;
        _lastWallSec = 0;
    }

    public ResourceSample Sample()
    {
        _process.Refresh();
        double wall = _wallWatch.Elapsed.TotalSeconds;
        TimeSpan cpu = _process.TotalProcessorTime;
        double dt = Math.Max(0.0001, wall - _lastWallSec);
        double dCpu = (cpu - _lastCpu).TotalSeconds;
        double cpuPct = (dCpu / dt) * 100.0;

        _lastCpu = cpu;
        _lastWallSec = wall;

        return new ResourceSample(
            ElapsedSeconds: Math.Round(wall, 3),
            WorkingSetBytes: _process.WorkingSet64,
            PrivateMemoryBytes: _process.PrivateMemorySize64,
            ManagedHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
            TotalAllocatedBytes: GC.GetTotalAllocatedBytes(precise: false),
            Gen0Collections: GC.CollectionCount(0),
            Gen1Collections: GC.CollectionCount(1),
            Gen2Collections: GC.CollectionCount(2),
            CpuTimeSeconds: Math.Round(cpu.TotalSeconds, 4),
            CpuPercent: Math.Round(cpuPct, 2));
    }

    public static void WriteReport(string path, object payload)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
