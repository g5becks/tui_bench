using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Hex1b;
using Hex1b.Input;
using Hex1b.Widgets;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;
object? focusedKey = quotes[0].Symbol;
using var cts = new CancellationTokenSource();
Hex1bApp? appRef = null;

await using var terminal = Hex1bTerminal.CreateBuilder()
    .WithHex1bApp(_ => { }, app =>
    {
        appRef = app;
        return ctx =>
            ctx.VStack(v =>
            [
                v.Text($"Hex1b 0.176.0 Probe | Tick: {tick} | AAPL: {quotes[0].LastPrice:F2} | Press 'q' to quit"),
                v.Table((IReadOnlyList<InstrumentQuote>)quotes)
                    .RowKey(q => q.Symbol)
                    .Focus(focusedKey)
                    .OnFocusChanged(k => focusedKey = k)
                    .Header(h =>
                    [
                        h.Cell("Symbol"),
                        h.Cell("Name"),
                        h.Cell("Last"),
                        h.Cell("Chg%"),
                        h.Cell("Volume")
                    ])
                    .Row((r, q, state) =>
                    [
                        r.Cell(q.Symbol),
                        r.Cell(q.Name),
                        r.Cell(q.LastPrice?.ToString("F2") ?? "N/A"),
                        r.Cell(q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"),
                        r.Cell(q.Volume.ToString("N0"))
                    ])
            ]).InputBindings(b =>
            {
                b.Key(Hex1bKey.Q).Global().Action(e =>
                {
                    cts.Cancel();
                    e.RequestStop();
                }, "Quit");
                b.Key(Hex1bKey.Escape).Global().Action(e =>
                {
                    cts.Cancel();
                    e.RequestStop();
                }, "Quit");
            });
    })
    .Build();

_ = Task.Run(async () =>
{
    try
    {
        while (!cts.Token.IsCancellationRequested)
        {
            await Task.Delay(100, cts.Token);
            tick++;
            quotes[0] = quotes[0] with
            {
                LastPrice = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m)
            };
            appRef?.Invalidate();
        }
    }
    catch (OperationCanceledException) { }
});

await terminal.RunAsync(cts.Token);
cts.Cancel();
