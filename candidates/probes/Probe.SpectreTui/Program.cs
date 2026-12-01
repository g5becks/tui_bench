using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Spectre.Console;
using Spectre.Tui;
using Spectre.Tui.App;
using STApp = Spectre.Tui.App.Application;

var app = STApp.Create(new ApplicationSettings());
await app.RunAsync(new ProbeScreen());

sealed record TickMessage(int Tick, decimal Price) : ApplicationMessage;

sealed class ProbeScreen : Spectre.Tui.App.Screen
{
    private readonly InstrumentQuote[] _quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
    private int _tick;
    private IJobHandle? _job;

    public override void OnEnter(ApplicationContext context)
    {
        _job = context.StartJob(async job =>
        {
            int t = 0;
            while (true)
            {
                await Task.Delay(100);
                t++;
                decimal p = (_quotes[0].LastPrice ?? 238.60m) + ((t % 2 == 0) ? 0.05m : -0.04m);
                job.Send(new TickMessage(t, p));
            }
        });
    }

    public override void OnMessage(ApplicationContext context, ApplicationMessage message)
    {
        if (message is KeyMessage key && (key.Character is 'q' or 'Q' || key.Key == Spectre.Tui.Key.Escape))
        {
            _job?.Cancel();
            context.Quit();
        }
        else if (message is TickMessage tm)
        {
            _tick = tm.Tick;
            _quotes[0] = _quotes[0] with { LastPrice = tm.Price };
        }
    }

    public override void Render(Spectre.Tui.RenderContext context)
    {
        context.SetString(0, 0, $"Spectre.Tui 0.14.0 Probe | Tick: {_tick} | AAPL: {_quotes[0].LastPrice:F2} | Press 'q' to quit");
        context.SetString(0, 2, "Symbol   Name                     Last      Chg%     Volume");
        for (int i = 0; i < _quotes.Length; i++)
        {
            var q = _quotes[i];
            context.SetString(0, 3 + i,
                $"{q.Symbol,-8} {q.Name,-24} {(q.LastPrice?.ToString("F2") ?? "N/A"),8}  {(q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"),7}  {q.Volume,10:N0}");
        }
    }
}
