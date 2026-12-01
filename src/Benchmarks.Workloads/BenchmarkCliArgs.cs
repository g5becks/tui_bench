using System.Text.Json.Serialization;
using Benchmarks.Instrumentation;

namespace Benchmarks.Workloads;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BenchmarkRunResult))]
public sealed partial class WorkloadsJsonContext : JsonSerializerContext;

public sealed record BenchmarkRunOptions(
    BenchmarkScenarioKind Scenario,
    int WatchlistCount,
    int HistoryCount,
    int CandleCount,
    int UpdatesPerSecond,
    int DurationSeconds,
    string? MetricsOutPath,
    bool AutoExitAfterDuration,
    int EditorLines = 100,
    string? WorkspaceConfigPath = null,
    int? IdleFps = null,
    string InitialTab = "Positions",
    int WarmupSeconds = 0)
{
    public static BenchmarkRunOptions Parse(string[] args)
    {
        var scenario = BenchmarkScenarioKind.TypicalSwing;
        int? watchlist = null;
        int? history = null;
        int? candles = null;
        int? rate = null;
        int? duration = null;
        string? metricsOut = null;
        bool autoExit = false;
        int editorLines = 100;
        string? wsConfig = null;
        int? idleFps = null;
        string initialTab = "Positions";
        int warmupSeconds = 0;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (a)
            {
                case "--scenario" when Next() is { } s && int.TryParse(s, out int sNum) && Enum.IsDefined(typeof(BenchmarkScenarioKind), sNum):
                    scenario = (BenchmarkScenarioKind)sNum;
                    break;
                case "--watchlist" when Next() is { } w && int.TryParse(w, out int wNum):
                    watchlist = wNum;
                    break;
                case "--history" when Next() is { } h && int.TryParse(h, out int hNum):
                    history = hNum;
                    break;
                case "--candles" when Next() is { } c && int.TryParse(c, out int cNum):
                    candles = cNum;
                    break;
                case "--rate" when Next() is { } r && int.TryParse(r, out int rNum):
                    rate = rNum;
                    break;
                case "--duration" when Next() is { } d && int.TryParse(d, out int dNum):
                    duration = dNum;
                    break;
                case "--metrics-out":
                    metricsOut = Next();
                    break;
                case "--auto-exit":
                    autoExit = true;
                    break;
                case "--editor-lines" when Next() is { } el && int.TryParse(el, out int elNum):
                    editorLines = elNum;
                    break;
                case "--workspace-config":
                    wsConfig = Next();
                    break;
                case "--idle-fps" when Next() is { } fps && int.TryParse(fps, out int fpsNum):
                    idleFps = fpsNum;
                    break;
                case "--initial-tab" when Next() is { } tab:
                    initialTab = tab;
                    break;
                case "--warmup" when Next() is { } wm && int.TryParse(wm, out int wmNum):
                    warmupSeconds = Math.Max(0, wmNum);
                    break;
            }
        }

        var defaults = ScenarioConfig.For(scenario);
        return new BenchmarkRunOptions(
            Scenario: scenario,
            WatchlistCount: watchlist ?? defaults.WatchlistCount,
            HistoryCount: history ?? defaults.HistoryCount,
            CandleCount: candles ?? defaults.CandleCount,
            UpdatesPerSecond: rate ?? defaults.UpdatesPerSecond,
            DurationSeconds: duration ?? defaults.DurationSeconds,
            MetricsOutPath: metricsOut,
            AutoExitAfterDuration: autoExit || metricsOut is not null,
            EditorLines: editorLines,
            WorkspaceConfigPath: wsConfig,
            IdleFps: idleFps,
            InitialTab: initialTab,
            WarmupSeconds: warmupSeconds);
    }
}

public sealed record BenchmarkRunResult(
    string Framework,
    string PackageVersion,
    BenchmarkScenarioKind Scenario,
    int WatchlistCount,
    int HistoryCount,
    int CandleCount,
    int ConfiguredUpdatesPerSecond,
    double DurationSeconds,
    double StartupToFirstRenderMs,
    long InitialWorkingSetBytes,
    long PeakWorkingSetBytes,
    long FinalWorkingSetBytes,
    long FinalManagedHeapBytes,
    long TotalAllocatedBytes,
    int Gen0Delta,
    int Gen1Delta,
    int Gen2Delta,
    double TotalCpuSeconds,
    double AverageCpuPercent,
    long EventsReceived,
    long FramesRendered,
    LatencySummary RenderDurationMs,
    string? Notes = null,
    int WarmupSeconds = 0,
    double? StartupToFirstMeaningfulScreenMs = null,
    LatencySummary? EventApplyDurationMs = null,
    LatencySummary? ChartDrawDurationMs = null,
    LatencySummary? InputToScreenDurationMs = null,
    long? GeneratedQuoteUpdates = null,
    long? GeneratedQuoteBatches = null,
    long? ConsumedQuoteUpdates = null,
    long? ConsumedQuoteBatches = null,
    long? ConsumedControlEvents = null,
    long? DroppedQuoteBatches = null,
    long? DroppedControlEvents = null);
