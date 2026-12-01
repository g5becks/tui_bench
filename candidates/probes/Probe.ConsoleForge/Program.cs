using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using ConsoleForge.Core;
using ConsoleForge.Layout;
using ConsoleForge.Styling;
using ConsoleForge.Terminal;
using ConsoleForge.Widgets;
using CFApp = ConsoleForge.Core.App;
using CFTable = ConsoleForge.Widgets.Table;

var model = new ProbeModel(DeterministicMarketGenerator.GenerateWatchlist(5).ToArray(), 0);
using var terminal = new AnsiTerminal();
await CFApp.Run(model, terminal, new Theme { Name = "Default" }, targetFps: 30, enableMouse: false, TimeProvider.System);

sealed record TickMsg(int Tick) : IMsg;

sealed class ProbeModel : IModel
{
    private readonly InstrumentQuote[] _quotes;
    private readonly int _tick;

    public ProbeModel(InstrumentQuote[] quotes, int tick)
    {
        _quotes = quotes;
        _tick = tick;
    }

    public ICmd Init() => Cmd.Tick(TimeSpan.FromMilliseconds(100), _ => new TickMsg(_tick + 1), CancellationToken.None);

    public (IModel, ICmd) Update(IMsg msg)
    {
        switch (msg)
        {
            case KeyMsg key when key.Character is 'q' or 'Q' || key.Key == ConsoleKey.Escape:
                return (this, Cmd.Quit());
            case TickMsg tm:
                int nextTick = _tick + 1;
                var nextQuotes = (InstrumentQuote[])_quotes.Clone();
                decimal p = (nextQuotes[0].LastPrice ?? 238.60m) + ((nextTick % 2 == 0) ? 0.05m : -0.04m);
                nextQuotes[0] = nextQuotes[0] with { LastPrice = p };
                return (new ProbeModel(nextQuotes, nextTick),
                    Cmd.Tick(TimeSpan.FromMilliseconds(100), _ => new TickMsg(nextTick + 1), CancellationToken.None));
            default:
                return (this, Cmd.None);
        }
    }

    public IWidget View()
    {
        var cols = new TableColumn[]
        {
            new("Symbol", 10),
            new("Name", 24),
            new("Last", 10),
            new("Chg%", 10),
            new("Volume", 14)
        };
        var rows = _quotes.Select(q => (IReadOnlyList<string>)new[]
        {
            q.Symbol,
            q.Name,
            q.LastPrice?.ToString("F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0")
        }).ToList();

        return new Container(
            Axis.Vertical,
            [
                new TextBlock($"ConsoleForge 0.4.0 Probe | Tick: {_tick} | AAPL: {_quotes[0].LastPrice:F2} | Press 'q' to quit"),
                new CFTable(cols, rows)
            ],
            SizeConstraint.Flex(1),
            SizeConstraint.Flex(1));
    }
}
