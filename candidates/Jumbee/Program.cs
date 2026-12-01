using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Jumbee.Console;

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

var headerLabel = new TextLabel(TextLabelOrientation.Horizontal,
    $"Trading Studio (Jumbee 0.2.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | Open P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}]");

var filterInput = new TextInput("", "Filter symbol/name...")
    .WithTitle("Filter (/)")
    .WithRoundedBorder();

var watchlistTable = new DataTable("Sym", "Last", "Chg%", "Vol", "St");
void PopulateWatchlistTable()
{
    watchlistTable.Clear();
    foreach (var q in visibleQuotes)
    {
        watchlistTable.AddRow(
            q.Symbol,
            q.LastPrice?.ToString(q.AssetClass == AssetClass.Forex ? "F5" : "F2") ?? "N/A",
            q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            q.Volume.ToString("N0"),
            q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK"));
    }
}
PopulateWatchlistTable();

var leftPane = new DockPanel(DockedControlPlacement.Top, filterInput, watchlistTable.WithTitle($"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})").WithRoundedBorder());

var chartPanel = new TextPanel("")
    .WithTitle($"Chart — {selectedSymbol} (SMA20 + Vol)")
    .WithRoundedBorder();

void RenderChartPanel()
{
    int cw = Math.Max(30, chartPanel.ActualWidth > 4 ? chartPanel.ActualWidth - 2 : 66);
    int ch = Math.Max(8, chartPanel.ActualHeight > 2 ? chartPanel.ActualHeight - 2 : 16);
    int vis = Math.Max(12, Math.Min(60, cw - 12));
    int start = Math.Max(0, candles.Count - vis);
    var pos = positions.FirstOrDefault(p => p.Symbol == selectedSymbol);
    var snap = ChartViewportEngine.ComputeViewport(
        selectedSymbol, candles, sma20, rsi14, start, vis,
        crosshairOffset: vis - 1,
        entryPrice: pos?.EntryPrice,
        stopLossPrice: pos?.StopLossPrice,
        takeProfitPrice: pos?.TakeProfitPrice);
    var lines = ChartViewportEngine.RenderUnicodeCandlestickLines(snap, cw, ch);
    chartPanel.Markup = string.Join("\n", lines.Select(TextPanel.Escape));
}
RenderChartPanel();

var topSplit = new SplitPanel(SplitOrientation.Horizontal, leftPane, chartPanel, 46);

var positionsTable = new DataTable("Symbol", "Side", "Qty", "Entry", "Last", "Unrl P&L");
var ordersTable = new DataTable("OrderId", "Sym", "Side", "Type", "Qty", "Status", "Strategy");
var historyTable = new DataTable("FillId", "Sym", "Side", "Qty", "Price", "Realized");
var activityPanel = new TextPanel("");

void PopulatePositionsAndOrders()
{
    positionsTable.Clear();
    foreach (var p in positions)
        positionsTable.AddRow(p.Symbol, p.Side.ToString(), p.Quantity.ToString("G"), p.EntryPrice.ToString("F2"), p.CurrentPrice.ToString("F2"), p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"));

    ordersTable.Clear();
    foreach (var o in orders.Take(50))
        ordersTable.AddRow(o.OrderId, o.Symbol, o.Side.ToString(), o.Type.ToString(), o.Quantity.ToString("G"), o.Status.ToString(), o.StrategyName);

    activityPanel.Markup = string.Join("\n", activities.Take(12).Select(a =>
        TextPanel.Escape($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}")));
}
PopulatePositionsAndOrders();

foreach (var h in history)
    historyTable.AddRow(h.FillId, h.Symbol, h.Side.ToString(), h.Quantity.ToString("G"), h.FillPrice.ToString("F2"), h.RealizedPnL.ToString("+0.00;-0.00;0.00"));

var bottomTabs = new TabPanel(TabBarDock.Top,
    ("Positions", positionsTable),
    ("Orders", ordersTable),
    ($"History ({history.Count})", historyTable),
    ("Activity", activityPanel));

var centerSplit = new SplitPanel(SplitOrientation.Vertical, topSplit, bottomTabs, 22);

var statusLabel = new TextLabel(TextLabelOrientation.Horizontal,
    "Keys: Tab Focus | o Order | Ctrl+P Commands | s Sort | c Conn | q Quit | Sort:Symbol Asc");

var withHeader = new DockPanel(DockedControlPlacement.Top, headerLabel, centerSplit);
var root = new DockPanel(DockedControlPlacement.Bottom, statusLabel, withHeader);

void UpdateHeader()
{
    string notice = string.IsNullOrEmpty(lastBannerNotice) ? "" : $" | ! {lastBannerNotice}";
    headerLabel.Text = $"Trading Studio (Jumbee 0.2.1) | Eq: {accountSummary.Equity:C2} | BP: {accountSummary.BuyingPower:C2} | Open P&L: {accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{accountSummary.Mode}] [{accountSummary.Connection}]{notice}";
}

void SelectSymbol(string sym)
{
    if (sym == selectedSymbol) return;
    selectedSymbol = sym;
    candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
    sma20 = TechnicalIndicators.CalculateSma(candles, 20);
    rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
    chartPanel.WithTitle($"Chart — {selectedSymbol} (SMA20 + Vol)");
    RenderChartPanel();
}

void RebuildWatchlist(bool preserveSelection = true)
{
    string? prev = preserveSelection ? selectedSymbol : null;
    lock (quotesBySymbol)
    {
        visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotes, filterText, sortColumn, sortAsc);
    }
    PopulateWatchlistTable();
    watchlistTable.WithTitle($"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})");
    if (visibleQuotes.Count > 0)
    {
        int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
        if (idx >= 0)
        {
            watchlistTable.SelectedIndex = idx;
            selectedSymbol = visibleQuotes[idx].Symbol;
        }
    }
}

watchlistTable.SelectionChanged += (_, idx) =>
{
    if (idx >= 0 && idx < visibleQuotes.Count)
        SelectSymbol(visibleQuotes[idx].Symbol);
};

filterInput.Changed += (_, _) =>
{
    filterText = filterInput.Text;
    RebuildWatchlist(preserveSelection: true);
    UI.MarkDirty();
};

void OpenOrderTicketModal()
{
    string frozenSymbol = selectedSymbol;
    string clientOrderId = Guid.NewGuid().ToString("N")[..12];
    var quote = quotesBySymbol.GetValueOrDefault(frozenSymbol);

    var sideSelect = new Select("Buy", "Sell");
    var typeSelect = new Select("Market", "Limit", "Stop");
    var qtyInput = new TextInput("10", "Quantity");
    var priceInput = new TextInput(quote?.LastPrice?.ToString("F2") ?? "100.00", "Price");
    var slInput = new TextInput("", "Stop Loss (opt)");
    var tpInput = new TextInput("", "Take Profit (opt)");
    var stratInput = new TextInput("SwingPullback", "Strategy");
    var msgLabel = new TextLabel(TextLabelOrientation.Horizontal, "Enter exact decimal values.");
    bool submitting = false;

    var submitBtn = new Button("Submit Order");
    var cancelBtn = new Button("Cancel");
    var body = new VerticalStackPanel(
        new TextLabel(TextLabelOrientation.Horizontal, $"Symbol: {frozenSymbol} (Locked)"),
        sideSelect,
        typeSelect,
        qtyInput,
        priceInput,
        slInput,
        tpInput,
        stratInput,
        msgLabel,
        new HorizontalStackPanel(submitBtn, cancelBtn));

    var dlg = new Dialog($"Order Ticket — {frozenSymbol}", new ModalFormControl(body), DialogButtons.None);
    cancelBtn.Activated += (_, _) => dlg.Close(DialogResult.Cancel);
    submitBtn.Activated += (_, _) =>
    {
        if (submitting) return;
        var side = sideSelect.SelectedIndex == 0 ? OrderSide.Buy : OrderSide.Sell;
        var oType = (OrderType)Math.Clamp(typeSelect.SelectedIndex, 0, 2);
        var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
            clientOrderId, frozenSymbol, side, oType,
            qtyInput.Text, priceInput.Text, slInput.Text, tpInput.Text, stratInput.Text);
        if (!ok || req is null)
        {
            msgLabel.Text = $"INVALID: {err}";
            UI.MarkDirty();
            return;
        }
        submitting = true;
        submitBtn.Text = "Submitting...";
        msgLabel.Text = "Submitting order...";
        UI.MarkDirty();

        _ = Task.Run(async () =>
        {
            try
            {
                var res = await service.SubmitOrderAsync(req, CancellationToken.None);
                UI.Post(() =>
                {
                    if (res.Accepted)
                        dlg.Close(DialogResult.Ok);
                    else
                    {
                        msgLabel.Text = $"REJECTED: {res.Message}";
                        submitBtn.Text = "Submit Order";
                        submitting = false;
                        UI.MarkDirty();
                    }
                });
            }
            catch (Exception ex)
            {
                UI.Post(() =>
                {
                    msgLabel.Text = $"ERROR: {ex.Message}";
                    submitBtn.Text = "Submit Order";
                    submitting = false;
                    UI.MarkDirty();
                });
            }
        });
    };

    dlg.Show();
}

void OpenCommandPaletteModal()
{
    var commands = new (string Id, string Label)[]
    {
        ("order.new", "New Order Ticket"),
        ("sort.symbol", "Sort Watchlist by Symbol"),
        ("sort.change", "Sort Watchlist by Change %"),
        ("conn.toggle", "Toggle Connection Status"),
        ("app.quit", "Quit Application"),
    };
    var list = new ListBox(commands.Select(c => c.Label).ToArray());
    var dlg = new Dialog("Command Palette", list, DialogButtons.Close);
    list.Committed += (_, _) =>
    {
        int idx = list.SelectedIndex;
        dlg.Close(DialogResult.Ok);
        if (idx >= 0 && idx < commands.Length)
        {
            var id = commands[idx].Id;
            if (id == "order.new") OpenOrderTicketModal();
            else if (id == "sort.symbol") { sortColumn = WatchlistSortColumn.Symbol; RebuildWatchlist(); }
            else if (id == "sort.change") { sortColumn = WatchlistSortColumn.ChangePercent; RebuildWatchlist(); }
            else if (id == "conn.toggle") service.SetConnectionStatus(
                accountSummary.Connection == ConnectionStatus.Connected
                    ? ConnectionStatus.Reconnecting : ConnectionStatus.Connected, "Operator toggle");
            else if (id == "app.quit") UI.Stop();
            UI.MarkDirty();
        }
    };
    dlg.Show();
}

UI.RegisterHotKey(new ConsoleKeyInfo('q', ConsoleKey.Q, false, false, false), () => UI.Stop());
UI.RegisterHotKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false), OpenOrderTicketModal);
UI.RegisterHotKey(new ConsoleKeyInfo('\x10', ConsoleKey.P, false, false, true), OpenCommandPaletteModal);
UI.RegisterHotKey(new ConsoleKeyInfo('s', ConsoleKey.S, false, false, false), () =>
{
    sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
    statusLabel.Text = $"Keys: Tab Focus | o Order | Ctrl+P Commands | s Sort | c Conn | q Quit | Sort:{sortColumn}";
    RebuildWatchlist(preserveSelection: true);
    UI.MarkDirty();
});
UI.RegisterHotKey(new ConsoleKeyInfo('c', ConsoleKey.C, false, false, false), () =>
{
    service.SetConnectionStatus(
        accountSummary.Connection == ConnectionStatus.Connected
            ? ConnectionStatus.Reconnecting : ConnectionStatus.Connected,
        "Operator toggle");
    UpdateHeader();
    UI.MarkDirty();
});

UI.Paint += (_, _) =>
{
    var sw = tracker.BeginFrame();
    tracker.EndFrame(sw);
    RenderChartPanel();
};

var reader = service.Subscribe();
service.StartStreaming(opts.UpdatesPerSecond);

using var cts = new CancellationTokenSource();
_ = Task.Run(async () =>
{
    int dirtyCount = 0;
    try
    {
        while (await reader.WaitToReadAsync(cts.Token))
        {
            int batch = 0;
            bool needWatchlist = false;
            bool needTables = false;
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
                        needTables = true;
                        break;
                    case OrdersUpdatedEvent o:
                        orders = o.Orders.ToList();
                        needTables = true;
                        break;
                    case ActivityLoggedEvent a:
                        activities.Insert(0, a.Entry);
                        if (activities.Count > 50) activities.RemoveAt(activities.Count - 1);
                        needTables = true;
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
            dirtyCount++;
            if (dirtyCount % 2 == 0 || needTables || !string.IsNullOrEmpty(lastBannerNotice))
            {
                UI.Post(() =>
                {
                    if (needWatchlist) RebuildWatchlist(preserveSelection: true);
                    if (needTables) PopulatePositionsAndOrders();
                    UpdateHeader();
                    UI.MarkDirty();
                });
            }
        }
    }
    catch (OperationCanceledException) { }
});

if (opts.AutoExitAfterDuration && opts.DurationSeconds > 0)
{
    _ = Task.Delay(TimeSpan.FromSeconds(opts.DurationSeconds), cts.Token)
        .ContinueWith(_ => UI.Post(() => UI.Stop()), TaskScheduler.Default);
}

await UI.Start(root);
cts.Cancel();
service.Unsubscribe(reader);
BenchmarkResultWriter.Save("Jumbee.Console", "0.2.1", opts, tracker);

sealed class ModalFormControl(ILayout layout) : CompositeControl(layout);
