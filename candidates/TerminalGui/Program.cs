using System.Data;
using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: Math.Min(opts.CandleCount, 20_000)); // cap initial eager copy; 100k tested in chart/table

var initial = service.GetSnapshot();
var masterQuotes = initial.Watchlist.ToDictionary(q => q.Symbol, StringComparer.Ordinal);
var allQuotesList = initial.Watchlist.ToList();
List<InstrumentQuote> visibleQuotes = [.. allQuotesList];
var positions = initial.Positions.ToList();
var orders = initial.Orders.ToList();
var history = initial.TradeHistory.ToList();
var activities = initial.Activities.ToList();
var account = initial.Account;

string selectedSymbol = visibleQuotes.Count > 0 ? visibleQuotes[0].Symbol : "AAPL";
var candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);

string filterText = "";
var sortColumn = WatchlistSortColumn.Symbol;
bool sortAsc = true;
bool modalOpen = false;
int orderAttemptSeq = 0;

using var app = Application.Create();
app.Init();
using var cts = new CancellationTokenSource();

var mainWindow = new Window
{
    Title = "Trading Studio — Terminal.Gui v2.6.0",
    Width = Dim.Fill(),
    Height = Dim.Fill()
};

// Top Account Bar
var accountLabel = new Label
{
    X = 0,
    Y = 0,
    Width = Dim.Fill(),
    Height = 1
};

void UpdateAccountHeader()
{
    string conn = account.Connection.ToString().ToUpperInvariant();
    string mode = account.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
    accountLabel.Text = $" Equity: {account.Equity,10:C2} | Buying Power: {account.BuyingPower,10:C2} | Open P&L: {account.UnrealizedPnL,+8:C2} | [{mode}] [{conn}] | Sort:{sortColumn}{(sortAsc ? "▲" : "▼")}";
}
UpdateAccountHeader();

// Watchlist Left Pane
var watchlistFrame = new FrameView
{
    Title = "Watchlist",
    X = 0,
    Y = 1,
    Width = Dim.Percent(42),
    Height = Dim.Percent(55)
};

var filterField = new TextField
{
    X = 0,
    Y = 0,
    Width = Dim.Fill(),
    Height = 1,
    Text = ""
};

var watchlistTable = new TableView
{
    X = 0,
    Y = 1,
    Width = Dim.Fill(),
    Height = Dim.Fill(),
    FullRowSelect = true
};

ITableSource BuildWatchlistSource(IReadOnlyList<InstrumentQuote> rows) =>
    new EnumerableTableSource<InstrumentQuote>(
        rows,
        new Dictionary<string, Func<InstrumentQuote, object>>
        {
            ["Sym"] = q => q.Symbol,
            ["Last"] = q => q.LastPrice?.ToString($"F{q.PriceDecimals}") ?? (q.IsStale ? "STALE" : "N/A"),
            ["Chg%"] = q => q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            ["Vol"] = q => q.Volume.ToString("N0"),
            ["St"] = q => q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK")
        });

void RebuildWatchlistView(bool preserveSelection = true)
{
    string? prev = preserveSelection ? selectedSymbol : null;
    visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotesList, filterText, sortColumn, sortAsc);
    watchlistTable.Table = BuildWatchlistSource(visibleQuotes);
    if (visibleQuotes.Count > 0)
    {
        int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
        if (idx >= 0)
        {
            watchlistTable.SetSelection(0, idx, false);
            watchlistTable.EnsureCursorIsVisible();
            selectedSymbol = visibleQuotes[idx].Symbol;
        }
    }
    watchlistFrame.Title = $"Watchlist ({visibleQuotes.Count}/{allQuotesList.Count})";
}

RebuildWatchlistView(preserveSelection: false);
watchlistFrame.Add(filterField, watchlistTable);

// Chart Right Pane
var chartFrame = new FrameView
{
    Title = $"Chart — {selectedSymbol}",
    X = Pos.Right(watchlistFrame),
    Y = 1,
    Width = Dim.Fill(),
    Height = Dim.Percent(55)
};

var chartView = new ChartCanvasView
{
    X = 0,
    Y = 0,
    Width = Dim.Fill(),
    Height = Dim.Fill()
};

void RefreshChartModel()
{
    var pos = positions.FirstOrDefault(p => p.Symbol == selectedSymbol);
    int vis = Math.Min(48, candles.Count);
    int start = Math.Max(0, candles.Count - vis);
    var snap = ChartViewportEngine.ComputeViewport(
        selectedSymbol, candles, sma20, rsi14, start, vis,
        crosshairOffset: vis - 1,
        entryPrice: pos?.EntryPrice,
        stopLossPrice: pos?.StopLossPrice,
        takeProfitPrice: pos?.TakeProfitPrice);
    chartView.Snapshot = snap;
    chartFrame.Title = $"Chart — {selectedSymbol} (SMA20 + Vol)";
    chartView.SetNeedsDraw();
}
RefreshChartModel();
chartFrame.Add(chartView);

// Bottom Tabbed Pane
var bottomFrame = new FrameView
{
    Title = "Workspace",
    X = 0,
    Y = Pos.Bottom(watchlistFrame),
    Width = Dim.Fill(),
    Height = Dim.Fill(1)
};

var tabs = new Tabs
{
    X = 0,
    Y = 0,
    Width = Dim.Fill(),
    Height = Dim.Fill()
};

var positionsTable = new TableView { Title = "Positions", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), FullRowSelect = true };
var ordersTable = new TableView { Title = "Orders", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), FullRowSelect = true };
var historyTable = new TableView { Title = $"History ({history.Count})", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), FullRowSelect = true };
var activityList = new ListView { Title = "Activity", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

void RefreshBottomTables()
{
    positionsTable.Table = new EnumerableTableSource<Position>(positions, new Dictionary<string, Func<Position, object>>
    {
        ["Symbol"] = p => p.Symbol,
        ["Side"] = p => p.Side.ToString(),
        ["Qty"] = p => p.Quantity.ToString("G"),
        ["Entry"] = p => p.EntryPrice.ToString("F2"),
        ["Last"] = p => p.CurrentPrice.ToString("F2"),
        ["Unrl P&L"] = p => p.UnrealizedPnL.ToString("+0.00;-0.00;0.00")
    });
    ordersTable.Table = new EnumerableTableSource<OrderRecord>(orders, new Dictionary<string, Func<OrderRecord, object>>
    {
        ["OrderId"] = o => o.OrderId,
        ["Symbol"] = o => o.Symbol,
        ["Side"] = o => o.Side.ToString(),
        ["Type"] = o => o.Type.ToString(),
        ["Qty"] = o => o.Quantity.ToString("G"),
        ["Status"] = o => o.Status.ToString(),
        ["Strategy"] = o => o.StrategyName
    });
    historyTable.Table = new EnumerableTableSource<TradeFill>(history, new Dictionary<string, Func<TradeFill, object>>
    {
        ["FillId"] = h => h.FillId,
        ["Symbol"] = h => h.Symbol,
        ["Side"] = h => h.Side.ToString(),
        ["Qty"] = h => h.Quantity.ToString("G"),
        ["Price"] = h => h.FillPrice.ToString("F2"),
        ["Realized"] = h => h.RealizedPnL.ToString("+0.00;-0.00;0.00")
    });
    activityList.SetSource<string>(
        new System.Collections.ObjectModel.ObservableCollection<string>(
            activities.Take(50).Select(a => $"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}")));
}
RefreshBottomTables();

tabs.Add(positionsTable, ordersTable, historyTable, activityList);
bottomFrame.Add(tabs);

var statusBar = new StatusBar([
    new Shortcut(Key.Tab, "Focus", null!),
    new Shortcut(Key.O, "Order", OpenOrderDialog),
    new Shortcut(Key.P.WithCtrl, "Commands", OpenCommandPalette),
    new Shortcut(Key.S, "Sort", CycleSort),
    new Shortcut(Key.C, "Conn", ToggleConnection),
    new Shortcut(Key.Q, "Quit", RequestQuit)
]);

mainWindow.Add(accountLabel, watchlistFrame, chartFrame, bottomFrame, statusBar);

// Interactions
filterField.TextChanged += (_, _) =>
{
    filterText = filterField.Text ?? "";
    RebuildWatchlistView(preserveSelection: true);
};

watchlistTable.ValueChanged += (_, e) =>
{
    int row = e.NewValue?.SelectedCell.Y ?? -1;
    if (row >= 0 && row < visibleQuotes.Count)
    {
        string sym = visibleQuotes[row].Symbol;
        if (sym != selectedSymbol)
        {
            selectedSymbol = sym;
            candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
            sma20 = TechnicalIndicators.CalculateSma(candles, 20);
            rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
            RefreshChartModel();
        }
    }
};

void CycleSort()
{
    sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
    if (sortColumn == WatchlistSortColumn.Symbol) sortAsc = !sortAsc;
    RebuildWatchlistView(preserveSelection: true);
    UpdateAccountHeader();
}

void ToggleConnection()
{
    var next = account.Connection switch
    {
        ConnectionStatus.Connected => ConnectionStatus.Stale,
        ConnectionStatus.Stale => ConnectionStatus.Disconnected,
        _ => ConnectionStatus.Connected
    };
    service.SetConnectionStatus(next, $"Connection switched to {next} via hotkey.");
}

void OpenOrderDialog()
{
    if (modalOpen) return;
    modalOpen = true;
    try
    {
        // Freeze symbol & price at open so background ticks do not mutate form state
        string frozenSymbol = selectedSymbol;
        var q = masterQuotes.GetValueOrDefault(frozenSymbol);
        string defaultPrice = (q?.LastPrice ?? 100.00m).ToString("F2");
        string clientOrderId = $"TG-{++orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";

        var dlg = new Dialog
        {
            Title = $"Order Ticket — {frozenSymbol} (Locked)",
            Width = 56,
            Height = 19
        };

        var sideGroup = new OptionSelector { X = 12, Y = 1, Labels = ["Buy", "Sell"], Orientation = Orientation.Horizontal, Value = 0 };
        var typeGroup = new OptionSelector { X = 12, Y = 2, Labels = ["Market", "Limit", "Stop"], Orientation = Orientation.Horizontal, Value = 1 };
        var qtyField = new TextField { X = 12, Y = 4, Width = 20, Text = "10" };
        var priceField = new TextField { X = 12, Y = 5, Width = 20, Text = defaultPrice };
        var slField = new TextField { X = 12, Y = 6, Width = 20, Text = "" };
        var tpField = new TextField { X = 12, Y = 7, Width = 20, Text = "" };
        var stratField = new TextField { X = 12, Y = 8, Width = 28, Text = "SwingPullback" };
        var msgLabel = new Label { X = 1, Y = 10, Width = Dim.Fill() - 2, Height = 2, Text = "Enter exact decimal values." };

        dlg.Add(
            new Label { X = 1, Y = 0, Text = $"Symbol: {frozenSymbol}" },
            new Label { X = 1, Y = 1, Text = "Side:" }, sideGroup,
            new Label { X = 1, Y = 2, Text = "Type:" }, typeGroup,
            new Label { X = 1, Y = 4, Text = "Qty:" }, qtyField,
            new Label { X = 1, Y = 5, Text = "Price:" }, priceField,
            new Label { X = 1, Y = 6, Text = "StopLoss:" }, slField,
            new Label { X = 1, Y = 7, Text = "TakeProf:" }, tpField,
            new Label { X = 1, Y = 8, Text = "Strategy:" }, stratField,
            msgLabel);

        bool submitting = false;
        var submitBtn = new Button { Text = "Submit Order", IsDefault = true };
        var cancelBtn = new Button { Text = "Cancel" };

        submitBtn.Accepting += (_, ev) =>
        {
            ev.Handled = true;
            if (submitting) return;
            var side = (sideGroup.Value ?? 0) == 0 ? OrderSide.Buy : OrderSide.Sell;
            var oType = (OrderType)(typeGroup.Value ?? 1);
            var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
                clientOrderId, frozenSymbol, side, oType,
                qtyField.Text ?? "", priceField.Text ?? "", slField.Text ?? "", tpField.Text ?? "", stratField.Text ?? "");
            if (!ok || req is null)
            {
                msgLabel.Text = $"INVALID: {err}";
                return;
            }
            submitting = true;
            msgLabel.Text = "Submitting to simulated broker...";
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await service.SubmitOrderAsync(req, cts.Token);
                    app.Invoke(() =>
                    {
                        msgLabel.Text = $"{res.Outcome}: {res.Message}";
                        if (res.Accepted) app.RequestStop(dlg);
                        else submitting = false;
                    });
                }
                catch (Exception ex)
                {
                    app.Invoke(() => { msgLabel.Text = $"ERROR: {ex.Message}"; submitting = false; });
                }
            });
        };

        cancelBtn.Accepting += (_, ev) => { ev.Handled = true; app.RequestStop(dlg); };
        dlg.AddButton(submitBtn);
        dlg.AddButton(cancelBtn);
        app.Run(dlg);
    }
    finally
    {
        modalOpen = false;
    }
}

void OpenCommandPalette()
{
    if (modalOpen) return;
    modalOpen = true;
    try
    {
        var cmds = new (string Label, Action Run)[]
        {
            ("Open Order Ticket", () => OpenOrderDialog()),
            ("Toggle Connection (Connected / Stale / Disconnected)", ToggleConnection),
            ("Cycle Watchlist Sort", CycleSort),
            ("Simulate Slow Broker Response (toggle 1.5s)", () => service.ForceSlowOrderResponse = !service.ForceSlowOrderResponse),
            ("Force Next Order Unknown Outcome", () => service.ForceUnknownNextOrderOutcome = true),
            ("Simulate External Position Close (AAPL)", () => service.SimulatePositionClosedElsewhere("AAPL")),
            ("Quit Application", RequestQuit)
        };
        var dlg = new Dialog { Title = "Command Palette (Ctrl+P)", Width = 62, Height = 14 };
        var list = new ListView
        {
            X = 1, Y = 0, Width = Dim.Fill() - 2, Height = Dim.Fill() - 2,
            Source = new ListWrapper<string>(new System.Collections.ObjectModel.ObservableCollection<string>(cmds.Select(c => c.Label)))
        };
        var runBtn = new Button { Text = "Execute", IsDefault = true };
        var closeBtn = new Button { Text = "Close" };
        Action? deferred = null;
        runBtn.Accepting += (_, ev) =>
        {
            ev.Handled = true;
            int sel = list.SelectedItem ?? -1;
            if (sel >= 0 && sel < cmds.Length)
                deferred = cmds[sel].Run;
            app.RequestStop(dlg);
        };
        closeBtn.Accepting += (_, ev) => { ev.Handled = true; app.RequestStop(dlg); };
        dlg.Add(list);
        dlg.AddButton(runBtn);
        dlg.AddButton(closeBtn);
        app.Run(dlg);
        modalOpen = false;
        deferred?.Invoke();
    }
    finally
    {
        modalOpen = false;
    }
}

void RequestQuit()
{
    cts.Cancel();
    app.RequestStop();
}

app.Keyboard.KeyDown += (_, k) =>
{
    if (modalOpen) return;
    if (k == (Key)'/' && !filterField.HasFocus) { filterField.SetFocus(); k.Handled = true; }
    else if (k == Key.Esc)
    {
        if (filterField.HasFocus) watchlistTable.SetFocus();
        k.Handled = true;
    }
    else if (k == Key.Q && !filterField.HasFocus) { RequestQuit(); k.Handled = true; }
    else if (k == Key.O && !filterField.HasFocus) { OpenOrderDialog(); k.Handled = true; }
    else if (k == Key.P.WithCtrl) { OpenCommandPalette(); k.Handled = true; }
    else if (k == Key.S && !filterField.HasFocus) { CycleSort(); k.Handled = true; }
    else if (k == Key.C && !filterField.HasFocus) { ToggleConnection(); k.Handled = true; }
};

// Independent background simulation stream + coalesced UI refresh (~20 Hz)
service.StartStreaming(opts.UpdatesPerSecond);
var reader = service.Subscribe();
bool dirtyWatchlist = false;
bool dirtyAccount = false;
bool dirtyPositions = false;
bool dirtyOrders = false;
bool dirtyChart = false;

_ = Task.Run(async () =>
{
    try
    {
        while (await reader.WaitToReadAsync(cts.Token))
        {
            while (reader.TryRead(out var ev))
            {
                tracker.RecordEvents(1);
                switch (ev)
                {
                    case MarketTicksBatchEvent batch:
                        lock (masterQuotes)
                        {
                            foreach (var q in batch.UpdatedQuotes)
                            {
                                masterQuotes[q.Symbol] = q;
                                int idx = allQuotesList.FindIndex(x => x.Symbol == q.Symbol);
                                if (idx >= 0) allQuotesList[idx] = q;
                            }
                        }
                        dirtyWatchlist = true;
                        break;
                    case AccountUpdatedEvent a:
                        account = a.Account;
                        dirtyAccount = true;
                        break;
                    case PositionsUpdatedEvent p:
                        positions = p.Positions.ToList();
                        dirtyPositions = true;
                        break;
                    case OrdersUpdatedEvent o:
                        orders = o.Orders.ToList();
                        dirtyOrders = true;
                        break;
                    case CandleTickEvent ct when ct.Symbol == selectedSymbol:
                        if (candles.Count > 0) candles[^1] = ct.Candle;
                        dirtyChart = true;
                        break;
                    case ActivityLoggedEvent act:
                        activities.Insert(0, act.Entry);
                        if (activities.Count > 200) activities.RemoveAt(activities.Count - 1);
                        dirtyOrders = true;
                        break;
                }
            }
        }
    }
    catch (OperationCanceledException) { }
});

_ = Task.Run(async () =>
{
    try
    {
        var start = DateTimeOffset.UtcNow;
        while (!cts.Token.IsCancellationRequested)
        {
            await Task.Delay(50, cts.Token); // 20 Hz UI coalesce cap
            tracker.SamplePeak();

            if (opts.AutoExitAfterDuration && (DateTimeOffset.UtcNow - start).TotalSeconds >= opts.DurationSeconds)
            {
                app.Invoke(RequestQuit);
                break;
            }

            if (dirtyWatchlist || dirtyAccount || dirtyPositions || dirtyOrders || dirtyChart)
            {
                bool dw = dirtyWatchlist; dirtyWatchlist = false;
                bool da = dirtyAccount; dirtyAccount = false;
                bool dp = dirtyPositions || dirtyOrders; dirtyPositions = false; dirtyOrders = false;
                bool dc = dirtyChart; dirtyChart = false;

                app.Invoke(() =>
                {
                    long t0 = tracker.BeginFrame();
                    if (dw)
                    {
                        lock (masterQuotes)
                        {
                            if (string.IsNullOrWhiteSpace(filterText) && sortColumn == WatchlistSortColumn.Symbol && sortAsc)
                            {
                                watchlistTable.Update();
                            }
                            else
                            {
                                RebuildWatchlistView(preserveSelection: true);
                            }
                        }
                    }
                    if (da) UpdateAccountHeader();
                    if (dp) RefreshBottomTables();
                    if (dc) RefreshChartModel();
                    tracker.EndFrame(t0);
                });
            }
        }
    }
    catch (OperationCanceledException) { }
});

long firstFrame = tracker.BeginFrame();
watchlistTable.SetFocus();
app.Run(mainWindow);
tracker.EndFrame(firstFrame);
cts.Cancel();
service.Unsubscribe(reader);
BenchmarkResultWriter.Save("Terminal.Gui", "2.6.0", opts, tracker);

sealed class ChartCanvasView : View
{
    public ChartViewportSnapshot? Snapshot { get; set; }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        var vp = Viewport;
        if (vp.Width < 10 || vp.Height < 5 || Snapshot is null)
            return true;

        var lines = ChartViewportEngine.RenderUnicodeCandlestickLines(Snapshot, vp.Width, vp.Height);
        for (int r = 0; r < lines.Length && r < vp.Height; r++)
        {
            Move(0, r);
            AddStr(lines[r]);
        }
        return true;
    }
}
