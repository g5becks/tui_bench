using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Commands;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.DataGrid;
using XenoAtom.Terminal.UI.Extensions.CodeEditor.TextMateSharp;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;

var opts = BenchmarkRunOptions.Parse(args);
var tracker = new BenchmarkSessionTracker();
var wsConfig = PhaseCWorkspaceConfig.LoadOrDefault(opts.WorkspaceConfigPath);

await using var service = new SimulatedTradingService(
    watchlistSize: opts.WatchlistCount,
    historySize: opts.HistoryCount,
    candleCount: opts.CandleCount);

var initial = service.GetSnapshot();
var quotesBySymbol = initial.Watchlist.ToDictionary(q => q.Symbol, StringComparer.Ordinal);
var allQuotes = initial.Watchlist.ToList();

var accountState = new State<AccountSummary>(initial.Account);
var selectedSymbolState = new State<string>(
    quotesBySymbol.ContainsKey(wsConfig.SelectedSymbol) ? wsConfig.SelectedSymbol : (allQuotes.Count > 0 ? allQuotes[0].Symbol : "AAPL"));
var filterState = new State<string>("");
var sortColumnState = new State<WatchlistSortColumn>(WatchlistSortColumn.Symbol);
var sortAscState = new State<bool>(true);
var positionsState = new State<IReadOnlyList<Position>>(initial.Positions);
var ordersState = new State<IReadOnlyList<OrderRecord>>(initial.Orders);
var activitiesState = new State<IReadOnlyList<ActivityEntry>>(initial.Activities);

var candles = service.GetCandles(selectedSymbolState.Value, opts.CandleCount).ToList();
var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
var chartVersionState = new State<int>(0);
int visibleCandles = Math.Clamp(wsConfig.VisibleCandles, 16, Math.Max(16, candles.Count));
int viewEndOffset = 0; // 0 = pinned to latest bar
int crosshairFromEnd = 0;
bool showBottom = wsConfig.ShowBottomPanel;
string presetName = wsConfig.Preset;

var watchlistDoc = new DataGridListDocument<QuoteRowModel>();
watchlistDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((QuoteRowModel)o).Symbol, null!)));
watchlistDoc.AddColumn(new DataGridColumnInfo("Last", "Last", typeof(string), true, new BindingAccessor<string>("Last", o => ((QuoteRowModel)o).LastText, null!)));
watchlistDoc.AddColumn(new DataGridColumnInfo("Chg", "Chg%", typeof(string), true, new BindingAccessor<string>("Chg", o => ((QuoteRowModel)o).ChgText, null!)));
watchlistDoc.AddColumn(new DataGridColumnInfo("Vol", "Volume", typeof(string), true, new BindingAccessor<string>("Vol", o => ((QuoteRowModel)o).VolText, null!)));
watchlistDoc.AddColumn(new DataGridColumnInfo("St", "St", typeof(string), true, new BindingAccessor<string>("St", o => ((QuoteRowModel)o).StatusText, null!)));

var rowModels = new Dictionary<string, QuoteRowModel>(StringComparer.Ordinal);
List<InstrumentQuote> visibleQuotes = [];

void RebuildWatchlistDoc(bool preserveSelection = true)
{
    string? prev = preserveSelection ? selectedSymbolState.Value : null;
    visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotes, filterState.Value, sortColumnState.Value, sortAscState.Value);
    using (watchlistDoc.BeginUpdate())
    {
        if (watchlistDoc.Rows.Count > 0) watchlistDoc.RemoveRows(0, watchlistDoc.Rows.Count);
        foreach (var q in visibleQuotes)
        {
            if (!rowModels.TryGetValue(q.Symbol, out var rm))
            {
                rm = new QuoteRowModel(q);
                rowModels[q.Symbol] = rm;
            }
            else rm.Update(q);
            watchlistDoc.AddRow(rm);
        }
    }
    if (visibleQuotes.Count > 0)
    {
        int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
        if (idx >= 0) selectedSymbolState.Value = visibleQuotes[idx].Symbol;
    }
}
RebuildWatchlistDoc(preserveSelection: false);

var watchlistView = new DataGridDocumentView(watchlistDoc, System.Globalization.CultureInfo.InvariantCulture);
var watchlistGrid = new DataGridControl(watchlistDoc, watchlistView).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);

var historyDoc = new DataGridListDocument<TradeFill>();
historyDoc.AddColumn(new DataGridColumnInfo("Id", "FillId", typeof(string), true, new BindingAccessor<string>("Id", o => ((TradeFill)o).FillId, null!)));
historyDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((TradeFill)o).Symbol, null!)));
historyDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((TradeFill)o).Side.ToString(), null!)));
historyDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((TradeFill)o).Quantity.ToString("G"), null!)));
historyDoc.AddColumn(new DataGridColumnInfo("Px", "Price", typeof(string), true, new BindingAccessor<string>("Px", o => ((TradeFill)o).FillPrice.ToString("F2"), null!)));
historyDoc.AddColumn(new DataGridColumnInfo("PnL", "Realized", typeof(string), true, new BindingAccessor<string>("PnL", o => ((TradeFill)o).RealizedPnL.ToString("+0.00;-0.00;0.00"), null!)));
using (historyDoc.BeginUpdate())
{
    foreach (var h in initial.TradeHistory) historyDoc.AddRow(h);
}
var historyGrid = new DataGridControl(historyDoc).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);

var accountHeader = new TextBlock(() =>
{
    var a = accountState.Value;
    string mode = a.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
    string conn = a.Connection.ToString().ToUpperInvariant();
    return $" Trading Studio (PhaseC XenoAtom 3.12) | Eq: {a.Equity:C2} | BP: {a.BuyingPower:C2} | P&L: {a.UnrealizedPnL:+0.00;-0.00;0.00} | [{mode}] [{conn}] | [{presetName}]";
});

var filterBox = new TextBox(filterState!).Placeholder("Filter symbol/name...");
filterBox.TextDocument.Changed += (_, _) => RebuildWatchlistDoc(preserveSelection: true);

var watchlistPane = new Border(
    new VStack(
        new TextBlock(() => $"Watchlist ({visibleQuotes.Count}/{allQuotes.Count}) Sort:{sortColumnState.Value}{(sortAscState.Value ? "▲" : "▼")}"),
        filterBox,
        watchlistGrid
    )
).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

var chartCanvas = new Canvas(ctx =>
{
    long t0 = tracker.BeginFrame();
    _ = chartVersionState.Value;
    string sym = selectedSymbolState.Value;
    var pos = positionsState.Value.FirstOrDefault(p => p.Symbol == sym);
    int vis = Math.Clamp(visibleCandles, 12, Math.Max(12, candles.Count));
    int start = Math.Clamp(candles.Count - vis - viewEndOffset, 0, Math.Max(0, candles.Count - vis));
    int crossOffset = Math.Clamp(vis - 1 - crosshairFromEnd, 0, Math.Max(0, vis - 1));

    var snap = ChartViewportEngine.ComputeViewport(
        sym, candles, sma20, rsi14, start, vis,
        crosshairOffset: crossOffset,
        entryPrice: pos?.EntryPrice,
        stopLossPrice: pos?.StopLossPrice,
        takeProfitPrice: pos?.TakeProfitPrice);

    var w = Math.Max(16, ctx.Bounds.Width);
    var h = Math.Max(10, ctx.Bounds.Height);
    ctx.Clear(new System.Text.Rune(' '), Style.None);
    var grid = ChartViewportEngine.RenderColorMultiPanelChart(snap, w, h);
    for (int r = 0; r < h; r++)
    {
        for (int c = 0; c < w; c++)
        {
            var cell = grid[r, c];
            if (cell.Glyph != ' ')
                ctx.SetPixel(c, r, new System.Text.Rune(cell.Glyph), Style.None.WithForeground(Color.Rgb(cell.R, cell.G, cell.B)));
        }
    }
    tracker.EndFrame(t0);
}).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

var chartPane = new Border(
    new DockLayout()
        .Top(new TextBlock(() => $"Chart — {selectedSymbolState.Value} ({candles.Count:N0} bars | SMA20 + Vol + RSI14 | +/- Zoom ,/. Pan [/] Crosshair)"))
        .Content(chartCanvas)
).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

var posDoc = new DataGridListDocument<Position>();
posDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((Position)o).Symbol, null!)));
posDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((Position)o).Side.ToString(), null!)));
posDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((Position)o).Quantity.ToString("G"), null!)));
posDoc.AddColumn(new DataGridColumnInfo("Entry", "Entry", typeof(string), true, new BindingAccessor<string>("Entry", o => ((Position)o).EntryPrice.ToString("F2"), null!)));
posDoc.AddColumn(new DataGridColumnInfo("Last", "Last", typeof(string), true, new BindingAccessor<string>("Last", o => ((Position)o).CurrentPrice.ToString("F2"), null!)));
posDoc.AddColumn(new DataGridColumnInfo("PnL", "Unrl P&L", typeof(string), true, new BindingAccessor<string>("PnL", o => ((Position)o).UnrealizedPnL.ToString("+0.00;-0.00;0.00"), null!)));
void SyncPositionsDoc()
{
    using (posDoc.BeginUpdate())
    {
        if (posDoc.Rows.Count > 0) posDoc.RemoveRows(0, posDoc.Rows.Count);
        foreach (var p in positionsState.Value) posDoc.AddRow(p);
    }
}
SyncPositionsDoc();
var positionsGrid = new DataGridControl(posDoc).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);

var ordDoc = new DataGridListDocument<OrderRecord>();
ordDoc.AddColumn(new DataGridColumnInfo("Id", "OrderId", typeof(string), true, new BindingAccessor<string>("Id", o => ((OrderRecord)o).OrderId, null!)));
ordDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((OrderRecord)o).Symbol, null!)));
ordDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((OrderRecord)o).Side.ToString(), null!)));
ordDoc.AddColumn(new DataGridColumnInfo("Type", "Type", typeof(string), true, new BindingAccessor<string>("Type", o => ((OrderRecord)o).Type.ToString(), null!)));
ordDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((OrderRecord)o).Quantity.ToString("G"), null!)));
ordDoc.AddColumn(new DataGridColumnInfo("St", "Status", typeof(string), true, new BindingAccessor<string>("St", o => ((OrderRecord)o).Status.ToString(), null!)));
ordDoc.AddColumn(new DataGridColumnInfo("Strat", "Strategy", typeof(string), true, new BindingAccessor<string>("Strat", o => ((OrderRecord)o).StrategyName, null!)));
void SyncOrdersDoc()
{
    using (ordDoc.BeginUpdate())
    {
        if (ordDoc.Rows.Count > 0) ordDoc.RemoveRows(0, ordDoc.Rows.Count);
        foreach (var o in ordersState.Value) ordDoc.AddRow(o);
    }
}
SyncOrdersDoc();
var ordersGrid = new DataGridControl(ordDoc).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);

var activityLog = new LogControl().HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);
foreach (var a in activitiesState.Value.Take(25).Reverse())
    activityLog.AppendLine($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}");

string fsharpScript = FSharpIndicatorGenerator.GenerateScript(opts.EditorLines);
var fsharpHighlighter = new TextMateCodeEditorSyntaxHighlighter(new TextMateCodeEditorOptions
{
    FileName = "SwingIndicators.fs",
    LanguageId = "fsharp",
    ScopeName = "source.fsharp"
});
var codeEditor = new CodeEditor(fsharpScript)
{
    ShowLineNumbers = true,
    HighlightCurrentLine = true,
    SyntaxHighlighter = fsharpHighlighter
}.HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

var bottomTabs = new TabControl(
    new TabPage(new TextBlock("Positions"), positionsGrid),
    new TabPage(new TextBlock("Orders"), ordersGrid),
    new TabPage(new TextBlock($"History ({initial.TradeHistory.Length})"), historyGrid),
    new TabPage(new TextBlock("Activity"), activityLog),
    new TabPage(new TextBlock($"F# Script ({opts.EditorLines}L)"), codeEditor)
).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

if (string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
    bottomTabs.SelectedIndex = 4;

var topSplit = new HSplitter(watchlistPane, chartPane).Ratio(0.38);
var mainSplit = new VSplitter(topSplit, bottomTabs).Ratio(wsConfig.TopRatio);
var workspaceContainer = new DockLayout().Content(showBottom ? (Visual)mainSplit : topSplit);
var footer = new TextBlock("o Order | Ctrl+P Cmd | +/- Zoom | ,/. Pan | [/] Cross | b Panel | w Preset | q Quit");

var root = new DockLayout()
    .Top(accountHeader)
    .Content(workspaceContainer)
    .Bottom(footer);

using var cts = new CancellationTokenSource();
await using var app = new TerminalApp(root, options: new TerminalAppOptions
{
    HostKind = TerminalHostKind.Fullscreen,
    ExitGesture = new KeyGesture('q')
});

int orderAttemptSeq = 0;
bool modalOpen = false;

void PersistWorkspace() =>
    new PhaseCWorkspaceConfig(presetName, showBottom, mainSplit.Ratio, visibleCandles, selectedSymbolState.Value)
        .Save(opts.WorkspaceConfigPath);

void SelectSymbol(string sym)
{
    if (sym == selectedSymbolState.Value) return;
    selectedSymbolState.Value = sym;
    candles = service.GetCandles(sym, opts.CandleCount).ToList();
    sma20 = TechnicalIndicators.CalculateSma(candles, 20);
    rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
    viewEndOffset = 0;
    crosshairFromEnd = 0;
    chartVersionState.Value++;
    PersistWorkspace();
}

watchlistGrid.KeyDown((_, e) =>
{
    if (e.Key is TerminalKey.Up or TerminalKey.Down or TerminalKey.Enter)
    {
        app.Post(() =>
        {
            int row = watchlistGrid.SelectedRow;
            if (row >= 0 && row < visibleQuotes.Count)
                SelectSymbol(visibleQuotes[row].Symbol);
        });
    }
});

void CycleSort()
{
    var next = (WatchlistSortColumn)(((int)sortColumnState.Value + 1) % 4);
    if (next == WatchlistSortColumn.Symbol) sortAscState.Value = !sortAscState.Value;
    sortColumnState.Value = next;
    RebuildWatchlistDoc(preserveSelection: true);
}

void ToggleConnection()
{
    var next = accountState.Value.Connection switch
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
    string frozenSymbol = selectedSymbolState.Value;
    var q = quotesBySymbol.GetValueOrDefault(frozenSymbol);
    string clientOrderId = $"XA-{++orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";

    var sideSelect = new Select<OrderSide>().Items([OrderSide.Buy, OrderSide.Sell]);
    var typeSelect = new Select<OrderType>().Items([OrderType.Market, OrderType.Limit, OrderType.Stop]);
    var qtyBox = new TextBox("10");
    var priceBox = new TextBox((q?.LastPrice ?? 100.00m).ToString("F2"));
    var slBox = new TextBox("");
    var tpBox = new TextBox("");
    var stratBox = new TextBox("SwingPullback");
    var statusState = new State<string>("Enter exact decimal values.");
    bool submitting = false;

    Dialog? dlg = null;
    var submitBtn = new Button("Submit Order");
    submitBtn.Click((_, _) =>
    {
        if (submitting) return;
        var sideVal = sideSelect.Items[Math.Clamp(sideSelect.SelectedIndex, 0, sideSelect.Items.Count - 1)];
        var typeVal = typeSelect.Items[Math.Clamp(typeSelect.SelectedIndex, 0, typeSelect.Items.Count - 1)];
        var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
            clientOrderId, frozenSymbol, sideVal, typeVal,
            qtyBox.Text ?? "", priceBox.Text ?? "", slBox.Text ?? "", tpBox.Text ?? "", stratBox.Text ?? "");
        if (!ok || req is null)
        {
            statusState.Value = $"INVALID: {err}";
            return;
        }
        submitting = true;
        statusState.Value = "Submitting...";
        _ = Task.Run(async () =>
        {
            try
            {
                var res = await service.SubmitOrderAsync(req, cts.Token);
                app.Post(() =>
                {
                    statusState.Value = $"{res.Outcome}: {res.Message}";
                    if (res.Accepted) { modalOpen = false; dlg?.Close(); }
                    else submitting = false;
                });
            }
            catch (Exception ex)
            {
                app.Post(() => { statusState.Value = $"ERROR: {ex.Message}"; submitting = false; });
            }
        });
    });

    var cancelBtn = new Button("Cancel");
    cancelBtn.Click((_, _) => { modalOpen = false; dlg?.Close(); });

    dlg = new Dialog()
        .Title($"Order Ticket — {frozenSymbol} (Locked)")
        .Width(58)
        .IsModal(true)
        .Content(new VStack(
            new TextBlock($"Symbol: {frozenSymbol}"),
            new HStack(new TextBlock("Side: "), sideSelect, new TextBlock(" Type: "), typeSelect),
            new HStack(new TextBlock("Qty: "), qtyBox),
            new HStack(new TextBlock("Price: "), priceBox),
            new HStack(new TextBlock("SL: "), slBox, new TextBlock(" TP: "), tpBox),
            new HStack(new TextBlock("Strategy: "), stratBox),
            new TextBlock(() => statusState.Value),
            new HStack(submitBtn, cancelBtn).Spacing(2)
        ).Spacing(1));
    dlg.Show();
}

app.AddGlobalCommand(new Command { Id = "Order", LabelMarkup = "Order Ticket", Name = "Order Ticket", Gesture = new KeyGesture('o'), Execute = _ => OpenOrderDialog() });
app.AddGlobalCommand(new Command { Id = "Sort", LabelMarkup = "Cycle Sort", Name = "Cycle Sort", Gesture = new KeyGesture('s'), Execute = _ => CycleSort() });
app.AddGlobalCommand(new Command { Id = "Conn", LabelMarkup = "Toggle Connection", Name = "Toggle Connection", Gesture = new KeyGesture('c'), Execute = _ => ToggleConnection() });
app.AddGlobalCommand(new Command { Id = "ZoomIn", LabelMarkup = "Chart Zoom In", Name = "Chart Zoom In", Gesture = new KeyGesture('+'), Execute = _ => { visibleCandles = Math.Max(16, visibleCandles - 8); chartVersionState.Value++; PersistWorkspace(); } });
app.AddGlobalCommand(new Command { Id = "ZoomInEq", LabelMarkup = "Chart Zoom In (=)", Name = "Chart Zoom In (=)", Gesture = new KeyGesture('='), Execute = _ => { visibleCandles = Math.Max(16, visibleCandles - 8); chartVersionState.Value++; PersistWorkspace(); } });
app.AddGlobalCommand(new Command { Id = "ZoomOut", LabelMarkup = "Chart Zoom Out", Name = "Chart Zoom Out", Gesture = new KeyGesture('-'), Execute = _ => { visibleCandles = Math.Min(Math.Max(16, candles.Count), visibleCandles + 12); chartVersionState.Value++; PersistWorkspace(); } });
app.AddGlobalCommand(new Command { Id = "PanLeft", LabelMarkup = "Chart Pan Back", Name = "Chart Pan Back", Gesture = new KeyGesture(','), Execute = _ => { viewEndOffset = Math.Min(Math.Max(0, candles.Count - visibleCandles), viewEndOffset + 10); chartVersionState.Value++; } });
app.AddGlobalCommand(new Command { Id = "PanRight", LabelMarkup = "Chart Pan Forward", Name = "Chart Pan Forward", Gesture = new KeyGesture('.'), Execute = _ => { viewEndOffset = Math.Max(0, viewEndOffset - 10); chartVersionState.Value++; } });
app.AddGlobalCommand(new Command { Id = "CrossLeft", LabelMarkup = "Crosshair Left", Name = "Crosshair Left", Gesture = new KeyGesture('['), Execute = _ => { crosshairFromEnd = Math.Min(visibleCandles - 1, crosshairFromEnd + 2); chartVersionState.Value++; } });
app.AddGlobalCommand(new Command { Id = "CrossRight", LabelMarkup = "Crosshair Right", Name = "Crosshair Right", Gesture = new KeyGesture(']'), Execute = _ => { crosshairFromEnd = Math.Max(0, crosshairFromEnd - 2); chartVersionState.Value++; } });
app.AddGlobalCommand(new Command { Id = "ToggleBottom", LabelMarkup = "Toggle Bottom Panel", Name = "Toggle Bottom Panel", Gesture = new KeyGesture('b'), Execute = _ => { showBottom = !showBottom; workspaceContainer.Content(showBottom ? (Visual)mainSplit : topSplit); PersistWorkspace(); } });
app.AddGlobalCommand(new Command
{
    Id = "Preset",
    LabelMarkup = "Cycle Workspace Preset",
    Name = "Cycle Workspace Preset",
    Gesture = new KeyGesture('w'),
    Execute = _ =>
    {
        presetName = presetName switch { "Default" => "ChartFocus", "ChartFocus" => "ScriptFocus", _ => "Default" };
        if (presetName == "ChartFocus") { topSplit.Ratio(0.28); mainSplit.Ratio(0.75); }
        else if (presetName == "ScriptFocus") { topSplit.Ratio(0.35); mainSplit.Ratio(0.40); bottomTabs.SelectedIndex = 4; }
        else { topSplit.Ratio(0.38); mainSplit.Ratio(0.65); }
        PersistWorkspace();
    }
});
app.AddGlobalCommand(new Command { Id = "CloseModal", LabelMarkup = "Close Dialog", Name = "Close Dialog", Gesture = new KeyGesture(TerminalKey.Escape), Execute = _ => { if (modalOpen) modalOpen = false; } });

var palette = new CommandPalette();
app.AddGlobalCommand(new Command { Id = "Palette", LabelMarkup = "Command Palette", Name = "Command Palette", Gesture = new KeyGesture('p', TerminalModifiers.Ctrl), Execute = _ => palette.Show() });

service.StartStreaming(opts.UpdatesPerSecond);
var reader = service.Subscribe();
bool dirtyWatchlist = false, dirtyChart = false;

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
                        app.Post(() => accountState.Value = a.Account);
                        break;
                    case PositionsUpdatedEvent p:
                        app.Post(() => { positionsState.Value = p.Positions; SyncPositionsDoc(); });
                        break;
                    case OrdersUpdatedEvent o:
                        app.Post(() => { ordersState.Value = o.Orders; SyncOrdersDoc(); });
                        break;
                    case CandleTickEvent ct when ct.Symbol == selectedSymbolState.Value:
                        if (candles.Count > 0) candles[^1] = ct.Candle;
                        dirtyChart = true;
                        break;
                    case ActivityLoggedEvent act:
                        app.Post(() => activityLog.AppendLine($"[{act.Entry.TimestampUtc:HH:mm:ss}] [{act.Entry.Severity}] {act.Entry.Category}: {act.Entry.Message}"));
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
            await Task.Delay(50, cts.Token);
            tracker.SamplePeak();

            if (opts.AutoExitAfterDuration && (DateTimeOffset.UtcNow - start).TotalSeconds >= opts.DurationSeconds)
            {
                app.Post(() => cts.Cancel());
                break;
            }

            if (dirtyWatchlist || dirtyChart)
            {
                bool dw = dirtyWatchlist; dirtyWatchlist = false;
                bool dc = dirtyChart; dirtyChart = false;
                app.Post(() =>
                {
                    if (dw)
                    {
                        lock (quotesBySymbol)
                        {
                            if (string.IsNullOrWhiteSpace(filterState.Value) && sortColumnState.Value == WatchlistSortColumn.Symbol && sortAscState.Value)
                            {
                                foreach (var q in allQuotes)
                                    if (rowModels.TryGetValue(q.Symbol, out var rm)) rm.Update(q);
                            }
                            else RebuildWatchlistDoc(preserveSelection: true);
                        }
                    }
                    if (dc) chartVersionState.Value++;
                });
            }
        }
    }
    catch (OperationCanceledException) { }
});

await app.RunAsync(cts.Token);
cts.Cancel();
service.Unsubscribe(reader);
PersistWorkspace();
BenchmarkResultWriter.Save("PhaseC.XenoAtom", "3.12.0", opts, tracker);

sealed class QuoteRowModel
{
    private InstrumentQuote _q;
    public QuoteRowModel(InstrumentQuote q) => _q = q;
    public void Update(InstrumentQuote q) => _q = q;
    public string Symbol => _q.Symbol;
    public string LastText => _q.LastPrice?.ToString($"F{_q.PriceDecimals}") ?? (_q.IsStale ? "STALE" : "N/A");
    public string ChgText => _q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-";
    public string VolText => _q.Volume.ToString("N0");
    public string StatusText => _q.IsStale ? "STL" : (_q.LastPrice is null ? "MIS" : "OK");
}
