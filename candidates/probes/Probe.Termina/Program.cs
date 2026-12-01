using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using R3;
using Termina;
using Termina.Extensions;
using Termina.Input;
using Termina.Layout;
using Termina.Pages;
using Termina.Reactive;
using Termina.Terminal;

using var terminal = new DiffingTerminal(new AnsiTerminal(useAlternateScreen: true));
var app = new TerminaApplication(terminal);
app.AddInputSource(new ConsoleInputSource());
app.RegisterRoute<ProbePage, ProbeViewModel>("/probe");
app.NavigateTo("/probe");
await app.RunAsync(CancellationToken.None);

public sealed class ProbeViewModel : ReactiveViewModel
{
    private readonly InstrumentQuote[] _quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
    private int _tick;
    private readonly ReactiveProperty<int> _tickProp = new(0);
    private readonly ReactiveProperty<decimal> _priceProp;
    private readonly CancellationTokenSource _cts = new();

    public ReadOnlyReactiveProperty<int> Tick => _tickProp;
    public ReadOnlyReactiveProperty<decimal> Price => _priceProp;
    public InstrumentQuote[] Quotes => _quotes;

    public ProbeViewModel()
    {
        _priceProp = new ReactiveProperty<decimal>(_quotes[0].LastPrice ?? 238.60m);
    }

    public override void OnActivated()
    {
        base.OnActivated();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(100, _cts.Token);
                    _tick++;
                    decimal p = (_quotes[0].LastPrice ?? 238.60m) + ((_tick % 2 == 0) ? 0.05m : -0.04m);
                    _quotes[0] = _quotes[0] with { LastPrice = p };
                    _tickProp.Value = _tick;
                    _priceProp.Value = p;
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    public void Quit()
    {
        _cts.Cancel();
        RequestShutdown();
    }
}

public sealed class ProbePage : ReactivePage<ProbeViewModel>
{
    public override ILayoutNode BuildLayout()
    {
        return ViewModel.Tick.CombineLatest(ViewModel.Price, (t, p) => (t, p))
            .AsLayout(tp => Layouts.Vertical(
                new TextNode($"Termina 0.17.1 Probe | Tick: {tp.t} | AAPL: {tp.p:F2} | Press 'q' to quit"),
                BuildGrid()
            ));
    }

    private ILayoutNode BuildGrid()
    {
        var grid = new GridNode(6, 5)
            .WithGridLines(Termina.Rendering.BorderStyle.Single);
        grid.SetCell(0, 0, new TextNode("Symbol").Bold());
        grid.SetCell(0, 1, new TextNode("Name").Bold());
        grid.SetCell(0, 2, new TextNode("Last").Bold());
        grid.SetCell(0, 3, new TextNode("Chg%").Bold());
        grid.SetCell(0, 4, new TextNode("Volume").Bold());

        for (int i = 0; i < ViewModel.Quotes.Length; i++)
        {
            var q = ViewModel.Quotes[i];
            grid.SetCell(i + 1, 0, new TextNode(q.Symbol));
            grid.SetCell(i + 1, 1, new TextNode(q.Name));
            grid.SetCell(i + 1, 2, new TextNode(q.LastPrice?.ToString("F2") ?? "N/A"));
            grid.SetCell(i + 1, 3, new TextNode(q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"));
            grid.SetCell(i + 1, 4, new TextNode(q.Volume.ToString("N0")));
        }
        return grid;
    }

    public override bool HandlePageInput(ConsoleKeyInfo keyInfo)
    {
        if (keyInfo.KeyChar is 'q' or 'Q' || keyInfo.Key == ConsoleKey.Escape)
        {
            ViewModel.Quit();
            return true;
        }
        return base.HandlePageInput(keyInfo);
    }
}
