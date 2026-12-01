using System.Runtime.InteropServices;
using Benchmarks.Common.Simulation;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Hex1b;
using V2.Hex1b;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: opts.CandleCount);

using var session = new Hex1bTradingSession(opts, service, tracker);
using var cts = new CancellationTokenSource();

await using var terminal = Hex1bTerminal.CreateBuilder()
    .WithHex1bApp(o =>
    {
        o.FrameRateLimitMs = 33;
        o.Metrics = session.Metrics;
    }, app =>
    {
        session.App = app;
        return session.BuildApp;
    })
    .Build();

void TriggerShutdown()
{
    if (!cts.IsCancellationRequested)
    {
        cts.Cancel();
        session.App?.RequestStop();
    }
}

session.RequestShutdown = TriggerShutdown;

using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
{
    ctx.Cancel = true;
    TriggerShutdown();
});
using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
{
    ctx.Cancel = true;
    TriggerShutdown();
});
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    TriggerShutdown();
};

try
{
    await session.RunWithStreamAsync(terminal, cts.Token);
}
finally
{
    cts.Cancel();
    session.CompleteTracking();
    BenchmarkResultWriter.Save("V2.Hex1b", Hex1bTradingSession.PackageVersion, opts, tracker);
}
