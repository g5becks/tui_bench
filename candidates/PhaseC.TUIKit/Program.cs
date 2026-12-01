using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using TUIKit;
using TUIKit.Content;
using TUIKit.Hosting;
using TUIKit.Input;
using TUIKit.Layout;
using TUIKit.Modals;
using TUIKit.Theming;
using TUIKit.Widgets;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();
var wsConfig = PhaseCWorkspaceConfig.LoadOrDefault(opts.WorkspaceConfigPath);

await using var service = new SimulatedTradingService(opts.WatchlistCount, opts.HistoryCount, opts.CandleCount);

var initial = service.GetSnapshot();
var quotesBySymbol = initial.Watchlist.ToDictionary(q => q.Symbol);
var allQuotes = initial.Watchlist.ToList();
var visibleQuotes = allQuotes.ToList();
var positions = initial.Positions.ToList();
var orders = initial.Orders.ToList();
var history = initial.TradeHistory.ToList();
var activities = initial.Activities.ToList();
var accountSummary = initial.Account;
string selectedSymbol = quotesBySymbol.ContainsKey(wsConfig.SelectedSymbol) ? wsConfig.SelectedSymbol : (allQuotes.FirstOrDefault()?.Symbol ?? "AAPL");
string filterText = "";
WatchlistSortColumn sortColumn = WatchlistSortColumn.Symbol;
bool sortAsc = true;
string lastBannerNotice = "";

var candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
int visibleCandles = Math.Clamp(wsConfig.VisibleCandles, 16, Math.Max(16, candles.Count));
int viewEndOffset = 0;
int crosshairFromEnd = 0;
bool showBottom = wsConfig.ShowBottomPanel;
string presetName = wsConfig.Preset;

var headerLabel = new Label(StyledText.From(
    $"Trading Studio (PhaseC TUIKit 1.13.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}] | [{presetName}]"));

var filterField = new TextField { Placeholder = "Filter symbol/name (/)..." };

var watchlistTable = new DataTable<InstrumentQuote>
{
    KeySelector = q => q.Symbol,
    StretchLastColumn = true,
    SortLocally = false
}
    .Column("Sym", q => q.Symbol)
    .Column("Last", q => q.LastPrice?.ToString(q.AssetClass == AssetClass.Forex ? "F5" : "F2") ?? "N/A")
    .Column("Chg%", q => q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-")
    .Column("Vol", q => q.Volume.ToString("N0"))
    .Column("St", q => q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK"));
watchlistTable.Bind(visibleQuotes);

var leftPane = new FramedStack(SplitOrientation.Vertical);
leftPane.Add(filterField, StackSize.Fixed(1), "Filter");
leftPane.Add(watchlistTable, StackSize.Weighted(1), $"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})");

var chartWidget = new MultiPanelChartWidget(tracker, () =>
{
    var pos = positions.FirstOrDefault(p => p.Symbol == selectedSymbol);
    int vis = Math.Clamp(visibleCandles, 12, Math.Max(12, candles.Count));
    int start = Math.Clamp(candles.Count - vis - viewEndOffset, 0, Math.Max(0, candles.Count - vis));
    int crossOffset = Math.Clamp(vis - 1 - crosshairFromEnd, 0, Math.Max(0, vis - 1));
    return (selectedSymbol, candles, sma20, rsi14, pos, start, vis, crossOffset);
});

var topSplit = new FramedStack(SplitOrientation.Horizontal);
topSplit.Add(leftPane, StackSize.Weighted(38), $"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})");
topSplit.Add(chartWidget, StackSize.Weighted(62), $"Chart — {selectedSymbol} ({candles.Count:N0} bars | SMA20+Vol+RSI14)");

var positionsTable = new DataTable<Position> { KeySelector = p => p.PositionId, StretchLastColumn = true }
    .Column("Symbol", p => p.Symbol)
    .Column("Side", p => p.Side.ToString())
    .Column("Qty", p => p.Quantity.ToString("G"))
    .Column("Entry", p => p.EntryPrice.ToString("F2"))
    .Column("Last", p => p.CurrentPrice.ToString("F2"))
    .Column("Unrl P&L", p => p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"));
positionsTable.Bind(positions);

var ordersTable = new DataTable<OrderRecord> { KeySelector = o => o.OrderId, StretchLastColumn = true }
    .Column("OrderId", o => o.OrderId)
    .Column("Sym", o => o.Symbol)
    .Column("Side", o => o.Side.ToString())
    .Column("Type", o => o.Type.ToString())
    .Column("Qty", o => o.Quantity.ToString("G"))
    .Column("Status", o => o.Status.ToString())
    .Column("Strategy", o => o.StrategyName);
ordersTable.Bind(orders);

var historyTable = new DataTable<TradeFill> { KeySelector = h => h.FillId, StretchLastColumn = true }
    .Column("FillId", h => h.FillId)
    .Column("Sym", h => h.Symbol)
    .Column("Side", h => h.Side.ToString())
    .Column("Qty", h => h.Quantity.ToString("G"))
    .Column("Price", h => h.FillPrice.ToString("F2"))
    .Column("Realized", h => h.RealizedPnL.ToString("+0.00;-0.00;0.00"));
historyTable.Bind(history);

var activityPane = new Pane("activity");
void RefreshActivityPane()
{
    activityPane.Clear();
    foreach (var a in activities.Take(20))
        activityPane.WriteLine($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}");
}
RefreshActivityPane();

var scriptEditor = new TextEditor
{
    Text = FSharpIndicatorGenerator.GenerateScript(opts.EditorLines)
};

var bottomTabs = new TabView()
    .Add("Positions", positionsTable)
    .Add("Orders", ordersTable)
    .Add($"History ({history.Count})", historyTable)
    .Add("Activity", activityPane)
    .Add($"F# Script ({opts.EditorLines}L)", scriptEditor);

if (string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
    bottomTabs.Activate(4);

var workspaceStack = new FramedStack(SplitOrientation.Vertical);
void RebuildWorkspaceStack()
{
    workspaceStack.Remove(topSplit);
    workspaceStack.Remove(bottomTabs);
    if (!showBottom)
    {
        workspaceStack.Add(topSplit, StackSize.Weighted(100));
    }
    else if (presetName == "ChartFocus")
    {
        workspaceStack.Add(topSplit, StackSize.Weighted(75));
        workspaceStack.Add(bottomTabs, StackSize.Weighted(25), "Portfolio & F# Script");
    }
    else if (presetName == "ScriptFocus")
    {
        workspaceStack.Add(topSplit, StackSize.Weighted(40));
        workspaceStack.Add(bottomTabs, StackSize.Weighted(60), "Portfolio & F# Script");
    }
    else
    {
        workspaceStack.Add(topSplit, StackSize.Weighted(65));
        workspaceStack.Add(bottomTabs, StackSize.Weighted(35), "Portfolio & F# Script");
    }
}
RebuildWorkspaceStack();

var statusBar = new StatusBar()
    .Add("o", "Order")
    .Add("Ctrl+P", "Commands")
    .Add("+/-", "Zoom")
    .Add(",/.", "Pan")
    .Add("b", "Panel")
    .Add("w", "Preset")
    .Add("q", "Quit");
statusBar.RightText = $"Sort:{sortColumn} | {presetName}";

using var cts = new CancellationTokenSource();

await TuiApp.RunAsync(app =>
{
    if (opts.IdleFps is int fps)
        app.IdleFps = fps;

    void PersistWorkspace() =>
        new PhaseCWorkspaceConfig(presetName, showBottom, 0.65, visibleCandles, selectedSymbol)
            .Save(opts.WorkspaceConfigPath);

    void UpdateHeader()
    {
        string notice = string.IsNullOrEmpty(lastBannerNotice) ? "" : $" | ! {lastBannerNotice}";
        headerLabel.Content = StyledText.From(
            $"Trading Studio (PhaseC TUIKit 1.13.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}] | [{presetName}]{notice}");
    }

    void SelectSymbol(string sym)
    {
        if (sym == selectedSymbol) return;
        selectedSymbol = sym;
        candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
        sma20 = TechnicalIndicators.CalculateSma(candles, 20);
        rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
        viewEndOffset = 0;
        crosshairFromEnd = 0;
        PersistWorkspace();
        app.RequestRender();
    }

    void RebuildWatchlist(bool preserveSelection = true)
    {
        string? prev = preserveSelection ? selectedSymbol : null;
        lock (quotesBySymbol)
        {
            visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotes, filterText, sortColumn, sortAsc);
        }
        watchlistTable.Bind(visibleQuotes);
        if (visibleQuotes.Count > 0)
        {
            int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
            if (idx >= 0)
            {
                watchlistTable.Select(idx);
                selectedSymbol = visibleQuotes[idx].Symbol;
            }
        }
        app.RequestRender();
    }

    async void OpenOrderTicketModal()
    {
        string frozenSymbol = selectedSymbol;
        var quote = quotesBySymbol.GetValueOrDefault(frozenSymbol);
        var modal = new OrderTicketModal(
            frozenSymbol,
            quote?.LastPrice?.ToString("F2") ?? "100.00",
            req => service.SubmitOrderAsync(req, CancellationToken.None),
            () => app.Post(() => app.RequestRender()));
        await app.ShowAsync(modal);
        app.RequestRender();
    }

    var commandRegistry = new CommandRegistry()
        .Add(new Command("order.new", "New Order Ticket", OpenOrderTicketModal, "Trading"))
        .Add(new Command("chart.zoomin", "Chart Zoom In", () => { visibleCandles = Math.Max(16, visibleCandles - 8); app.RequestRender(); }, "Chart"))
        .Add(new Command("chart.zoomout", "Chart Zoom Out", () => { visibleCandles = Math.Min(Math.Max(16, candles.Count), visibleCandles + 12); app.RequestRender(); }, "Chart"))
        .Add(new Command("tab.script", "Focus F# Script Editor", () => { bottomTabs.Activate(4); workspaceStack.Focus(bottomTabs); app.RequestRender(); }, "Workspace"))
        .Add(new Command("conn.toggle", "Toggle Connection Status", () =>
        {
            service.SetConnectionStatus(
                accountSummary.Connection == ConnectionStatus.Connected
                    ? ConnectionStatus.Reconnecting : ConnectionStatus.Connected,
                "Operator toggle");
            UpdateHeader();
            app.RequestRender();
        }, "System"))
        .Add(new Command("app.quit", "Quit Application", () => app.Quit(), "System"));

    async void OpenCommandPaletteModal()
    {
        await app.ShowCommandPaletteAsync(commandRegistry);
        app.RequestRender();
    }

    watchlistTable.SelectionChanged += (_, ev) =>
    {
        int idx = ev.NewValue;
        if (idx >= 0 && idx < visibleQuotes.Count)
            SelectSymbol(visibleQuotes[idx].Symbol);
    };

    filterField.ValueChanged += (_, ev) =>
    {
        filterText = ev.NewValue ?? "";
        RebuildWatchlist(preserveSelection: true);
    };

    app.AddWidget("header", headerLabel, r => r.TopAnchored(0, 1).FillWidth(0, 0).WithPadding(0).NoBorder());
    app.AddWidget("workspace", workspaceStack, r => r.FillWidth(0, 0).FillHeight(1, 1).WithPadding(0).NoBorder());
    app.AddWidget("status", statusBar, r => r.BottomAnchored(0, 1).FillWidth(0, 0).WithPadding(0).NoBorder());
    app.Focus("workspace");
    if (string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
    {
        workspaceStack.Focus(bottomTabs);
    }
    else
    {
        workspaceStack.Focus(topSplit);
        topSplit.Focus(leftPane);
        leftPane.Focus(watchlistTable);
    }

    app.KeyReceived += e =>
    {
        if (app.Modals.IsActive) return;
        if (e.Code == KeyCode.Escape && (filterField.IsFocused || scriptEditor.IsFocused))
        {
            workspaceStack.Focus(topSplit);
            topSplit.Focus(leftPane);
            leftPane.Focus(watchlistTable);
            app.RequestRender();
            return;
        }
        if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.None)
        {
            if (filterField.IsFocused || scriptEditor.IsFocused) return;
            if (e.Rune == '/') { workspaceStack.Focus(topSplit); topSplit.Focus(leftPane); leftPane.Focus(filterField); app.RequestRender(); }
            else if (e.Rune == 'q') { app.Quit(); }
            else if (e.Rune == 'o') { OpenOrderTicketModal(); }
            else if (e.Rune == 's')
            {
                sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
                statusBar.RightText = $"Sort:{sortColumn} | {presetName}";
                RebuildWatchlist(preserveSelection: true);
            }
            else if (e.Rune == 'c')
            {
                service.SetConnectionStatus(
                    accountSummary.Connection == ConnectionStatus.Connected
                        ? ConnectionStatus.Reconnecting : ConnectionStatus.Connected,
                    "Operator toggle");
                UpdateHeader();
                app.RequestRender();
            }
            else if (e.Rune is '+' or '=') { visibleCandles = Math.Max(16, visibleCandles - 8); PersistWorkspace(); app.RequestRender(); }
            else if (e.Rune == '-') { visibleCandles = Math.Min(Math.Max(16, candles.Count), visibleCandles + 12); PersistWorkspace(); app.RequestRender(); }
            else if (e.Rune == ',') { viewEndOffset = Math.Min(Math.Max(0, candles.Count - visibleCandles), viewEndOffset + 10); app.RequestRender(); }
            else if (e.Rune == '.') { viewEndOffset = Math.Max(0, viewEndOffset - 10); app.RequestRender(); }
            else if (e.Rune == '[') { crosshairFromEnd = Math.Min(visibleCandles - 1, crosshairFromEnd + 2); app.RequestRender(); }
            else if (e.Rune == ']') { crosshairFromEnd = Math.Max(0, crosshairFromEnd - 2); app.RequestRender(); }
            else if (e.Rune == 'b') { showBottom = !showBottom; RebuildWorkspaceStack(); PersistWorkspace(); app.RequestRender(); }
            else if (e.Rune == 'w')
            {
                presetName = presetName switch { "Default" => "ChartFocus", "ChartFocus" => "ScriptFocus", _ => "Default" };
                if (presetName == "ScriptFocus") bottomTabs.Activate(4);
                RebuildWorkspaceStack();
                UpdateHeader();
                statusBar.RightText = $"Sort:{sortColumn} | {presetName}";
                PersistWorkspace();
                app.RequestRender();
            }
        }
        else if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.Ctrl && e.Rune is 'p' or 'P')
        {
            OpenCommandPaletteModal();
        }
    };

    var reader = service.Subscribe();
    service.StartStreaming(opts.UpdatesPerSecond);

    _ = Task.Run(async () =>
    {
        try
        {
            while (await reader.WaitToReadAsync(cts.Token))
            {
                int batch = 0;
                bool needWatchlist = false, needPositions = false, needOrders = false, needActivity = false, needHeader = false;
                while (reader.TryRead(out var ev))
                {
                    batch++;
                    switch (ev)
                    {
                        case MarketTicksBatchEvent m:
                            lock (quotesBySymbol)
                            {
                                foreach (var q in m.UpdatedQuotes)
                                {
                                    quotesBySymbol[q.Symbol] = q;
                                    int idx = allQuotes.FindIndex(x => x.Symbol == q.Symbol);
                                    if (idx >= 0) allQuotes[idx] = q;
                                }
                            }
                            needWatchlist = true;
                            break;
                        case PositionsUpdatedEvent p:
                            positions = p.Positions.ToList();
                            needPositions = true;
                            break;
                        case OrdersUpdatedEvent o:
                            orders = o.Orders.ToList();
                            needOrders = true;
                            break;
                        case ActivityLoggedEvent a:
                            activities.Insert(0, a.Entry);
                            if (activities.Count > 50) activities.RemoveAt(activities.Count - 1);
                            needActivity = true;
                            break;
                        case AccountUpdatedEvent accEv:
                            accountSummary = accEv.Account;
                            needHeader = true;
                            break;
                        case ConnectionChangedEvent connEv:
                            accountSummary = accountSummary with { Connection = connEv.Status };
                            lastBannerNotice = $"{connEv.Status}: {connEv.Reason}";
                            needHeader = true;
                            break;
                        case CandleTickEvent cEv when cEv.Symbol == selectedSymbol:
                            if (cEv.IsNewCandle) candles.Add(cEv.Candle);
                            else if (candles.Count > 0) candles[^1] = cEv.Candle;
                            sma20 = TechnicalIndicators.CalculateSma(candles, 20);
                            rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
                            break;
                    }
                }
                tracker.RecordEvents(batch);
                app.Post(() =>
                {
                    if (needWatchlist) RebuildWatchlist(preserveSelection: true);
                    if (needPositions) positionsTable.Bind(positions);
                    if (needOrders) ordersTable.Bind(orders);
                    if (needActivity) RefreshActivityPane();
                    if (needHeader || needWatchlist) UpdateHeader();
                    app.RequestRender();
                });
            }
        }
        catch (OperationCanceledException) { }
        finally { service.Unsubscribe(reader); }
    });

    if (opts.AutoExitAfterDuration && opts.DurationSeconds > 0)
    {
        _ = Task.Delay(TimeSpan.FromSeconds(opts.DurationSeconds), cts.Token)
            .ContinueWith(_ => app.Post(() => app.Quit()), TaskScheduler.Default);
    }
});

cts.Cancel();
new PhaseCWorkspaceConfig(presetName, showBottom, 0.65, visibleCandles, selectedSymbol).Save(opts.WorkspaceConfigPath);
BenchmarkResultWriter.Save("PhaseC.TUIKit", "1.13.1", opts, tracker);

sealed class MultiPanelChartWidget(
    BenchmarkSessionTracker tracker,
    Func<(string Symbol, List<OhlcvCandle> Candles, decimal?[] Sma20, decimal?[] Rsi14, Position? Pos, int Start, int Vis, int Cross)> stateProvider) : IWidget
{
    public Size Measure(Size available) => available;

    public void Render(ISurface surface)
    {
        var sw = tracker.BeginFrame();
        try
        {
            int w = Math.Max(16, surface.Size.Width);
            int h = Math.Max(10, surface.Size.Height);
            var (sym, candles, sma20, rsi14, pos, start, vis, cross) = stateProvider();
            var snap = ChartViewportEngine.ComputeViewport(
                sym, candles, sma20, rsi14, start, vis,
                crosshairOffset: cross,
                entryPrice: pos?.EntryPrice,
                stopLossPrice: pos?.StopLossPrice,
                takeProfitPrice: pos?.TakeProfitPrice);
            var grid = ChartViewportEngine.RenderColorMultiPanelChart(snap, w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var cell = grid[y, x];
                    if (cell.Glyph != ' ')
                        surface.Set(x, y, Cell.Glyph(cell.Glyph.ToString(), new CellStyle(Color.FromRgb(cell.R, cell.G, cell.B), Color.Default), 1));
                }
        }
        finally { tracker.EndFrame(sw); }
    }
}

sealed class OrderTicketModal : DialogModal
{
    private readonly string _symbol;
    private readonly Func<OrderRequest, Task<OrderSubmissionResult>> _submit;
    private readonly Action _invalidate;
    private readonly Form _form;
    private readonly ComboBox _sideCombo;
    private readonly ComboBox _typeCombo;
    private readonly TextField _qtyField;
    private readonly TextField _priceField;
    private readonly TextField _slField;
    private readonly TextField _tpField;
    private readonly TextField _stratField;
    private readonly string _clientOrderId = Guid.NewGuid().ToString("N")[..12];
    private string _statusMessage = "Enter decimals; Ctrl+S Submit, Esc Cancel";
    private bool _submitting;

    public OrderTicketModal(string symbol, string defaultPrice, Func<OrderRequest, Task<OrderSubmissionResult>> submit, Action invalidate)
    {
        _symbol = symbol;
        _submit = submit;
        _invalidate = invalidate;
        Title = $"Order Ticket — {symbol}";
        FooterHint = "Tab Next | Ctrl+S Submit | Esc Cancel";
        MinContentWidth = 48;
        MaxContentWidth = 60;

        _sideCombo = new ComboBox(["Buy", "Sell"]) { Value = "Buy" };
        _typeCombo = new ComboBox(["Market", "Limit", "Stop"]) { Value = "Market" };
        _qtyField = new TextField { Value = "10" };
        _priceField = new TextField { Value = defaultPrice };
        _slField = new TextField { Value = "" };
        _tpField = new TextField { Value = "" };
        _stratField = new TextField { Value = "SwingPullback" };

        _form = new Form
        {
            SubmitKey = new KeyChord(KeyCode.Character, 's', KeyModifiers.Ctrl),
            CancelKey = new KeyChord(KeyCode.Escape, '\0', KeyModifiers.None)
        };
        _form.Add("Side", _sideCombo, () => _sideCombo.Value);
        _form.Add("Type", _typeCombo, () => _typeCombo.Value);
        _form.Add("Quantity", _qtyField, () => _qtyField.Value);
        _form.Add("Price", _priceField, () => _priceField.Value);
        _form.Add("StopLoss", _slField, () => _slField.Value);
        _form.Add("TakeProfit", _tpField, () => _tpField.Value);
        _form.Add("Strategy", _stratField, () => _stratField.Value);

        _form.CancelRequested += (_, _) => Close(false);
        _form.SubmitRequested += (_, _) => TrySubmit();
    }

    private void TrySubmit()
    {
        if (_submitting) return;
        var side = _sideCombo.Value == "Sell" ? OrderSide.Sell : OrderSide.Buy;
        var oType = _typeCombo.Value switch { "Limit" => OrderType.Limit, "Stop" => OrderType.Stop, _ => OrderType.Market };
        var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
            _clientOrderId, _symbol, side, oType,
            _qtyField.Value, _priceField.Value, _slField.Value, _tpField.Value, _stratField.Value);
        if (!ok || req is null) { _statusMessage = $"INVALID: {err}"; _invalidate(); return; }
        _submitting = true;
        _statusMessage = "Submitting order...";
        _invalidate();
        _ = Task.Run(async () =>
        {
            try
            {
                var res = await _submit(req);
                if (res.Accepted) { Close(true); _invalidate(); }
                else { _statusMessage = $"REJECTED: {res.Message}"; _submitting = false; _invalidate(); }
            }
            catch (Exception ex) { _statusMessage = $"ERROR: {ex.Message}"; _submitting = false; _invalidate(); }
        });
    }

    protected override int MeasureContentWidth(int availableWidth) => Math.Min(56, availableWidth);
    protected override int MeasureContentHeight(int contentWidth) => 13;

    protected override void RenderContent(ISurface content)
    {
        var formBounds = new Rect(0, 0, content.Size.Width, Math.Max(1, content.Size.Height - 2));
        _form.Render(new SurfaceView(content, formBounds));
        content.DrawText(0, Math.Max(0, content.Size.Height - 1), _statusMessage, new CellStyle(Color.FromRgb(255, 220, 80), Color.Default));
    }

    public override bool HandleKey(KeyEvent key)
    {
        if (HandleDismiss(key, false)) return true;
        return _form.HandleKey(key);
    }
}
