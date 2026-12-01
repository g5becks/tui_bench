using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Commands;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
var tickState = new State<int>(0);
var priceState = new State<decimal>(quotes[0].LastPrice ?? 238.60m);

var headers = new Visual[]
{
    new TextBlock("Symbol"),
    new TextBlock("Name"),
    new TextBlock("Last"),
    new TextBlock("Chg%"),
    new TextBlock("Volume")
};

var rows = new List<IEnumerable<Visual>>();
for (int i = 0; i < quotes.Length; i++)
{
    int idx = i;
    rows.Add(new Visual[]
    {
        new TextBlock(quotes[idx].Symbol),
        new TextBlock(quotes[idx].Name),
        new TextBlock(() => idx == 0 ? $"{priceState.Value:F2}" : (quotes[idx].LastPrice?.ToString("F2") ?? "N/A")),
        new TextBlock(quotes[idx].ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"),
        new TextBlock(quotes[idx].Volume.ToString("N0"))
    });
}

var table = new Table(headers, rows);
var header = new TextBlock(() =>
    $"XenoAtom.Terminal.UI 3.12.0 Probe | Tick: {tickState.Value} | AAPL: {priceState.Value:F2} | Press 'q' to quit");

var root = new VStack(header, table).Spacing(1);

using var cts = new CancellationTokenSource();
await using var app = new TerminalApp(root, options: new TerminalAppOptions
{
    HostKind = TerminalHostKind.Fullscreen,
    ExitGesture = new KeyGesture('q')
});

app.AddGlobalCommand(new Command
{
    Id = "Quit",
    LabelMarkup = "Quit",
    Name = "Quit",
    Gesture = new KeyGesture(TerminalKey.Escape),
    Execute = _ => cts.Cancel()
});

_ = Task.Run(async () =>
{
    try
    {
        while (!cts.Token.IsCancellationRequested)
        {
            await Task.Delay(100, cts.Token);
            app.Post(() =>
            {
                int t = tickState.Value + 1;
                tickState.Value = t;
                priceState.Value = Math.Round(priceState.Value + ((t % 2 == 0) ? 0.05m : -0.04m), 2);
            });
        }
    }
    catch (OperationCanceledException) { }
});

await app.RunAsync(cts.Token);
cts.Cancel();
