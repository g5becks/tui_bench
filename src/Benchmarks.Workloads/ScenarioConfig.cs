namespace Benchmarks.Workloads;

public enum BenchmarkScenarioKind
{
    MinimalStatic = 1,
    IdleDashboard = 2,
    TypicalSwing = 3,
    HeavyUpdates = 4,
    HighVolumeStress = 5,
    LargeHistory = 6,
    ChartInteraction = 7,
    ConcurrentInteraction = 8,
    ComponentLifecycle = 9,
    TerminalResize = 10,
    SoakTest = 11
}

public sealed record ScenarioConfig(
    BenchmarkScenarioKind Scenario,
    int WatchlistCount,
    int HistoryCount,
    int CandleCount,
    int UpdatesPerSecond,
    int DurationSeconds,
    string Description)
{
    public static ScenarioConfig For(BenchmarkScenarioKind kind) => kind switch
    {
        BenchmarkScenarioKind.MinimalStatic => new(kind, 10, 10, 50, 0, 5, "Minimal persistent screen baseline"),
        BenchmarkScenarioKind.IdleDashboard => new(kind, 500, 500, 200, 0, 5, "Complete trading dashboard, 0 incoming updates"),
        BenchmarkScenarioKind.TypicalSwing => new(kind, 500, 500, 200, 10, 10, "500-symbol watchlist, 10 updates/sec"),
        BenchmarkScenarioKind.HeavyUpdates => new(kind, 5000, 500, 200, 100, 10, "5,000-symbol watchlist, 100 updates/sec"),
        BenchmarkScenarioKind.HighVolumeStress => new(kind, 5000, 5000, 2000, 1000, 10, "5,000-symbol watchlist, 1,000 updates/sec stress"),
        BenchmarkScenarioKind.LargeHistory => new(kind, 500, 100_000, 200, 1, 10, "100,000-row trade history dataset"),
        BenchmarkScenarioKind.ChartInteraction => new(kind, 500, 500, 100_000, 10, 10, "100,000 historical candles chart pan/zoom + streaming"),
        BenchmarkScenarioKind.ConcurrentInteraction => new(kind, 500, 500, 2000, 50, 10, "Simultaneous updates + navigation + dialog + form"),
        BenchmarkScenarioKind.ComponentLifecycle => new(kind, 500, 500, 200, 10, 10, "Repeated modal/panel open-close lifecycle"),
        BenchmarkScenarioKind.TerminalResize => new(kind, 500, 500, 200, 10, 10, "Repeated terminal resize 80x24 <-> 200x60"),
        BenchmarkScenarioKind.SoakTest => new(kind, 500, 5000, 2000, 20, 7200, "Continuous 2-hour soak test (or configurable duration)"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
