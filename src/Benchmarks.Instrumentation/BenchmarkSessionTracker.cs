using System.Diagnostics;

namespace Benchmarks.Instrumentation;

public sealed record DetailedSessionMetrics(
    ResourceSample Initial,
    ResourceSample Final,
    long PeakWorkingSet,
    double FirstRenderMs,
    double FirstMeaningfulScreenMs,
    long EventsReceived,
    long FramesRendered,
    LatencySummary RenderStats,
    LatencySummary EventApplyStats,
    LatencySummary ChartDrawStats,
    LatencySummary InputToScreenStats,
    double TotalDurationSec,
    long GeneratedQuoteUpdates,
    long GeneratedQuoteBatches,
    long ConsumedQuoteUpdates,
    long ConsumedQuoteBatches,
    long ConsumedControlEvents,
    long DroppedQuoteBatches,
    long DroppedControlEvents);

public sealed class BenchmarkSessionTracker
{
    private readonly Stopwatch _sessionWatch = Stopwatch.StartNew();
    private readonly Stopwatch _steadyWatch = Stopwatch.StartNew();
    private readonly ProcessResourceMonitor _monitor = new();
    private readonly LatencyRecorder _renderLatency = new();
    private readonly LatencyRecorder _eventApplyLatency = new();
    private readonly LatencyRecorder _chartDrawLatency = new();
    private readonly LatencyRecorder _inputToScreenLatency = new();

    private ResourceSample _initialSample;
    private long _peakWorkingSet;
    private long _eventsReceived;
    private long _framesRendered;
    private double? _firstRenderMs;
    private double? _firstMeaningfulScreenMs;

    private long _generatedQuoteUpdates;
    private long _generatedQuoteBatches;
    private long _consumedQuoteUpdates;
    private long _consumedQuoteBatches;
    private long _consumedControlEvents;
    private long _droppedQuoteBatches;
    private long _droppedControlEvents;

    private long _baselineGenUpdates;
    private long _baselineGenBatches;
    private long _baselineDroppedQuotes;
    private long _baselineDroppedControl;

    public BenchmarkSessionTracker()
    {
        _initialSample = _monitor.Sample();
        _peakWorkingSet = _initialSample.WorkingSetBytes;
    }

    public void BeginSteadyState(
        long currentGeneratedQuoteUpdates = 0,
        long currentGeneratedQuoteBatches = 0,
        long currentDroppedQuoteBatches = 0,
        long currentDroppedControlEvents = 0)
    {
        _initialSample = _monitor.Sample();
        Volatile.Write(ref _peakWorkingSet, _initialSample.WorkingSetBytes);
        Interlocked.Exchange(ref _eventsReceived, 0);
        Interlocked.Exchange(ref _framesRendered, 0);
        Interlocked.Exchange(ref _consumedQuoteUpdates, 0);
        Interlocked.Exchange(ref _consumedQuoteBatches, 0);
        Interlocked.Exchange(ref _consumedControlEvents, 0);

        Volatile.Write(ref _baselineGenUpdates, currentGeneratedQuoteUpdates);
        Volatile.Write(ref _baselineGenBatches, currentGeneratedQuoteBatches);
        Volatile.Write(ref _baselineDroppedQuotes, currentDroppedQuoteBatches);
        Volatile.Write(ref _baselineDroppedControl, currentDroppedControlEvents);

        _renderLatency.Reset();
        _eventApplyLatency.Reset();
        _chartDrawLatency.Reset();
        _inputToScreenLatency.Reset();
        _steadyWatch.Restart();
    }

    public void RecordEvents(int count = 1)
    {
        Interlocked.Add(ref _eventsReceived, count);
    }

    public void RecordConsumedQuoteBatch(int quoteCount)
    {
        Interlocked.Increment(ref _consumedQuoteBatches);
        Interlocked.Add(ref _consumedQuoteUpdates, quoteCount);
        Interlocked.Add(ref _eventsReceived, quoteCount);
    }

    public void RecordConsumedQuoteBatchesAndUpdates(int batches, int quoteUpdates)
    {
        if (batches > 0) Interlocked.Add(ref _consumedQuoteBatches, batches);
        if (quoteUpdates > 0)
        {
            Interlocked.Add(ref _consumedQuoteUpdates, quoteUpdates);
            Interlocked.Add(ref _eventsReceived, quoteUpdates);
        }
    }

    public void RecordConsumedControlEvent()
    {
        Interlocked.Increment(ref _consumedControlEvents);
        Interlocked.Increment(ref _eventsReceived);
    }

    public void SetProducerTotals(long generatedQuoteUpdates, long generatedQuoteBatches, long droppedQuoteBatches, long droppedControlEvents)
    {
        Volatile.Write(ref _generatedQuoteUpdates, Math.Max(0, generatedQuoteUpdates - Volatile.Read(ref _baselineGenUpdates)));
        Volatile.Write(ref _generatedQuoteBatches, Math.Max(0, generatedQuoteBatches - Volatile.Read(ref _baselineGenBatches)));
        Volatile.Write(ref _droppedQuoteBatches, Math.Max(0, droppedQuoteBatches - Volatile.Read(ref _baselineDroppedQuotes)));
        Volatile.Write(ref _droppedControlEvents, Math.Max(0, droppedControlEvents - Volatile.Read(ref _baselineDroppedControl)));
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

    public void RecordExternalFrameMs(double ms)
    {
        _renderLatency.RecordMs(Math.Max(0.0, ms));
        long frames = Interlocked.Increment(ref _framesRendered);
        if (frames == 1 && _firstRenderMs is null)
        {
            _firstRenderMs = Math.Round(_sessionWatch.Elapsed.TotalMilliseconds, 3);
        }
    }

    public void MarkMeaningfulScreenRendered()
    {
        _firstMeaningfulScreenMs ??= Math.Round(_sessionWatch.Elapsed.TotalMilliseconds, 3);
    }

    public void RecordEventApply(long startTimestamp)
    {
        _eventApplyLatency.RecordTicks(startTimestamp, Stopwatch.GetTimestamp());
    }

    public void RecordChartDraw(long startTimestamp)
    {
        _chartDrawLatency.RecordTicks(startTimestamp, Stopwatch.GetTimestamp());
    }

    public void RecordInputToScreenMs(double ms)
    {
        _inputToScreenLatency.RecordMs(ms);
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
        var d = CompleteDetailed();
        return (
            d.Initial,
            d.Final,
            d.PeakWorkingSet,
            d.FirstRenderMs,
            d.EventsReceived,
            d.FramesRendered,
            d.RenderStats,
            d.TotalDurationSec);
    }

    public DetailedSessionMetrics CompleteDetailed()
    {
        var final = _monitor.Sample();
        long peak = Math.Max(_peakWorkingSet, final.WorkingSetBytes);
        double firstMs = _firstRenderMs ?? Math.Round(_sessionWatch.Elapsed.TotalMilliseconds, 3);
        double firstMeaningful = _firstMeaningfulScreenMs ?? firstMs;

        return new DetailedSessionMetrics(
            Initial: _initialSample,
            Final: final,
            PeakWorkingSet: peak,
            FirstRenderMs: firstMs,
            FirstMeaningfulScreenMs: firstMeaningful,
            EventsReceived: Interlocked.Read(ref _eventsReceived),
            FramesRendered: Interlocked.Read(ref _framesRendered),
            RenderStats: _renderLatency.Summarize(),
            EventApplyStats: _eventApplyLatency.Summarize(),
            ChartDrawStats: _chartDrawLatency.Summarize(),
            InputToScreenStats: _inputToScreenLatency.Summarize(),
            TotalDurationSec: Math.Round(_steadyWatch.Elapsed.TotalSeconds, 4),
            GeneratedQuoteUpdates: Volatile.Read(ref _generatedQuoteUpdates),
            GeneratedQuoteBatches: Volatile.Read(ref _generatedQuoteBatches),
            ConsumedQuoteUpdates: Interlocked.Read(ref _consumedQuoteUpdates),
            ConsumedQuoteBatches: Interlocked.Read(ref _consumedQuoteBatches),
            ConsumedControlEvents: Interlocked.Read(ref _consumedControlEvents),
            DroppedQuoteBatches: Volatile.Read(ref _droppedQuoteBatches),
            DroppedControlEvents: Volatile.Read(ref _droppedControlEvents));
    }
}
