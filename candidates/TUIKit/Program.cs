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
string selectedSymbol = allQuotes.FirstOrDefault()?.Symbol ?? "AAPL";
string filterText = "";
WatchlistSortColumn sortColumn = WatchlistSortColumn.Symbol;
bool sortAsc = true;
string lastBannerNotice = "";

var candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);

var headerLabel = new Label(StyledText.From(
    $"Trading Studio (TUIKit 1.13.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | Open P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}]"));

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

var chartWidget = new CandleChartWidget(tracker, () =>
{
    var pos = positions.FirstOrDefault(p => p.Symbol == selectedSymbol);
    return (selectedSymbol, candles, sma20, rsi14, pos);
});

var topSplit = new FramedStack(SplitOrientation.Horizontal);
topSplit.Add(leftPane, StackSize.Weighted(42), $"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})");
topSplit.Add(chartWidget, StackSize.Weighted(58), $"Chart — {selectedSymbol} (SMA20 + Vol)");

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

var bottomTabs = new TabView()
    .Add("Positions", positionsTable)
    .Add("Orders", ordersTable)
    .Add($"History ({history.Count})", historyTable)
    .Add("Activity", activityPane);

var workspaceStack = new FramedStack(SplitOrientation.Vertical);
workspaceStack.Add(topSplit, StackSize.Weighted(65));
workspaceStack.Add(bottomTabs, StackSize.Weighted(35), "Portfolio & Activity");

var statusBar = new StatusBar()
    .Add("Tab", "Focus")
    .Add("o", "Order")
    .Add("Ctrl+P", "Commands")
    .Add("s", "Sort")
    .Add("c", "Conn")
    .Add("q", "Quit");
statusBar.RightText = "Sort:Symbol Asc";

using var cts = new CancellationTokenSource();

await TuiApp.RunAsync(app =>
{
    void UpdateHeader()
    {
        string notice = string.IsNullOrEmpty(lastBannerNotice) ? "" : $" | ! {lastBannerNotice}";
        headerLabel.Content = StyledText.From(
            $"Trading Studio (TUIKit 1.13.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | Open P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}]{notice}");
    }

    void SelectSymbol(string sym)
    {
        if (sym == selectedSymbol) return;
        selectedSymbol = sym;
        candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
        sma20 = TechnicalIndicators.CalculateSma(candles, 20);
        rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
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
        .Add(new Command("sort.symbol", "Sort Watchlist by Symbol", () => { sortColumn = WatchlistSortColumn.Symbol; RebuildWatchlist(); }, "View"))
        .Add(new Command("sort.change", "Sort Watchlist by Change %", () => { sortColumn = WatchlistSortColumn.ChangePercent; RebuildWatchlist(); }, "View"))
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
    workspaceStack.Focus(topSplit);
    topSplit.Focus(leftPane);
    leftPane.Focus(watchlistTable);

    app.KeyReceived += e =>
    {
        if (app.Modals.IsActive) return;
        if (e.Code == KeyCode.Escape && filterField.IsFocused)
        {
            leftPane.Focus(watchlistTable);
            app.RequestRender();
            return;
        }
        if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.None)
        {
            if (filterField.IsFocused) return;
            if (e.Rune == '/') { leftPane.Focus(filterField); app.RequestRender(); }
            else if (e.Rune == 'q') { app.Quit(); }
            else if (e.Rune == 'o') { OpenOrderTicketModal(); }
            else if (e.Rune == 's')
            {
                sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
                statusBar.RightText = $"Sort:{sortColumn} {(sortAsc ? "Asc" : "Desc")}";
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
                bool needWatchlist = false;
                bool needPositions = false;
                bool needOrders = false;
                bool needActivity = false;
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
                            break;
                        case ConnectionChangedEvent connEv:
                            accountSummary = accountSummary with { Connection = connEv.Status };
                            lastBannerNotice = $"{connEv.Status}: {connEv.Reason}";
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
                    UpdateHeader();
                    app.RequestRender();
                });
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            service.Unsubscribe(reader);
        }
    });

    if (opts.AutoExitAfterDuration && opts.DurationSeconds > 0)
    {
        _ = Task.Delay(TimeSpan.FromSeconds(opts.DurationSeconds), cts.Token)
            .ContinueWith(_ => app.Post(() => app.Quit()), TaskScheduler.Default);
    }
});

cts.Cancel();
BenchmarkResultWriter.Save("TUIKit", "1.13.1", opts, tracker);

sealed class CandleChartWidget(
    BenchmarkSessionTracker tracker,
    Func<(string Symbol, List<OhlcvCandle> Candles, decimal?[] Sma20, decimal?[] Rsi14, Position? Pos)> stateProvider) : IWidget
{
    public Size Measure(Size available) => available;

    public void Render(ISurface surface)
    {
        var sw = tracker.BeginFrame();
        try
        {
            int w = Math.Max(12, surface.Size.Width);
            int h = Math.Max(6, surface.Size.Height);
            var (sym, candles, sma20, rsi14, pos) = stateProvider();
            int vis = Math.Max(12, Math.Min(60, w - 12));
            int start = Math.Max(0, candles.Count - vis);
            var snap = ChartViewportEngine.ComputeViewport(
                sym, candles, sma20, rsi14, start, vis,
                crosshairOffset: vis - 1,
                entryPrice: pos?.EntryPrice,
                stopLossPrice: pos?.StopLossPrice,
                takeProfitPrice: pos?.TakeProfitPrice);
            var lines = ChartViewportEngine.RenderUnicodeCandlestickLines(snap, w, h);
            var baseStyle = new CellStyle(Color.FromRgb(220, 225, 230), Color.Default);
            for (int y = 0; y < lines.Length && y < h; y++)
            {
                surface.DrawText(0, y, lines[y], baseStyle);
            }
        }
        finally
        {
            tracker.EndFrame(sw);
        }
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
    private string _statusMessage = "Enter decimals; Ctrl+S/Enter Submit, Esc Cancel";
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
        var oType = _typeCombo.Value switch
        {
            "Limit" => OrderType.Limit,
            "Stop" => OrderType.Stop,
            _ => OrderType.Market
        };
        var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
            _clientOrderId, _symbol, side, oType,
            _qtyField.Value, _priceField.Value, _slField.Value, _tpField.Value, _stratField.Value);
        if (!ok || req is null)
        {
            _statusMessage = $"INVALID: {err}";
            _invalidate();
            return;
        }
        _submitting = true;
        _statusMessage = "Submitting order...";
        _invalidate();
        _ = Task.Run(async () =>
        {
            try
            {
                var res = await _submit(req);
                if (res.Accepted)
                {
                    Close(true);
                    _invalidate();
                }
                else
                {
                    _statusMessage = $"REJECTED: {res.Message}";
                    _submitting = false;
                    _invalidate();
                }
            }
            catch (Exception ex)
            {
                _statusMessage = $"ERROR: {ex.Message}";
                _submitting = false;
                _invalidate();
            }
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
