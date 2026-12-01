using System.Collections.ObjectModel;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
var tick = 0;

using var app = Application.Create();
app.Init();

using var cts = new CancellationTokenSource();
var statusLabel = new Label
{
    X = 0,
    Y = 0,
    Width = Dim.Fill(),
    Text = "Terminal.Gui v2.6.0 Probe | Tick: 0 | Press 'q' to quit"
};

var tableView = new TableView
{
    X = 0,
    Y = 2,
    Width = Dim.Fill(),
    Height = Dim.Fill() - 1,
    FullRowSelect = true
};

var tableSource = new EnumerableTableSource<InstrumentQuote>(
    quotes,
    new Dictionary<string, Func<InstrumentQuote, object>>
    {
        ["Symbol"] = q => q.Symbol,
        ["Name"] = q => q.Name,
        ["Last"] = q => q.LastPrice?.ToString("F2") ?? "N/A",
        ["Chg%"] = q => q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
        ["Volume"] = q => q.Volume.ToString("N0")
    });
tableView.Table = tableSource;

var win = new Window
{
    Title = "Phase A Probe — Terminal.Gui v2.6.0",
    Width = Dim.Fill(),
    Height = Dim.Fill()
};
win.Add(statusLabel, tableView);

app.Keyboard.KeyDown += (s, k) =>
{
    if (k == Key.Q || k == (Key)'q' || k == Key.Esc)
    {
        cts.Cancel();
        app.RequestStop();
    }
};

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
            app.Invoke(() =>
            {
                statusLabel.Text = $"Terminal.Gui v2.6.0 Probe | Tick: {tick} | AAPL: {quotes[0].LastPrice:F2} | Size: {win.Frame.Width}x{win.Frame.Height} | 'q' quit";
                tableView.Update();
            });
        }
    }
    catch (OperationCanceledException) { }
});

app.Run(win);
cts.Cancel();
