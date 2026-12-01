using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Hex1b;
using Hex1b.Widgets;
using TUIKit;
using TUIKit.Hosting;
using TUIKit.Input;
using TUIKit.Layout;
using TUIKit.Terminal;
using TUIKit.Widgets;
using XenoAtom.Terminal;
using XenoAtom.Terminal.Backends;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Testing;
using Xunit;

namespace CandidateTests;

public class HeadlessUiTests
{
    [Fact]
    public void XenoAtom_HeadlessDriver_RendersAndResizesAndUpdatesState()
    {
        var backend = new InMemoryTerminalBackend(new TerminalSize(100, 30), new XenoAtom.Terminal.TerminalCapabilities
        {
            AnsiEnabled = true,
            IsOutputRedirected = false,
            IsInputRedirected = false,
            ColorLevel = TerminalColorLevel.TrueColor
        });
        using var terminal = new TerminalInstance(backend);
        var equityState = new State<decimal>(130_935.36m);
        var root = new VStack(
            new TextBlock(() => $"Equity: {equityState.Value:F2}"),
            new TextBlock("Watchlist: AAPL NVDA MSFT"));

        var app = new TerminalApp(root, terminal);
        using var driver = new TerminalAppDriver(app);
        driver.Start();
        driver.Tick();

        string frame1 = driver.Screen.GetText();
        Assert.Contains("130935.36", frame1);
        Assert.Contains("AAPL", frame1);

        app.Post(() => equityState.Value = 131_250.00m);
        driver.Tick();
        Assert.Contains("131250.00", driver.Screen.GetText());

        driver.Resize(80, 24);
        driver.Tick();
        Assert.Contains("131250.00", driver.Screen.GetText());
        driver.Stop();
    }

    [Fact]
    public async Task Hex1b_HeadlessTerminal_RendersUpdatesAndResizesCleanly()
    {
        var quotes = DeterministicMarketGenerator.GenerateWatchlist(10);
        decimal price = 244.79m;
        Hex1bApp? appRef = null;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var terminal = Hex1bTerminal.CreateBuilder()
            .WithHeadless()
            .WithHex1bApp(_ => { }, app =>
            {
                appRef = app;
                return ctx => ctx.VStack(v =>
                [
                    v.Text($"AAPL Last: {price:F2}"),
                    v.Table((IReadOnlyList<InstrumentQuote>)quotes.Take(5).ToList())
                        .RowKey(q => q.Symbol)
                        .Header(h => [h.Cell("Sym"), h.Cell("Last")])
                        .Row((r, q, _) => [r.Cell(q.Symbol), r.Cell(q.LastPrice?.ToString("F2") ?? "N/A")])
                        .Compact()
                ]);
            })
            .Build();

        var runTask = terminal.RunAsync(cts.Token);
        await Task.Delay(250, cts.Token);

        using var snap1 = terminal.CreateSnapshot();
        string text1 = snap1.GetScreenText();
        Assert.Contains("AAPL Last: 244.79", text1);
        Assert.Contains("NVDA", text1);

        price = 249.10m;
        appRef?.Invalidate();
        await Task.Delay(200, cts.Token);

        using var snap2 = terminal.CreateSnapshot();
        Assert.Contains("AAPL Last: 249.10", snap2.GetScreenText());

        terminal.Resize(80, 24);
        await Task.Delay(150, cts.Token);
        using var snap3 = terminal.CreateSnapshot();
        Assert.Equal(80, snap3.Width);
        Assert.Equal(24, snap3.Height);

        cts.Cancel();
        try { await runTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public void TUIKit_HeadlessBackend_SelectionPreservedAcrossRebindAndResize()
    {
        var quotes = DeterministicMarketGenerator.GenerateWatchlist(20).ToList();
        using var backend = new HeadlessBackend(100, 30, TUIKit.Terminal.TerminalCapabilities.Full, interactive: true);
        using var app = new TuiApplication(backend);

        var table = new DataTable<InstrumentQuote> { KeySelector = q => q.Symbol }
            .Column("Sym", q => q.Symbol)
            .Column("Last", q => q.LastPrice?.ToString("F2") ?? "N/A");
        table.Bind(quotes);
        table.Select(2);

        app.AddWidget("watchlist", table, r => r.FillWidth(0, 0).FillHeight(0, 0).NoBorder());
        app.Start();
        app.RenderOnce();

        string selectedBefore = quotes[table.SelectedIndex].Symbol;
        Assert.Equal(quotes[2].Symbol, selectedBefore);

        var resorted = quotes.OrderByDescending(q => q.Symbol, StringComparer.Ordinal).ToList();
        table.Bind(resorted);
        app.RenderOnce();

        Assert.Equal(selectedBefore, resorted[table.SelectedIndex].Symbol);

        backend.Resize(80, 24);
        app.RenderOnce();
        string output = backend.TakeOutput();
        Assert.NotEmpty(output);
        app.Stop();
    }

    [Fact]
    public async Task TradingSafety_OrderValidationIdempotencyAndServiceIndependence()
    {
        await using var service = new SimulatedTradingService(watchlistSize: 50, historySize: 50, candleCount: 100);
        var (badOk, _, badErr) = TradingWorkspaceLogic.ValidateOrderForm(
            "cid-1", "AAPL", OrderSide.Buy, OrderType.Limit, "12.5abc", "240.00", "", "", "Swing");
        Assert.False(badOk);
        Assert.NotNull(badErr);

        var (goodOk, req, _) = TradingWorkspaceLogic.ValidateOrderForm(
            "cid-idem-1", "AAPL", OrderSide.Buy, OrderType.Limit, "5", "240.50", "235.00", "255.00", "Swing");
        Assert.True(goodOk);
        Assert.NotNull(req);

        var res1 = await service.SubmitOrderAsync(req!, CancellationToken.None);
        var res2 = await service.SubmitOrderAsync(req!, CancellationToken.None);
        Assert.Equal(res1.OrderId, res2.OrderId);

        var sub = service.Subscribe();
        service.StartStreaming(20);
        await Task.Delay(150);
        service.Unsubscribe(sub);

        // Background backend still operates cleanly without UI subscriber
        service.SetConnectionStatus(ConnectionStatus.Reconnecting, "Test blip");
        Assert.Equal(ConnectionStatus.Reconnecting, service.GetSnapshot().Account.Connection);
    }
}
