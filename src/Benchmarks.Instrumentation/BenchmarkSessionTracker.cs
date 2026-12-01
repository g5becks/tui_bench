using System.Diagnostics;

namespace Benchmarks.Instrumentation;

public sealed class BenchmarkSessionTracker
{
    private readonly Stopwatch _sessionWatch = Stopwatch.StartNew();
    private readonly ProcessResourceMonitor _monitor = new();
    private readonly LatencyRecorder _renderLatency = new();
    private readonly ResourceSample _initialSample;
    private long _peakWorkingSet;
    private long _eventsReceived;
    private long _framesRendered;
    private double? _firstRenderMs;

    public BenchmarkSessionTracker()
    {
        _initialSample = _monitor.Sample();
        _peakWorkingSet = _initialSample.WorkingSetBytes;
    }

    public void RecordEvents(int count = 1)
    {
        Interlocked.Add(ref _eventsReceived, count);
    }

    public long BeginFrame() => Stopwatch.GetTimestamp();

    public void EndFrame(long startTimestamp)
    {
        long end = Stopwatch.GetTimestamp();
        _renderLatency.RecordTicks(startTimestamp, end);
        long frames = Interlocked.Increment(ref _framesRendered);
        if (frames == 1 && _firstRenderMs is null)
        {
            _firstRenderMs = Math.Round(_sessionWatch.Elapsed.TotalMilliseconds, 3);
        }
    }

    public void SamplePeak()
    {
        var s = _monitor.Sample();
        long current = Volatile.Read(ref _peakWorkingSet);
        if (s.WorkingSetBytes > current)
            Volatile.Write(ref _peakWorkingSet, s.WorkingSetBytes);
    }

    public (ResourceSample Initial, ResourceSample Final, long PeakWorkingSet, double FirstRenderMs, long EventsReceived, long FramesRendered, LatencySummary RenderStats, double TotalDurationSec) Complete()
    {
        var final = _monitor.Sample();
        long peak = Math.Max(_peakWorkingSet, final.WorkingSetBytes);
        return (
            _initialSample,
            final,
            peak,
            _firstRenderMs ?? Math.Round(_sessionWatch.Elapsed.TotalMilliseconds, 3),
            Interlocked.Read(ref _eventsReceived),
            Interlocked.Read(ref _framesRendered),
            _renderLatency.Summarize(),
            Math.Round(_sessionWatch.Elapsed.TotalSeconds, 4));
    }
}
