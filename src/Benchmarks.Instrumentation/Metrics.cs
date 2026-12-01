using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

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

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ResourceSample))]
[JsonSerializable(typeof(LatencySummary))]
public sealed partial class InstrumentationJsonContext : JsonSerializerContext;

/// <summary>
/// Thread-safe bounded-memory latency recorder using Welford streaming statistics (exact Count/Min/Max/Mean/StdDev)
/// combined with Vitter Algorithm R reservoir sampling for bounded P50/P95/P99 quantiles even across multi-hour runs.
/// </summary>
public sealed class LatencyRecorder
{
    public const int DefaultMaxSamples = 8192;

    private readonly double[] _reservoir;
    private readonly object _lock = new();
    private long _count;
    private double _min = double.MaxValue;
    private double _max = double.MinValue;
    private double _mean;
    private double _m2;
    private ulong _rngState = 0x9E3779B97F4A7C15UL;

    public LatencyRecorder(int maxSamples = DefaultMaxSamples)
    {
        _reservoir = new double[Math.Max(64, maxSamples)];
    }

    public void Reset()
    {
        lock (_lock)
        {
            _count = 0;
            _min = double.MaxValue;
            _max = double.MinValue;
            _mean = 0;
            _m2 = 0;
            _rngState = 0x9E3779B97F4A7C15UL;
        }
    }

    public void RecordTicks(long startTimestamp, long endTimestamp)
    {
        double ms = Math.Max(0.0, (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency);
        RecordMs(ms);
    }

    public void RecordMs(double ms)
    {
        lock (_lock)
        {
            _count++;
            if (ms < _min) _min = ms;
            if (ms > _max) _max = ms;

            double delta = ms - _mean;
            _mean += delta / _count;
            double delta2 = ms - _mean;
            _m2 += delta * delta2;

            if (_count <= _reservoir.Length)
            {
                _reservoir[_count - 1] = ms;
            }
            else
            {
                ulong j = NextRandom((ulong)_count);
                if (j < (ulong)_reservoir.Length)
                {
                    _reservoir[j] = ms;
                }
            }
        }
    }

    private ulong NextRandom(ulong exclusiveMax)
    {
        // SplitMix64 step inside lock: zero-allocation fast PRNG
        _rngState += 0x9E3779B97F4A7C15UL;
        ulong z = _rngState;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return z % exclusiveMax;
    }

    public LatencySummary Summarize()
    {
        double[] sampleCopy;
        long totalCount;
        double min, max, mean, m2;

        lock (_lock)
        {
            totalCount = _count;
            if (totalCount == 0)
                return new LatencySummary(0, 0, 0, 0, 0, 0, 0, 0);

            int filled = (int)Math.Min(totalCount, _reservoir.Length);
            sampleCopy = new double[filled];
            Array.Copy(_reservoir, sampleCopy, filled);
            min = _min;
            max = _max;
            mean = _mean;
            m2 = _m2;
        }

        Array.Sort(sampleCopy);
        double variance = totalCount > 0 ? m2 / totalCount : 0;

        return new LatencySummary(
            Count: (int)Math.Min(int.MaxValue, totalCount),
            MinMs: Math.Round(min, 4),
            P50Ms: Math.Round(Percentile(sampleCopy, 0.50), 4),
            P95Ms: Math.Round(Percentile(sampleCopy, 0.95), 4),
            P99Ms: Math.Round(Percentile(sampleCopy, 0.99), 4),
            MaxMs: Math.Round(max, 4),
            MeanMs: Math.Round(mean, 4),
            StdDevMs: Math.Round(Math.Sqrt(Math.Max(0, variance)), 4));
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

    public static void WriteReport<T>(string path, JsonTypeInfo<T> typeInfo, T payload)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(payload, typeInfo);
        File.WriteAllText(path, json);
    }
}
