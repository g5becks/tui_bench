using Benchmarks.Common.Simulation;
using Spectre.Console;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;

Table BuildTable()
{
    var t = new Table().Title($"Spectre.Console 0.57.2 Probe | Tick: {tick} | 'q' quit");
    t.AddColumn("Symbol");
    t.AddColumn("Name");
    t.AddColumn("Last");
    t.AddColumn("Chg%");
    t.AddColumn("Volume");
    foreach (var q in quotes)
    {
        t.AddRow(
            q.Symbol,
            q.Name,
            q.LastPrice?.ToString("F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0"));
    }
    return t;
}

await AnsiConsole.Live(BuildTable()).StartAsync(async ctx =>
{
    while (true)
    {
        if (Console.KeyAvailable)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.KeyChar is 'q' or 'Q' || key.Key == ConsoleKey.Escape)
                break;
        }

        tick++;
        decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
        quotes[0] = quotes[0] with { LastPrice = p };
        ctx.UpdateTarget(BuildTable());
        ctx.Refresh();
        await Task.Delay(100);
    }
});
