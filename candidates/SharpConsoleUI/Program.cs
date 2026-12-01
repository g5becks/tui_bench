using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Controls;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Layout;
using SharpConsoleUI.Themes;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: Math.Min(opts.CandleCount, 20_000));

var initial = service.GetSnapshot();
var quotesBySymbol = initial.Watchlist.ToDictionary(q => q.Symbol, StringComparer.Ordinal);
var allQuotes = initial.Watchlist.ToList();
List<InstrumentQuote> visibleQuotes = [.. allQuotes];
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

var system = new ConsoleWindowSystem(RenderMode.Buffer);
using var cts = new CancellationTokenSource();

var accountMarkup = Controls.Markup("").StickyTop().Build();
void UpdateAccountHeader()
{
    string mode = account.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
    string conn = account.Connection.ToString().ToUpperInvariant();
    accountMarkup.SetContent([
        $"[bold cyan]Trading Studio (SharpConsoleUI 2.11)[/] | Eq: [green]{account.Equity:C2}[/] | BP: {account.BuyingPower:C2} | Open P&L: {account.UnrealizedPnL:+0.00;-0.00;0.00} | [{mode}] [{conn}] | Sort:{sortColumn}"
    ]);
}
UpdateAccountHeader();

var watchlistSource = new QuoteTableDataSource(visibleQuotes);
var watchlistTable = Controls.Table()
    .Interactive()
    .WithVerticalAlignment(VerticalAlignment.Fill)
    .StretchHorizontal()
    .Build();
watchlistTable.DataSource = watchlistSource;

var filterPrompt = Controls.Prompt("Filter: ")
    .Build();

var chartCanvas = Controls.Canvas(64, 14)
    .AutoSize(true)
    .AutoClear(true)
    .OnPaint((_, e) =>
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

        var lines = ChartViewportEngine.RenderUnicodeCandlestickLines(snap, Math.Max(12, e.CanvasWidth), Math.Max(6, e.CanvasHeight));
        for (int r = 0; r < lines.Length && r < e.CanvasHeight; r++)
        {
            e.Graphics.WriteString(0, r, lines[r], Color.White, Color.Black);
        }
    })
    .Build();

var chartHeader = Controls.Markup($"[bold yellow]Chart — {selectedSymbol} (SMA20 + Vol)[/]").Build();

var positionsTable = Controls.Table()
    .AddColumn("Symbol").AddColumn("Side").AddColumn("Qty").AddColumn("Entry").AddColumn("Last").AddColumn("Unrl P&L")
    .StretchHorizontal()
    .Build();
var ordersTable = Controls.Table()
    .AddColumn("OrderId").AddColumn("Symbol").AddColumn("Side").AddColumn("Type").AddColumn("Qty").AddColumn("Status").AddColumn("Strategy")
    .StretchHorizontal()
    .Build();
var historyTable = Controls.Table()
    .StretchHorizontal()
    .Build();
historyTable.DataSource = new HistoryTableDataSource(history);
var activityMarkup = Controls.Markup("").Build();

void RefreshBottomTables()
{
    positionsTable.ClearRows();
    foreach (var p in positions)
        positionsTable.AddRow(p.Symbol, p.Side.ToString(), p.Quantity.ToString("G"), p.EntryPrice.ToString("F2"), p.CurrentPrice.ToString("F2"), p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"));

    ordersTable.ClearRows();
    foreach (var o in orders.Take(30))
        ordersTable.AddRow(o.OrderId, o.Symbol, o.Side.ToString(), o.Type.ToString(), o.Quantity.ToString("G"), o.Status.ToString(), o.StrategyName);

    activityMarkup.SetContent(activities.Take(12)
        .Select(a => $"[[{a.TimestampUtc:HH:mm:ss}]] [[{a.Severity}]] {a.Category}: {a.Message}")
        .ToList());
}
RefreshBottomTables();

var bottomTabs = Controls.TabControl()
    .AddTab("Positions", positionsTable)
    .AddTab("Orders", ordersTable)
    .AddTab($"History ({history.Count})", historyTable)
    .AddTab("Activity", activityMarkup)
    .Fill()
    .Build();

var topGrid = Controls.HorizontalGrid()
    .Column(c => c.Flex(0.42).AsScrollable(_ => { }).Add(filterPrompt).Add(watchlistTable))
    .WithSplitterAfter(0)
    .Column(c => c.Flex(0.58).Add(chartHeader).Add(chartCanvas))
    .Build();

var statusBar = Controls.Markup("[dim]Tab Focus | o Order | Ctrl+P Commands | s Sort | c Conn | q Quit[/]")
    .StickyBottom()
    .Build();

void RebuildWatchlist(bool preserveSelection = true)
{
    string? prev = preserveSelection ? selectedSymbol : null;
    lock (quotesBySymbol)
    {
        visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotes, filterText, sortColumn, sortAsc);
    }
    watchlistSource.UpdateData(visibleQuotes);
    watchlistTable.DataSource = watchlistSource;
    if (visibleQuotes.Count > 0)
    {
        int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
        if (idx >= 0)
        {
            watchlistTable.SelectedRowIndex = idx;
            selectedSymbol = visibleQuotes[idx].Symbol;
        }
    }
}

void SelectSymbol(string sym)
{
    if (sym == selectedSymbol) return;
    selectedSymbol = sym;
    candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
    sma20 = TechnicalIndicators.CalculateSma(candles, 20);
    rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
    chartHeader.SetContent([$"Chart — {selectedSymbol} (SMA20 + Vol)"]);
    chartCanvas.Invalidate();
}

watchlistTable.SelectedRowChanged += (_, idx) =>
{
    if (idx >= 0 && idx < visibleQuotes.Count)
        SelectSymbol(visibleQuotes[idx].Symbol);
};

filterPrompt.InputChanged += (_, text) =>
{
    filterText = text ?? "";
    RebuildWatchlist(preserveSelection: true);
};

void CycleSort()
{
    sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
    if (sortColumn == WatchlistSortColumn.Symbol) sortAsc = !sortAsc;
    RebuildWatchlist(preserveSelection: true);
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

Window? mainWindow = null;

void OpenOrderModal()
{
    if (modalOpen || mainWindow is null) return;
    modalOpen = true;
    string frozenSymbol = selectedSymbol;
    var q = quotesBySymbol.GetValueOrDefault(frozenSymbol);
    string clientOrderId = $"SC-{++orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";

    var sideDropdown = Controls.Dropdown("Side: ").AddItem("Buy").AddItem("Sell").SelectedIndex(0).Build();
    var typeDropdown = Controls.Dropdown("Type: ").AddItem("Market").AddItem("Limit").AddItem("Stop").SelectedIndex(1).Build();
    var qtyPrompt = Controls.Prompt("Qty: ").WithInput("10").Build();
    var pricePrompt = Controls.Prompt("Price: ").WithInput((q?.LastPrice ?? 100.00m).ToString("F2")).Build();
    var slPrompt = Controls.Prompt("StopLoss: ").WithInput("").Build();
    var tpPrompt = Controls.Prompt("TakeProf: ").WithInput("").Build();
    var stratPrompt = Controls.Prompt("Strategy: ").WithInput("SwingPullback").Build();
    var msgLabel = Controls.Markup("Enter exact decimal values.").Build();
    bool submitting = false;

    Window? modalWin = null;
    var submitBtn = Controls.Button("Submit Order")
        .OnClick((_, _) =>
        {
            if (submitting) return;
            var side = sideDropdown.SelectedIndex == 0 ? OrderSide.Buy : OrderSide.Sell;
            var oType = (OrderType)Math.Clamp(typeDropdown.SelectedIndex, 0, 2);
            var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
                clientOrderId, frozenSymbol, side, oType,
                qtyPrompt.Input, pricePrompt.Input, slPrompt.Input, tpPrompt.Input, stratPrompt.Input);
            if (!ok || req is null)
            {
                msgLabel.SetContent([$"[red]INVALID: {err}[/]"]);
                return;
            }
            submitting = true;
            msgLabel.SetContent(["[yellow]Submitting...[/]"]);
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await service.SubmitOrderAsync(req, cts.Token);
                    if (res.Accepted)
                    {
                        modalOpen = false;
                        modalWin?.Close();
                    }
                    else
                    {
                        msgLabel.SetContent([$"[red]{res.Outcome}: {res.Message}[/]"]);
                        submitting = false;
                    }
                }
                catch (Exception ex)
                {
                    msgLabel.SetContent([$"[red]ERROR: {ex.Message}[/]"]);
                    submitting = false;
                }
            });
        })
        .Build();

    var cancelBtn = Controls.Button("Cancel")
        .OnClick((_, _) => { modalOpen = false; modalWin?.Close(); })
        .Build();

    modalWin = new WindowBuilder(system)
        .WithTitle($"Order Ticket — {frozenSymbol} (Locked)")
        .WithParent(mainWindow)
        .AsModal()
        .Centered()
        .WithSize(58, 17)
        .AddControl(Controls.Markup($"[bold]Symbol: {frozenSymbol}[/]").Build())
        .AddControl(sideDropdown)
        .AddControl(typeDropdown)
        .AddControl(qtyPrompt)
        .AddControl(pricePrompt)
        .AddControl(slPrompt)
        .AddControl(tpPrompt)
        .AddControl(stratPrompt)
        .AddControl(msgLabel)
        .AddControl(HorizontalGridControl.ButtonRow([submitBtn, cancelBtn]))
        .OnKeyPressed((_, e) =>
        {
            if (e.KeyInfo.Key == ConsoleKey.Escape)
            {
                e.Handled = true;
                modalOpen = false;
                modalWin?.Close();
            }
        })
        .BuildAndShow();
}

void OpenCommandPalette()
{
    if (modalOpen || mainWindow is null) return;
    modalOpen = true;
    Window? palWin = null;

    void RunAndClose(Action act)
    {
        modalOpen = false;
        palWin?.Close();
        act();
    }

    var cmdList = Controls.List("Commands")
        .AddItem("Open Order Ticket")
        .AddItem("Toggle Connection (Connected/Stale/Disconnected)")
        .AddItem("Cycle Watchlist Sort")
        .AddItem("Simulate Slow Broker Response")
        .AddItem("Force Next Order Unknown Outcome")
        .AddItem("Quit")
        .OnItemActivated((_, item) =>
        {
            switch (item.Text)
            {
                case "Open Order Ticket": RunAndClose(OpenOrderModal); break;
                case "Toggle Connection (Connected/Stale/Disconnected)": RunAndClose(ToggleConnection); break;
                case "Cycle Watchlist Sort": RunAndClose(CycleSort); break;
                case "Simulate Slow Broker Response": RunAndClose(() => service.ForceSlowOrderResponse = !service.ForceSlowOrderResponse); break;
                case "Force Next Order Unknown Outcome": RunAndClose(() => service.ForceUnknownNextOrderOutcome = true); break;
                case "Quit": RunAndClose(() => { cts.Cancel(); system.Shutdown(0); }); break;
            }
        })
        .Build();

    palWin = new WindowBuilder(system)
        .WithTitle("Command Palette (Ctrl+P)")
        .WithParent(mainWindow)
        .AsModal()
        .Centered()
        .WithSize(56, 12)
        .AddControl(cmdList)
        .OnKeyPressed((_, e) =>
        {
            if (e.KeyInfo.Key == ConsoleKey.Escape)
            {
                e.Handled = true;
                modalOpen = false;
                palWin?.Close();
            }
        })
        .BuildAndShow();
}

service.StartStreaming(opts.UpdatesPerSecond);
var reader = service.Subscribe();

mainWindow = new WindowBuilder(system)
    .WithTitle("Trading Studio — SharpConsoleUI 2.11.0")
    .Maximized()
    .AddControl(accountMarkup)
    .AddControl(topGrid)
    .AddControl(bottomTabs)
    .AddControl(statusBar)
    .WithAsyncWindowThread(async (window, ct) =>
    {
        var start = DateTimeOffset.UtcNow;
        while (!ct.IsCancellationRequested && !cts.Token.IsCancellationRequested)
        {
            await Task.Delay(50, ct);
            tracker.SamplePeak();

            if (opts.AutoExitAfterDuration && (DateTimeOffset.UtcNow - start).TotalSeconds >= opts.DurationSeconds)
            {
                cts.Cancel();
                system.Shutdown(0);
                break;
            }

            bool dirtyWatchlist = false, dirtyAccount = false, dirtyBottom = false, dirtyChart = false;
            while (reader.TryRead(out var ev))
            {
                tracker.RecordEvents(1);
                switch (ev)
                {
                    case MarketTicksBatchEvent batch:
                        lock (quotesBySymbol)
                        {
                            foreach (var q in batch.UpdatedQuotes)
                            {
                                quotesBySymbol[q.Symbol] = q;
                                int idx = allQuotes.FindIndex(x => x.Symbol == q.Symbol);
                                if (idx >= 0) allQuotes[idx] = q;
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
                        dirtyBottom = true;
                        break;
                    case OrdersUpdatedEvent o:
                        orders = o.Orders.ToList();
                        dirtyBottom = true;
                        break;
                    case CandleTickEvent ctEv when ctEv.Symbol == selectedSymbol:
                        if (candles.Count > 0) candles[^1] = ctEv.Candle;
                        dirtyChart = true;
                        break;
                    case ActivityLoggedEvent act:
                        activities.Insert(0, act.Entry);
                        if (activities.Count > 200) activities.RemoveAt(activities.Count - 1);
                        dirtyBottom = true;
                        break;
                }
            }

            if (dirtyWatchlist || dirtyAccount || dirtyBottom || dirtyChart)
            {
                long t0 = tracker.BeginFrame();
                if (dirtyWatchlist)
                {
                    if (string.IsNullOrWhiteSpace(filterText) && sortColumn == WatchlistSortColumn.Symbol && sortAsc)
                    {
                        watchlistSource.UpdateData(allQuotes);
                        watchlistTable.Invalidate();
                    }
                    else
                    {
                        RebuildWatchlist(preserveSelection: true);
                    }
                }
                if (dirtyAccount) UpdateAccountHeader();
                if (dirtyBottom) RefreshBottomTables();
                if (dirtyChart) chartCanvas.Invalidate();
                tracker.EndFrame(t0);
            }
        }
    })
    .OnKeyPressed((_, e) =>
    {
        if (modalOpen) return;
        if (e.KeyInfo.Key == ConsoleKey.P && e.KeyInfo.Modifiers.HasFlag(ConsoleModifiers.Control))
        {
            e.Handled = true;
            OpenCommandPalette();
        }
        else if (filterPrompt.HasFocus && e.KeyInfo.Key == ConsoleKey.Escape)
        {
            e.Handled = true;
            mainWindow?.FocusManager.SetFocus(watchlistTable, SharpConsoleUI.Controls.FocusReason.Programmatic);
        }
        else if (!filterPrompt.HasFocus)
        {
            if (e.KeyInfo.KeyChar == '/')
            {
                e.Handled = true;
                mainWindow?.FocusManager.SetFocus(filterPrompt, SharpConsoleUI.Controls.FocusReason.Programmatic);
            }
            else if (e.KeyInfo.KeyChar is 'q' or 'Q')
            {
                e.Handled = true;
                cts.Cancel();
                system.Shutdown(0);
            }
            else if (e.KeyInfo.KeyChar is 'o' or 'O')
            {
                e.Handled = true;
                OpenOrderModal();
            }
            else if (e.KeyInfo.KeyChar is 's' or 'S')
            {
                e.Handled = true;
                CycleSort();
            }
            else if (e.KeyInfo.KeyChar is 'c' or 'C')
            {
                e.Handled = true;
                ToggleConnection();
            }
        }
    })
    .BuildAndShow();

mainWindow.FocusManager.SetFocus(watchlistTable, SharpConsoleUI.Controls.FocusReason.Programmatic);

long firstFrame = tracker.BeginFrame();
system.Run();
tracker.EndFrame(firstFrame);
cts.Cancel();
service.Unsubscribe(reader);
BenchmarkResultWriter.Save("SharpConsoleUI", "2.11.0", opts, tracker);

sealed class QuoteTableDataSource : ITableDataSource
{
    public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged;
    private List<InstrumentQuote> _rows;
    public QuoteTableDataSource(List<InstrumentQuote> rows) => _rows = rows;
    public void UpdateData(List<InstrumentQuote> rows)
    {
        _rows = rows;
        CollectionChanged?.Invoke(this, new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }
    public int RowCount => _rows.Count;
    public int ColumnCount => 5;
    public bool CanFilter => false;
    public string GetColumnHeader(int col) => col switch { 0 => "Sym", 1 => "Last", 2 => "Chg%", 3 => "Vol", _ => "St" };
    public string GetCellValue(int row, int col)
    {
        if (row < 0 || row >= _rows.Count) return "";
        var q = _rows[row];
        return col switch
        {
            0 => q.Symbol,
            1 => q.LastPrice?.ToString($"F{q.PriceDecimals}") ?? (q.IsStale ? "STALE" : "N/A"),
            2 => q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-",
            3 => q.Volume.ToString("N0"),
            _ => q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK")
        };
    }
    public TextJustification GetColumnAlignment(int col) => col is 1 or 2 or 3 ? TextJustification.Right : TextJustification.Left;
    public int? GetColumnWidth(int col) => null;
    public int? GetColumnMinWidth(int col) => null;
    public Color? GetRowBackgroundColor(int row) => null;
    public Color? GetRowForegroundColor(int row) => null;
    public bool IsRowEnabled(int row) => true;
    public object? GetRowTag(int row) => row >= 0 && row < _rows.Count ? _rows[row].Symbol : null;
    public bool CanSort(int col) => false;
    public void Sort(int col, SortDirection dir) { }
    public void ClearSort() { }
    public void ApplyFilter(string filterText, string? columnName, FilterOperator op) { }
    public void ClearFilter() { }
}

sealed class HistoryTableDataSource(List<TradeFill> rows) : ITableDataSource
{
    public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged { add { } remove { } }
    public int RowCount => rows.Count;
    public int ColumnCount => 6;
    public bool CanFilter => false;
    public string GetColumnHeader(int col) => col switch { 0 => "FillId", 1 => "Sym", 2 => "Side", 3 => "Qty", 4 => "Price", _ => "Realized" };
    public string GetCellValue(int row, int col)
    {
        var h = rows[row];
        return col switch
        {
            0 => h.FillId,
            1 => h.Symbol,
            2 => h.Side.ToString(),
            3 => h.Quantity.ToString("G"),
            4 => h.FillPrice.ToString("F2"),
            _ => h.RealizedPnL.ToString("+0.00;-0.00;0.00")
        };
    }
    public TextJustification GetColumnAlignment(int col) => col >= 3 ? TextJustification.Right : TextJustification.Left;
    public int? GetColumnWidth(int col) => null;
    public int? GetColumnMinWidth(int col) => null;
    public Color? GetRowBackgroundColor(int row) => null;
    public Color? GetRowForegroundColor(int row) => null;
    public bool IsRowEnabled(int row) => true;
    public object? GetRowTag(int row) => rows[row].FillId;
    public bool CanSort(int col) => false;
    public void Sort(int col, SortDirection dir) { }
    public void ClearSort() { }
    public void ApplyFilter(string filterText, string? columnName, FilterOperator op) { }
    public void ClearFilter() { }
}
