using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Hex1b;
using Hex1b.Data;
using Hex1b.Input;
using Hex1b.Widgets;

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
var historySource = new ListTableDataSource<TradeFill>(initial.TradeHistory, f => f.FillId);
var activities = initial.Activities.ToList();
var account = initial.Account;

string selectedSymbol = visibleQuotes.Count > 0 ? visibleQuotes[0].Symbol : "AAPL";
object? focusedWatchlistKey = selectedSymbol;
var candles = service.GetCandles(selectedSymbol, opts.CandleCount).ToList();
var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);

string filterText = "";
var sortColumn = WatchlistSortColumn.Symbol;
bool sortAsc = true;
bool showOrderModal = false;
bool showPaletteModal = false;
int orderAttemptSeq = 0;

// Frozen modal form state
string modalFrozenSymbol = selectedSymbol;
int modalSideIdx = 0;
int modalTypeIdx = 1;
string modalQty = "10";
string modalPrice = "100.00";
string modalSl = "";
string modalTp = "";
string modalStrategy = "SwingPullback";
string modalMessage = "Enter exact decimal values.";
bool modalSubmitting = false;
string modalClientOrderId = "";

using var cts = new CancellationTokenSource();
Hex1bApp? appRef = null;

void SelectSymbol(string sym)
{
    if (sym == selectedSymbol) return;
    selectedSymbol = sym;
    candles = service.GetCandles(sym, opts.CandleCount).ToList();
    sma20 = TechnicalIndicators.CalculateSma(candles, 20);
    rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
}

void RebuildWatchlist(bool preserveSelection = true)
{
    string? prev = preserveSelection ? selectedSymbol : null;
    lock (quotesBySymbol)
    {
        visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(allQuotes, filterText, sortColumn, sortAsc);
    }
    if (visibleQuotes.Count > 0)
    {
        int idx = TradingWorkspaceLogic.FindSelectedIndex(visibleQuotes, prev);
        if (idx >= 0)
        {
            selectedSymbol = visibleQuotes[idx].Symbol;
            focusedWatchlistKey = selectedSymbol;
        }
    }
}

void CycleSort()
{
    sortColumn = (WatchlistSortColumn)(((int)sortColumn + 1) % 4);
    if (sortColumn == WatchlistSortColumn.Symbol) sortAsc = !sortAsc;
    RebuildWatchlist(preserveSelection: true);
    appRef?.Invalidate();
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

void OpenOrderModal()
{
    if (showOrderModal || showPaletteModal) return;
    modalFrozenSymbol = selectedSymbol;
    var q = quotesBySymbol.GetValueOrDefault(modalFrozenSymbol);
    modalSideIdx = 0;
    modalTypeIdx = 1;
    modalQty = "10";
    modalPrice = (q?.LastPrice ?? 100.00m).ToString("F2");
    modalSl = "";
    modalTp = "";
    modalStrategy = "SwingPullback";
    modalMessage = "Enter exact decimal values.";
    modalSubmitting = false;
    modalClientOrderId = $"HX-{++orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";
    showOrderModal = true;
    appRef?.Invalidate();
}

Hex1bWidget BuildApp(RootContext ctx)
{
    long t0 = tracker.BeginFrame();
    string mode = account.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
    string conn = account.Connection.ToString().ToUpperInvariant();
    string headerLine = $" Trading Studio (Hex1b 0.176) | Eq: {account.Equity:C2} | BP: {account.BuyingPower:C2} | Open P&L: {account.UnrealizedPnL:+0.00;-0.00;0.00} | [{mode}] [{conn}] | Sort:{sortColumn}{(sortAsc ? "▲" : "▼")}";

    var pos = positions.FirstOrDefault(p => p.Symbol == selectedSymbol);
    int vis = Math.Min(48, candles.Count);
    int start = Math.Max(0, candles.Count - vis);
    var chartSnap = ChartViewportEngine.ComputeViewport(
        selectedSymbol, candles, sma20, rsi14, start, vis,
        crosshairOffset: vis - 1,
        entryPrice: pos?.EntryPrice,
        stopLossPrice: pos?.StopLossPrice,
        takeProfitPrice: pos?.TakeProfitPrice);

    var chartLines = ChartViewportEngine.RenderUnicodeCandlestickLines(chartSnap, 66, 14);

    Hex1bWidget mainLayout = ctx.VStack(v =>
    [
        v.Text(headerLine),
        v.HSplitter(
            left =>
            [
                left.Text($"Watchlist ({visibleQuotes.Count}/{allQuotes.Count})"),
                left.TextBox(filterText).OnTextChanged(e =>
                {
                    filterText = e.NewText ?? "";
                    RebuildWatchlist(preserveSelection: true);
                    appRef?.Invalidate();
                }),
                left.Table((IReadOnlyList<InstrumentQuote>)visibleQuotes)
                    .RowKey(q => q.Symbol)
                    .Focus(focusedWatchlistKey)
                    .OnFocusChanged(k =>
                    {
                        focusedWatchlistKey = k;
                        if (k is string sym) SelectSymbol(sym);
                    })
                    .Header(h => [h.Cell("Sym"), h.Cell("Last"), h.Cell("Chg%"), h.Cell("Vol"), h.Cell("St")])
                    .Row((r, q, _) =>
                    [
                        r.Cell(q.Symbol),
                        r.Cell(q.LastPrice?.ToString($"F{q.PriceDecimals}") ?? (q.IsStale ? "STALE" : "N/A")),
                        r.Cell(q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-"),
                        r.Cell(q.Volume.ToString("N0")),
                        r.Cell(q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK"))
                    ])
                    .Compact()
                    .FillHeight()
            ],
            right =>
            [
                right.Text($"Chart — {selectedSymbol} (SMA20 + Vol)"),
                right.VStack(cv => chartLines.Select(line => (Hex1bWidget)cv.Text(line)).ToArray()).Fill()
            ],
            leftWidth: 46
        ).FillHeight(),
        ctx.TabPanel(tp =>
        [
            tp.Tab("Positions", t => [t.Table((IReadOnlyList<Position>)positions)
                .RowKey(p => p.PositionId)
                .Header(h => [h.Cell("Symbol"), h.Cell("Side"), h.Cell("Qty"), h.Cell("Entry"), h.Cell("Last"), h.Cell("Unrl P&L")])
                .Row((r, p, _) => [r.Cell(p.Symbol), r.Cell(p.Side.ToString()), r.Cell(p.Quantity.ToString("G")), r.Cell(p.EntryPrice.ToString("F2")), r.Cell(p.CurrentPrice.ToString("F2")), r.Cell(p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"))])
                .Compact()]),
            tp.Tab("Orders", t => [t.Table((IReadOnlyList<OrderRecord>)orders)
                .RowKey(o => o.OrderId)
                .Header(h => [h.Cell("OrderId"), h.Cell("Sym"), h.Cell("Side"), h.Cell("Type"), h.Cell("Qty"), h.Cell("Status"), h.Cell("Strategy")])
                .Row((r, o, _) => [r.Cell(o.OrderId), r.Cell(o.Symbol), r.Cell(o.Side.ToString()), r.Cell(o.Type.ToString()), r.Cell(o.Quantity.ToString("G")), r.Cell(o.Status.ToString()), r.Cell(o.StrategyName)])
                .Compact()]),
            tp.Tab($"History ({initial.TradeHistory.Length})", t => [t.Table(historySource)
                .RowKey(h => h.FillId)
                .Header(h => [h.Cell("FillId"), h.Cell("Sym"), h.Cell("Side"), h.Cell("Qty"), h.Cell("Price"), h.Cell("Realized")])
                .Row((r, f, _) => [r.Cell(f.FillId), r.Cell(f.Symbol), r.Cell(f.Side.ToString()), r.Cell(f.Quantity.ToString("G")), r.Cell(f.FillPrice.ToString("F2")), r.Cell(f.RealizedPnL.ToString("+0.00;-0.00;0.00"))])
                .Compact()]),
            tp.Tab("Activity", t => [t.VStack(av => activities.Take(10)
                .Select(a => (Hex1bWidget)av.Text($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}"))
                .ToArray())])
        ]).FixedHeight(10),
        v.Text("Tab Focus | o Order | Ctrl+P Commands | s Sort | c Conn | q Quit")
    ]);

    Hex1bWidget rootWidget;
    if (showOrderModal)
    {
        rootWidget = ctx.ZStack(z =>
        [
            mainLayout,
            z.Backdrop(z.Center(z.Border(b =>
            [
                b.Text($"Order Ticket — {modalFrozenSymbol} (Locked)"),
                b.HStack(h =>
                [
                    h.Text("Side: "),
                    h.Picker(["Buy", "Sell"], modalSideIdx).OnSelectionChanged(e => modalSideIdx = e.SelectedIndex),
                    h.Text("  Type: "),
                    h.Picker(["Market", "Limit", "Stop"], modalTypeIdx).OnSelectionChanged(e => modalTypeIdx = e.SelectedIndex)
                ]),
                b.HStack(h => [h.Text("Qty:      "), h.TextBox(modalQty).OnTextChanged(e => modalQty = e.NewText ?? "")]),
                b.HStack(h => [h.Text("Price:    "), h.TextBox(modalPrice).OnTextChanged(e => modalPrice = e.NewText ?? "")]),
                b.HStack(h => [h.Text("StopLoss: "), h.TextBox(modalSl).OnTextChanged(e => modalSl = e.NewText ?? "")]),
                b.HStack(h => [h.Text("TakeProf: "), h.TextBox(modalTp).OnTextChanged(e => modalTp = e.NewText ?? "")]),
                b.HStack(h => [h.Text("Strategy: "), h.TextBox(modalStrategy).OnTextChanged(e => modalStrategy = e.NewText ?? "")]),
                b.Text(modalMessage),
                b.HStack(h =>
                [
                    h.Button("Submit Order").OnClick(ev =>
                    {
                        if (modalSubmitting) return;
                        var side = modalSideIdx == 0 ? OrderSide.Buy : OrderSide.Sell;
                        var oType = (OrderType)Math.Clamp(modalTypeIdx, 0, 2);
                        var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
                            modalClientOrderId, modalFrozenSymbol, side, oType,
                            modalQty, modalPrice, modalSl, modalTp, modalStrategy);
                        if (!ok || req is null)
                        {
                            modalMessage = $"INVALID: {err}";
                            appRef?.Invalidate();
                            return;
                        }
                        modalSubmitting = true;
                        modalMessage = "Submitting...";
                        appRef?.Invalidate();
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var res = await service.SubmitOrderAsync(req, cts.Token);
                                modalMessage = $"{res.Outcome}: {res.Message}";
                                if (res.Accepted) showOrderModal = false;
                                else modalSubmitting = false;
                                appRef?.Invalidate();
                            }
                            catch (Exception ex)
                            {
                                modalMessage = $"ERROR: {ex.Message}";
                                modalSubmitting = false;
                                appRef?.Invalidate();
                            }
                        });
                    }),
                    h.Button("Cancel").OnClick(_ => { showOrderModal = false; appRef?.Invalidate(); })
                ])
            ]).FixedWidth(58)))
        ]);
    }
    else if (showPaletteModal)
    {
        rootWidget = ctx.ZStack(z =>
        [
            mainLayout,
            z.Backdrop(z.Center(z.Border(b =>
            [
                b.Text("Command Palette (Ctrl+P)"),
                b.Button("Open Order Ticket").OnClick(_ => { showPaletteModal = false; OpenOrderModal(); }),
                b.Button("Toggle Connection").OnClick(_ => { showPaletteModal = false; ToggleConnection(); }),
                b.Button("Cycle Watchlist Sort").OnClick(_ => { showPaletteModal = false; CycleSort(); }),
                b.Button("Toggle Slow Broker").OnClick(_ => { showPaletteModal = false; service.ForceSlowOrderResponse = !service.ForceSlowOrderResponse; }),
                b.Button("Force Unknown Order Outcome").OnClick(_ => { showPaletteModal = false; service.ForceUnknownNextOrderOutcome = true; }),
                b.Button("Close").OnClick(_ => { showPaletteModal = false; appRef?.Invalidate(); })
            ]).FixedWidth(50)))
        ]);
    }
    else
    {
        rootWidget = mainLayout;
    }

    var bound = rootWidget.InputBindings(b =>
    {
        b.Key(Hex1bKey.P).Ctrl().Global().Action(_ =>
        {
            if (!showOrderModal) { showPaletteModal = !showPaletteModal; appRef?.Invalidate(); }
        }, "Commands");
        b.Key(Hex1bKey.Escape).Global().Action(_ =>
        {
            if (showOrderModal) { showOrderModal = false; appRef?.Invalidate(); }
            else if (showPaletteModal) { showPaletteModal = false; appRef?.Invalidate(); }
        }, "Close Modal");
        b.Key(Hex1bKey.O).Global().Action(_ => OpenOrderModal(), "Order");
        b.Key(Hex1bKey.S).Global().Action(_ => { if (!showOrderModal && !showPaletteModal) CycleSort(); }, "Sort");
        b.Key(Hex1bKey.C).Global().Action(_ => { if (!showOrderModal && !showPaletteModal) ToggleConnection(); }, "Connection");
        b.Key(Hex1bKey.Q).Global().Action(e =>
        {
            if (!showOrderModal && !showPaletteModal)
            {
                cts.Cancel();
                e.RequestStop();
            }
        }, "Quit");
    });

    tracker.EndFrame(t0);
    return bound;
}

await using var terminal = Hex1bTerminal.CreateBuilder()
    .WithHex1bApp(o => { o.FrameRateLimitMs = 33; }, app =>
    {
        appRef = app;
        return BuildApp;
    })
    .Build();

service.StartStreaming(opts.UpdatesPerSecond);
var reader = service.Subscribe();
bool dirty = false;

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
                            if (string.IsNullOrWhiteSpace(filterText) && sortColumn == WatchlistSortColumn.Symbol && sortAsc)
                                visibleQuotes = [.. allQuotes];
                        }
                        dirty = true;
                        break;
                    case AccountUpdatedEvent a:
                        account = a.Account;
                        dirty = true;
                        break;
                    case PositionsUpdatedEvent p:
                        positions = p.Positions.ToList();
                        dirty = true;
                        break;
                    case OrdersUpdatedEvent o:
                        orders = o.Orders.ToList();
                        dirty = true;
                        break;
                    case CandleTickEvent ctEv when ctEv.Symbol == selectedSymbol:
                        if (candles.Count > 0) candles[^1] = ctEv.Candle;
                        dirty = true;
                        break;
                    case ActivityLoggedEvent act:
                        activities.Insert(0, act.Entry);
                        if (activities.Count > 200) activities.RemoveAt(activities.Count - 1);
                        dirty = true;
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
                cts.Cancel();
                appRef?.RequestStop();
                break;
            }

            if (dirty)
            {
                dirty = false;
                if (!string.IsNullOrWhiteSpace(filterText) || sortColumn != WatchlistSortColumn.Symbol || !sortAsc)
                    RebuildWatchlist(preserveSelection: true);
                appRef?.Invalidate();
            }
        }
    }
    catch (OperationCanceledException) { }
});

await terminal.RunAsync(cts.Token);
cts.Cancel();
service.Unsubscribe(reader);
BenchmarkResultWriter.Save("Hex1b", "0.176.0", opts, tracker);

sealed class ListTableDataSource<T>(IReadOnlyList<T> items, Func<T, object> keySelector) : ITableDataSource<T>
{
    public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged { add { } remove { } }
    public ValueTask<int> GetItemCountAsync(CancellationToken cancellationToken) => ValueTask.FromResult(items.Count);
    public ValueTask<IReadOnlyList<T>> GetItemsAsync(int startIndex, int count, CancellationToken cancellationToken)
    {
        if (startIndex >= items.Count || count <= 0) return ValueTask.FromResult<IReadOnlyList<T>>([]);
        int take = Math.Min(count, items.Count - startIndex);
        var slice = new List<T>(take);
        for (int i = 0; i < take; i++) slice.Add(items[startIndex + i]);
        return ValueTask.FromResult<IReadOnlyList<T>>(slice);
    }
    public ValueTask<int?> GetIndexForKeyAsync(object? key, CancellationToken cancellationToken)
    {
        for (int i = 0; i < items.Count; i++)
            if (Equals(keySelector(items[i]), key)) return ValueTask.FromResult<int?>(i);
        return ValueTask.FromResult<int?>(null);
    }
}
