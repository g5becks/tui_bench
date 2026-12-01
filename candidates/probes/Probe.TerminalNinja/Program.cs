using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using TerminalNinja.App;
using TerminalNinja.Controls;
using TerminalNinja.Input;

var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
int tick = 0;

var app = new Application();
var header = new TextBlock
{
    Text = "TerminalNinja 1.5.0 Probe | Tick: 0 | Press 'q' to quit"
};

var grid = new DataGrid
{
    ItemsSource = quotes
};
grid.Columns.Add(new DataGridTextColumn { Header = "Symbol", Binding = "Symbol", Width = 10 });
grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = "Name", Width = 24 });
grid.Columns.Add(new DataGridTextColumn { Header = "Last", Binding = "LastPrice", Width = 10 });
grid.Columns.Add(new DataGridTextColumn { Header = "Chg%", Binding = "ChangePercent", Width = 10 });
grid.Columns.Add(new DataGridTextColumn { Header = "Volume", Binding = "Volume", Width = 12 });

var panel = new StackPanel();
panel.Children.Add(header);
panel.Children.Add(grid);

var win = new Window
{
    Title = "Phase A Probe — TerminalNinja 1.5.0",
    Content = panel
};

app.KeyDown += (k, e) =>
{
    if (k.KeyChar is 'q' or 'Q' || k.Key == ConsoleKey.Escape)
    {
        e.Handled = true;
        app.Exit();
    }
};

using var cts = new CancellationTokenSource();
_ = Task.Run(async () =>
{
    try
    {
        while (!cts.Token.IsCancellationRequested)
        {
            await Task.Delay(100, cts.Token);
            app.Dispatcher.Post(() =>
            {
                tick++;
                decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
                quotes[0] = quotes[0] with { LastPrice = p };
                header.Text = $"TerminalNinja 1.5.0 Probe | Tick: {tick} | AAPL: {p:F2} | Press 'q' to quit";
                app.Invalidate();
            });
        }
    }
    catch (OperationCanceledException) { }
});

app.RootControl = win;
app.Run();
cts.Cancel();
