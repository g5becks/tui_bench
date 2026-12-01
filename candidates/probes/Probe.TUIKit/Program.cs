using Benchmarks.Common.Simulation;
using TUIKit;
using TUIKit.Hosting;
using TUIKit.Input;
using TUIKit.Widgets;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;

var headerLabel = new Label(StyledText.From("TUIKit 1.13.1 Probe | Tick: 0 | Press 'q' to quit"));
var table = new Table(["Symbol", "Name", "Last", "Chg%", "Volume"]);
void RefreshTable()
{
    table.ClearRows();
    foreach (var q in quotes)
    {
        table.AddMarkupRow(
            q.Symbol,
            q.Name,
            q.LastPrice?.ToString("F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0"));
    }
}
RefreshTable();

using var cts = new CancellationTokenSource();

await TuiApp.RunAsync(app =>
{
    app.AddWidget("header", headerLabel, r => r.TopAnchored(0, 3).FillWidth(0, 0).WithBorder(BorderStyle.Line, "TUIKit 1.13.1 Probe"));
    app.AddWidget("table", table, r => r.TopAnchored(3, 12).FillWidth(0, 0).WithBorder(BorderStyle.Line, "Watchlist"));

    app.KeyReceived += e =>
    {
        if (e.Rune is 'q' or 'Q' || e.Code == KeyCode.Escape)
        {
            cts.Cancel();
            app.Quit();
        }
    };

    _ = Task.Run(async () =>
    {
        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                await Task.Delay(100, cts.Token);
                app.Post(() =>
                {
                    tick++;
                    decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
                    quotes[0] = quotes[0] with { LastPrice = p };
                    headerLabel.Content = StyledText.From($"TUIKit 1.13.1 Probe | Tick: {tick} | AAPL: {p:F2} | Press 'q' to quit");
                    RefreshTable();
                    app.RequestRender();
                });
            }
        }
        catch (OperationCanceledException) { }
    });
}, cts.Token);
