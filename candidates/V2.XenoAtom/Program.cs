using System.Runtime.InteropServices;
using Benchmarks.Common.Simulation;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using V2.XenoAtom;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Hosting;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: opts.CandleCount);

var appOptions = new TerminalAppOptions
{
    HostKind = TerminalHostKind.Fullscreen,
    ExitGesture = null // Managed explicitly via focus-aware Quit command & signals (TUI-06/TUI-08)
};

using var session = new XenoAtomTradingSession(opts, service, tracker, appOptions);
using var cts = new CancellationTokenSource();

void TriggerShutdown()
{
    if (!cts.IsCancellationRequested)
    {
        cts.Cancel();
        session.App.Post(() => session.App.Stop());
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
    await session.RunWithStreamAsync(cts.Token);
}
finally
{
    cts.Cancel();
    session.CompleteTracking();
    await session.App.DisposeAsync();
    BenchmarkResultWriter.Save("V2.XenoAtom", XenoAtomTradingSession.PackageVersion, opts, tracker);
}
