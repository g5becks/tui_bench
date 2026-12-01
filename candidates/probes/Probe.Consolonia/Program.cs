using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Benchmarks.Common.Simulation;
using Consolonia;

namespace Probe.Consolonia;

public partial class ProbeApp : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ConsoloniaLifetime lifetime)
        {
            var quotes = DeterministicMarketGenerator.GenerateWatchlist(5).ToArray();
            int tick = 0;

            var header = new TextBlock
            {
                Foreground = Avalonia.Media.Brushes.Cyan,
                Text = "Consolonia 12.1.4.18 Probe | Tick: 0 | Press 'q' to quit"
            };

            var rowsPanel = new StackPanel { Spacing = 0 };
            void RebuildRows()
            {
                rowsPanel.Children.Clear();
                rowsPanel.Children.Add(new TextBlock { Foreground = Avalonia.Media.Brushes.Yellow, Text = "Symbol   Name                     Last      Chg%     Volume" });
                foreach (var q in quotes)
                {
                    rowsPanel.Children.Add(new TextBlock
                    {
                        Foreground = Avalonia.Media.Brushes.White,
                        Text = $"{q.Symbol,-8} {q.Name,-24} {(q.LastPrice?.ToString("F2") ?? "N/A"),8}  {(q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"),7}  {q.Volume,10:N0}"
                    });
                }
            }
            RebuildRows();

            var root = new StackPanel { Spacing = 1 };
            root.Children.Add(header);
            root.Children.Add(rowsPanel);

            var win = new Window
            {
                Title = "Phase A Probe — Consolonia 12.1.4.18",
                Background = Avalonia.Media.Brushes.Black,
                Foreground = Avalonia.Media.Brushes.White,
                Content = root
            };

            var cts = new CancellationTokenSource();
            win.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Q || e.Key == Key.Escape)
                {
                    cts.Cancel();
                    lifetime.Shutdown(0);
                }
            };

            _ = Task.Run(async () =>
            {
                try
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        await Task.Delay(100, cts.Token);
                        Dispatcher.UIThread.Post(() =>
                        {
                            tick++;
                            decimal p = (quotes[0].LastPrice ?? 238.60m) + ((tick % 2 == 0) ? 0.05m : -0.04m);
                            quotes[0] = quotes[0] with { LastPrice = p };
                            header.Text = $"Consolonia 12.1.4.18 Probe | Tick: {tick} | AAPL: {p:F2} | Press 'q' to quit";
                            RebuildRows();
                        });
                    }
                }
                catch (OperationCanceledException) { }
            });

            lifetime.MainWindow = win;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        return AppBuilder.Configure<ProbeApp>()
            .UseConsolonia()
            .UseAutoDetectedConsole()
            .UseAutoDetectConsoleColorMode()
            .StartWithConsoleLifetime(args);
    }
}
