using Benchmarks.Common.Simulation;
using Jumbee.Console;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;

var label = new TextLabel(TextLabelOrientation.Horizontal, "Jumbee.Console 0.2.1 Probe | Tick: 0 | Press 'q' to quit");
var table = new DataTable("Symbol", "Name", "Last", "Chg%", "Volume");
void Populate()
{
    table.Clear();
    foreach (var q in quotes)
    {
        table.AddRow(
            q.Symbol,
            q.Name,
            q.LastPrice?.ToString("F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0"));
    }
}
Populate();

var root = new VerticalStackPanel(label, table);

UI.RegisterHotKey(new ConsoleKeyInfo('q', ConsoleKey.Q, false, false, false), () => UI.Stop());
UI.RegisterHotKey(new ConsoleKeyInfo('\x1b', ConsoleKey.Escape, false, false, false), () => UI.Stop());

using var cts = new CancellationTokenSource();
_ = Task.Run(async () =>
{
    try
    {
        while (!cts.Token.IsCancellationRequested)
        {
            await Task.Delay(100, cts.Token);
            UI.Post(() =>
            {
                tick++;
                decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
                quotes[0] = quotes[0] with { LastPrice = p };
                label.Text = $"Jumbee.Console 0.2.1 Probe | Tick: {tick} | AAPL: {p:F2} | Press 'q' to quit";
                Populate();
                UI.MarkDirty();
            });
        }
    }
    catch (OperationCanceledException) { }
});

await UI.Start(root);
cts.Cancel();
