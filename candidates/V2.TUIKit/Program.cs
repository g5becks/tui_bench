using System.Runtime.InteropServices;
using Benchmarks.Common.Simulation;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using TUIKit.Hosting;
using V2.TUIKit;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: opts.CandleCount);

using var session = new TuiKitTradingSession(opts, service, tracker);
using var cts = new CancellationTokenSource();
TuiApplication? appRef = null;
Task? pumpTask = null;

void TriggerShutdown()
{
    if (!cts.IsCancellationRequested)
    {
        cts.Cancel();
        appRef?.Post(() => appRef.Quit());
    }
}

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

await TuiApp.RunAsync(app =>
{
    appRef = app;
    session.ConfigureApplication(app);
    pumpTask = session.StartStreamingPumpAsync(app, cts.Token);
}, cts.Token);

cts.Cancel();
if (pumpTask is not null)
{
    try { await pumpTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch (OperationCanceledException) { }
}
session.CompleteTracking();
BenchmarkResultWriter.Save("V2.TUIKit", TuiKitTradingSession.PackageVersion, opts, tracker);
