using Benchmarks.Common.Simulation;
using Ratatui;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;

using var term = new AutoDisposingTerminal();
term.Clear();

using var cts = new CancellationTokenSource();

void RenderFrame()
{
    var (w, h) = term.Size();
    if (w < 10 || h < 6) return;

    using var header = new Paragraph($"Ratatui.cs 0.3.3 Probe | Tick: {tick} | AAPL: {quotes[0].LastPrice:F2} | 'q' quit")
        .Title("Ratatui.cs", true);

    using var table = new Table()
        .Title("Watchlist", true)
        .Headers(["Symbol", "Name", "Last", "Chg%", "Volume"])
        .ColumnPercents([12, 34, 16, 14, 24]);

    foreach (var q in quotes)
    {
        table.AppendRow([
            q.Symbol,
            q.Name,
            q.LastPrice?.ToString("F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0")
        ]);
    }

    term.DrawFrame([
        DrawCommand.Paragraph(header, new Rect(0, 0, (ushort)w, 3)),
        DrawCommand.Table(table, new Rect(0, 3, (ushort)w, (ushort)Math.Max(3, h - 3)))
    ]);
}

RenderFrame();

await App.RunAsync(ev =>
{
    if (ev.Kind == EventKind.Key && (ev.Key.Char == 'q' || ev.Key.Char == 'Q' || ev.Key.Code == 27))
    {
        return Task.FromResult(false);
    }

    tick++;
    quotes[0] = quotes[0] with
    {
        LastPrice = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m)
    };
    RenderFrame();
    return Task.FromResult(true);
}, TimeSpan.FromMilliseconds(100), cts.Token);
