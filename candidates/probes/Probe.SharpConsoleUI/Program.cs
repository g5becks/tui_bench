using Benchmarks.Common.Simulation;
using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Controls;
using SharpConsoleUI.Drivers;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
var system = new ConsoleWindowSystem(RenderMode.Buffer);
using var cts = new CancellationTokenSource();
var tick = 0;

var headerLabel = Controls.Markup("[bold cyan]SharpConsoleUI 2.11.0 Probe[/] | Tick: 0 | Press 'q' to quit").Build();
var table = Controls.Table()
    .AddColumn("Symbol")
    .AddColumn("Name")
    .AddColumn("Last")
    .AddColumn("Chg%")
    .AddColumn("Volume")
    .Build();

foreach (var q in quotes)
{
    table.AddRow(
        q.Symbol,
        q.Name,
        q.LastPrice?.ToString("F2") ?? "N/A",
        q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
        q.Volume.ToString("N0"));
}

var win = new WindowBuilder(system)
    .WithTitle("Phase A Probe — SharpConsoleUI 2.11.0")
    .Maximized()
    .AddControl(headerLabel)
    .AddControl(table)
    .WithAsyncWindowThread(async (window, ct) =>
    {
        while (!ct.IsCancellationRequested && !cts.IsCancellationRequested)
        {
            await Task.Delay(100, ct);
            tick++;
            decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
            quotes[0] = quotes[0] with { LastPrice = p };
            headerLabel.SetContent([$"SharpConsoleUI 2.11.0 Probe | Tick: {tick} | AAPL: {p:F2} | Press 'q' to quit"]);
            table.UpdateCell(0, 2, $"{p:F2}");
        }
    })
    .OnKeyPressed((s, e) =>
    {
        if (e.KeyInfo.KeyChar == 'q' || e.KeyInfo.KeyChar == 'Q' || e.KeyInfo.Key == ConsoleKey.Escape)
        {
            e.Handled = true;
            cts.Cancel();
            system.Shutdown(0);
        }
    })
    .BuildAndShow();

system.Run();
cts.Cancel();
