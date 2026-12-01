using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Hex1b;
using Hex1b.Widgets;
using TUIKit;
using TUIKit.Hosting;
using TUIKit.Input;
using TUIKit.Layout;
using TUIKit.Terminal;
using TUIKit.Widgets;
using V2.Hex1b;
using V2.TUIKit;
using V2.XenoAtom;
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

    [Fact]
    public async Task V2_XenoAtom_SingleQuoteUpdateRendersCellWithoutDocumentRebuild()
    {
        var opts = new BenchmarkRunOptions(BenchmarkScenarioKind.TypicalSwing, 50, 20, 120, 0, 5, null, false);
        var tracker = new BenchmarkSessionTracker();
        await using var service = new SimulatedTradingService(50, 20, 120);
        var backend = new InMemoryTerminalBackend(new TerminalSize(120, 36), new XenoAtom.Terminal.TerminalCapabilities
        {
            AnsiEnabled = true,
            IsOutputRedirected = false,
            IsInputRedirected = false,
            ColorLevel = TerminalColorLevel.TrueColor
        });
        using var terminal = new TerminalInstance(backend);
        using var session = new XenoAtomTradingSession(opts, service, tracker, new TerminalAppOptions(), terminal);
        using var driver = new TerminalAppDriver(session.App);

        driver.Start();
        driver.Tick();
        string screenBefore = driver.Screen.GetText();
        Assert.Contains("AAPL", screenBefore);
        int docVersionBefore = session.WatchlistDoc.Version;

        var origQuote = service.GetSnapshot().Watchlist.First(q => q.Symbol == "AAPL");
        var updatedQuote = origQuote with { LastPrice = 987.65m };
        session.App.Post(() => session.ApplyQuotesOnUiThread(new Dictionary<string, InstrumentQuote>(StringComparer.Ordinal)
        {
            ["AAPL"] = updatedQuote
        }));
        driver.Tick();

        string screenAfter = driver.Screen.GetText();
        Assert.Contains("987.65", screenAfter);
        Assert.Contains("NVDA", screenAfter);
        Assert.Equal(docVersionBefore, session.WatchlistDoc.Version);

        // TUI-10: Tiny terminal resize must not throw or corrupt
        driver.Resize(12, 6);
        driver.Tick();
        driver.Resize(120, 36);
        driver.Tick();
        Assert.Contains("987.65", driver.Screen.GetText());

        driver.Stop();
    }

    [Fact]
    public async Task V2_AllThreeFinalists_ComputeIdenticalCandlesSmaAndRsiOnUpdatesAndNewBar()
    {
        var opts = new BenchmarkRunOptions(BenchmarkScenarioKind.TypicalSwing, 50, 20, 100, 0, 5, null, false);
        await using var sXa = new SimulatedTradingService(50, 20, 100);
        await using var sHx = new SimulatedTradingService(50, 20, 100);
        await using var sTk = new SimulatedTradingService(50, 20, 100);

        var xaBackend = new InMemoryTerminalBackend(new TerminalSize(100, 30), new XenoAtom.Terminal.TerminalCapabilities { AnsiEnabled = true, IsOutputRedirected = false, IsInputRedirected = false, ColorLevel = TerminalColorLevel.TrueColor });
        using var xaTerm = new TerminalInstance(xaBackend);
        using var xa = new XenoAtomTradingSession(opts, sXa, new BenchmarkSessionTracker(), new TerminalAppOptions(), xaTerm);
        using var hx = new Hex1bTradingSession(opts, sHx, new BenchmarkSessionTracker());
        using var tk = new TuiKitTradingSession(opts, sTk, new BenchmarkSessionTracker());

        var last = xa.ActiveCandles[^1];
        var updatedTick = new CandleTickEvent(DateTimeOffset.UtcNow, "AAPL", last with { Close = last.Close + 4.25m, High = Math.Max(last.High, last.Close + 4.25m) }, false);
        var newBarTick = new CandleTickEvent(DateTimeOffset.UtcNow.AddHours(1), "AAPL", new OhlcvCandle(last.TimestampUtc.AddHours(1), last.Close + 4.25m, last.Close + 7m, last.Close + 1m, last.Close + 6.10m, 2200m), true);

        bool dummy = false;
        xa.ApplyControlOnUiThread(updatedTick);
        hx.ApplyControlOnUiThread(updatedTick);
        tk.ApplyControlOnUiThread(updatedTick, ref dummy);

        xa.ApplyControlOnUiThread(newBarTick);
        hx.ApplyControlOnUiThread(newBarTick);
        tk.ApplyControlOnUiThread(newBarTick, ref dummy);

        Assert.Equal(101, xa.ActiveCandles.Count);
        Assert.Equal(xa.ActiveCandles.Count, hx.ActiveCandles.Count);
        Assert.Equal(xa.ActiveCandles.Count, tk.ActiveCandles.Count);
        Assert.Equal(xa.ActiveCandles[^1].Close, hx.ActiveCandles[^1].Close);
        Assert.Equal(xa.ActiveCandles[^1].Close, tk.ActiveCandles[^1].Close);

        Assert.Equal(TechnicalIndicators.CalculateSma(xa.ActiveCandles, 20)[^1], xa.ActiveSma20[^1]);
        Assert.Equal(xa.ActiveSma20[^1], hx.ActiveSma20[^1]);
        Assert.Equal(xa.ActiveSma20[^1], tk.ActiveSma20[^1]);

        Assert.Equal(TechnicalIndicators.CalculateRsi(xa.ActiveCandles, 14)[^1], xa.ActiveRsi14[^1]);
        Assert.Equal(xa.ActiveRsi14[^1], hx.ActiveRsi14[^1]);
        Assert.Equal(xa.ActiveRsi14[^1], tk.ActiveRsi14[^1]);
    }

    [Fact]
    public async Task V2_AllThreeFinalists_PreserveSelectionAcrossSortAndIsolateHotkeysInTextInputs()
    {
        var opts = new BenchmarkRunOptions(BenchmarkScenarioKind.TypicalSwing, 50, 20, 80, 0, 5, null, false);

        // 1) V2.XenoAtom
        {
            await using var svc = new SimulatedTradingService(50, 20, 80);
            var backend = new InMemoryTerminalBackend(new TerminalSize(120, 36), new XenoAtom.Terminal.TerminalCapabilities { AnsiEnabled = true, IsOutputRedirected = false, IsInputRedirected = false, ColorLevel = TerminalColorLevel.TrueColor });
            using var term = new TerminalInstance(backend);
            using var session = new XenoAtomTradingSession(opts, svc, new BenchmarkSessionTracker(), new TerminalAppOptions { ExitGesture = null }, term);
            bool stopped = false;
            session.RequestShutdown = () => { stopped = true; session.App.Stop(); };
            using var driver = new TerminalAppDriver(session.App);
            driver.Start();
            driver.Tick();

            session.App.Post(() =>
            {
                session.SelectSymbol("MSFT", persist: false);
                session.CycleSort();
            });
            driver.Tick();
            Assert.Equal("MSFT", session.SelectedSymbol);
            Assert.Equal("MSFT", session.VisibleQuotes[session.WatchlistGrid.SelectedRow].Symbol);

            // Focus filter via '/' and type 'o', 's', 'q' — must NOT open Order modal, sort, or quit
            driver.SendKey('/');
            driver.Tick();
            driver.SendText("osq");
            driver.Tick();
            Assert.False(stopped);
            Assert.False(session.IsOrderModalOpen);
            Assert.Equal("osq", session.FilterBox.Text);
            driver.Stop();
        }

        // 2) V2.Hex1b
        {
            await using var svc = new SimulatedTradingService(50, 20, 80);
            using var session = new Hex1bTradingSession(opts, svc, new BenchmarkSessionTracker());
            bool stopped = false;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var terminal = Hex1bTerminal.CreateBuilder()
                .WithHeadless()
                .WithHex1bApp(o => o.Metrics = session.Metrics, app =>
                {
                    session.App = app;
                    session.RequestShutdown = () => { stopped = true; app.RequestStop(); };
                    return session.BuildApp;
                })
                .Build();

            var runTask = terminal.RunAsync(cts.Token);
            await Task.Delay(250, cts.Token);

            session.SelectSymbol("MSFT", persist: false);
            session.CycleSort();
            await Task.Delay(120, cts.Token);
            Assert.Equal("MSFT", session.SelectedSymbol);

            // Press '/' to focus filter textbox and type "osq"
            var auto = new global::Hex1b.Automation.Hex1bTerminalAutomator(terminal, TimeSpan.FromSeconds(5));
            await auto.TypeAsync("/", cts.Token);
            await Task.Delay(120, cts.Token);
            await auto.TypeAsync("osq", cts.Token);
            await Task.Delay(150, cts.Token);

            Assert.False(stopped);
            Assert.False(session.IsOrderModalOpen);
            Assert.Equal("osq", session.FilterText);

            cts.Cancel();
            try { await runTask; } catch (OperationCanceledException) { }
        }

        // 3) V2.TUIKit
        {
            await using var svc = new SimulatedTradingService(50, 20, 80);
            using var backend = new HeadlessBackend(120, 36, TUIKit.Terminal.TerminalCapabilities.Full, interactive: true);
            using var app = new TuiApplication(backend);
            using var session = new TuiKitTradingSession(opts, svc, new BenchmarkSessionTracker());
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            session.ConfigureApplication(app);

            var runTask = app.RunAsync(cts.Token);
            await Task.Delay(150, cts.Token);

            app.Post(() =>
            {
                session.SelectSymbol("MSFT", persist: false);
                session.RebuildWatchlist(preserveSelection: true);
            });
            await Task.Delay(100, cts.Token);
            Assert.Equal("MSFT", session.SelectedSymbol);
            Assert.Equal("MSFT", session.VisibleQuotes[session.WatchlistTable.SelectedIndex].Symbol);

            // Focus filter via '/' and send 'o', 's', 'q'
            backend.FeedKey(new KeyEvent(KeyCode.Character, '/', KeyModifiers.None));
            await Task.Delay(80, cts.Token);
            backend.FeedKey(new KeyEvent(KeyCode.Character, 'o', KeyModifiers.None));
            backend.FeedKey(new KeyEvent(KeyCode.Character, 's', KeyModifiers.None));
            backend.FeedKey(new KeyEvent(KeyCode.Character, 'q', KeyModifiers.None));
            await Task.Delay(120, cts.Token);

            Assert.False(backend.IsStopped);
            Assert.False(app.Modals.IsActive);
            Assert.Equal("osq", session.FilterField.Value);

            cts.Cancel();
            try { await runTask; } catch (OperationCanceledException) { }
        }
    }
}
