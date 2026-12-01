using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Common.State;
using Benchmarks.Instrumentation;
using Benchmarks.Workloads;
using Hex1b;
using Hex1b.Data;
using Hex1b.Diagnostics;
using Hex1b.Documents;
using Hex1b.Input;
using Hex1b.Theming;
using Hex1b.Widgets;

namespace V2.Hex1b;

public sealed class Hex1bTradingSession : IDisposable
{
    public const string PackageVersion = "0.176.0";

    private readonly BenchmarkRunOptions _opts;
    private readonly SimulatedTradingService _service;
    private readonly BenchmarkSessionTracker _tracker;
    private readonly Dictionary<string, int> _quoteIndexBySymbol = new(StringComparer.Ordinal);
    private readonly List<InstrumentQuote> _allQuotes;
    private readonly Dictionary<string, CandleSeriesManager> _candleManagers = new(StringComparer.Ordinal);
    private readonly IndexedTableDataSource<InstrumentQuote> _watchlistSource;
    private readonly IndexedTableDataSource<TradeFill> _historySource;
    private readonly Hex1bDocument _fsharpDoc;
    private readonly EditorState _editorState;
    private readonly Hex1bMetrics _metrics;
    private readonly MeterListener _meterListener;

    private List<InstrumentQuote> _visibleQuotes;
    private List<Position> _positions;
    private List<OrderRecord> _orders;
    private List<ActivityEntry> _activities;
    private AccountSummary _account;
    private CandleSeriesManager _activeCandles;

    private string _selectedSymbol;
    private object? _focusedWatchlistKey;
    private int _visibleCandles;
    private int _viewEndOffset;
    private int _crosshairFromEnd;
    private bool _showBottom;
    private string _presetName;
    private bool _scriptTabSelected;
    private string _filterText = "";
    private WatchlistSortColumn _sortColumn = WatchlistSortColumn.Symbol;
    private bool _sortAsc = true;
    private bool _showOrderModal;
    private bool _showPaletteModal;
    private int _orderAttemptSeq;
    private bool _meaningfulRendered;
    private bool _steadyStarted;
    private bool _initialFocusRequested;
    private DualChannelSubscription? _sub;
    private CancellationTokenSource? _activeOrderCts;

    private string _modalFrozenSymbol = "";
    private int _modalSideIdx;
    private int _modalTypeIdx = 1;
    private string _modalQty = "10";
    private string _modalPrice = "100.00";
    private string _modalSl = "";
    private string _modalTp = "";
    private string _modalStrategy = "SwingPullback";
    private string _modalMessage = "";
    private bool _modalSubmitting;
    private string _modalClientOrderId = "";

    public Hex1bTradingSession(
        BenchmarkRunOptions opts,
        SimulatedTradingService service,
        BenchmarkSessionTracker tracker)
    {
        _opts = opts;
        _service = service;
        _tracker = tracker;
        _steadyStarted = opts.WarmupSeconds <= 0;

        var wsConfig = PhaseCWorkspaceConfig.LoadOrDefault(opts.WorkspaceConfigPath);
        var initial = service.GetSnapshot();

        _allQuotes = [.. initial.Watchlist];
        for (int i = 0; i < _allQuotes.Count; i++)
            _quoteIndexBySymbol[_allQuotes[i].Symbol] = i;

        _visibleQuotes = _allQuotes; // Unsorted/unfiltered shares backing list with O(1) index map
        _positions = [.. initial.Positions];
        _orders = [.. initial.Orders];
        _activities = [.. initial.Activities];
        _account = initial.Account;

        _selectedSymbol = _quoteIndexBySymbol.ContainsKey(wsConfig.SelectedSymbol)
            ? wsConfig.SelectedSymbol
            : (_allQuotes.Count > 0 ? _allQuotes[0].Symbol : "AAPL");
        _focusedWatchlistKey = _selectedSymbol;

        _activeCandles = GetOrCreateCandleManager(_selectedSymbol);
        _visibleCandles = Math.Clamp(wsConfig.VisibleCandles, 16, Math.Max(16, _activeCandles.Count));
        _showBottom = wsConfig.ShowBottomPanel;
        _presetName = wsConfig.Preset;
        _scriptTabSelected = string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase);

        _watchlistSource = new IndexedTableDataSource<InstrumentQuote>(_visibleQuotes, q => q.Symbol);
        _historySource = new IndexedTableDataSource<TradeFill>(initial.TradeHistory, f => f.FillId);

        _fsharpDoc = new Hex1bDocument(FSharpIndicatorGenerator.GenerateScript(opts.EditorLines));
        _editorState = new EditorState(_fsharpDoc);

        _metrics = new Hex1bMetrics();
        _meterListener = new MeterListener();
        _meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter == _metrics.Meter &&
                string.Equals(instrument.Name, "hex1b.frame.duration", StringComparison.OrdinalIgnoreCase))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _meterListener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
        {
            double ms = string.Equals(instrument.Unit, "s", StringComparison.OrdinalIgnoreCase)
                ? measurement * 1000.0
                : measurement;
            _tracker.RecordExternalFrameMs(ms);
        });
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            double ms = string.Equals(instrument.Unit, "s", StringComparison.OrdinalIgnoreCase)
                ? measurement * 1000.0
                : measurement;
            _tracker.RecordExternalFrameMs(ms);
        });
        _meterListener.Start();
    }

    public Hex1bApp? App { get; set; }
    public Action? RequestShutdown { get; set; }
    public Hex1bMetrics Metrics => _metrics;
    public string SelectedSymbol => _selectedSymbol;
    public IReadOnlyList<OhlcvCandle> ActiveCandles => _activeCandles.Candles;
    public IReadOnlyList<decimal?> ActiveSma20 => _activeCandles.Sma20;
    public IReadOnlyList<decimal?> ActiveRsi14 => _activeCandles.Rsi14;
    public IReadOnlyList<InstrumentQuote> VisibleQuotes => _visibleQuotes;
    public bool IsOrderModalOpen => _showOrderModal;
    public WatchlistSortColumn SortColumn => _sortColumn;
    public string FilterText => _filterText;
    public EditorState FSharpEditorState => _editorState;

    private CandleSeriesManager GetOrCreateCandleManager(string symbol)
    {
        if (!_candleManagers.TryGetValue(symbol, out var mgr))
        {
            mgr = new CandleSeriesManager(_service.GetCandles(symbol, _opts.CandleCount));
            _candleManagers[symbol] = mgr;
        }
        return mgr;
    }

    public void PersistWorkspace() =>
        new PhaseCWorkspaceConfig(_presetName, _showBottom, 0.65, _visibleCandles, _selectedSymbol)
            .Save(_opts.WorkspaceConfigPath);

    public void SelectSymbol(string sym, bool persist = true)
    {
        if (sym == _selectedSymbol) return;
        _selectedSymbol = sym;
        _activeCandles = GetOrCreateCandleManager(sym);
        _viewEndOffset = 0;
        _crosshairFromEnd = 0;
        if (persist) PersistWorkspace();
        App?.Invalidate();
    }

    public void RebuildWatchlist(bool preserveSelection = true)
    {
        string? prev = preserveSelection ? _selectedSymbol : null;
        bool isDefaultOrder = string.IsNullOrWhiteSpace(_filterText)
            && _sortColumn == WatchlistSortColumn.Symbol
            && _sortAsc;

        _visibleQuotes = isDefaultOrder
            ? _allQuotes
            : TradingWorkspaceLogic.FilterAndSortWatchlist(_allQuotes, _filterText, _sortColumn, _sortAsc);

        _watchlistSource.ResetItems(_visibleQuotes);

        if (_visibleQuotes.Count > 0)
        {
            int idx = TradingWorkspaceLogic.FindSelectedIndex(_visibleQuotes, prev);
            if (idx >= 0)
            {
                _selectedSymbol = _visibleQuotes[idx].Symbol;
                _focusedWatchlistKey = _selectedSymbol;
                _activeCandles = GetOrCreateCandleManager(_selectedSymbol);
            }
        }
    }

    public void CycleSort()
    {
        _sortColumn = (WatchlistSortColumn)(((int)_sortColumn + 1) % 4);
        if (_sortColumn == WatchlistSortColumn.Symbol) _sortAsc = !_sortAsc;
        RebuildWatchlist(preserveSelection: true);
        App?.Invalidate();
    }

    public void ToggleConnection()
    {
        var next = _account.Connection switch
        {
            ConnectionStatus.Connected => ConnectionStatus.Stale,
            ConnectionStatus.Stale => ConnectionStatus.Disconnected,
            _ => ConnectionStatus.Connected
        };
        _service.SetConnectionStatus(next, $"Connection switched to {next} via hotkey.");
    }

    public void OpenOrderModal()
    {
        if (_showOrderModal || _showPaletteModal) return;
        _modalFrozenSymbol = _selectedSymbol;
        var q = _quoteIndexBySymbol.TryGetValue(_modalFrozenSymbol, out int qIdx) ? _allQuotes[qIdx] : null;
        _modalSideIdx = 0;
        _modalTypeIdx = 1;
        _modalQty = "10";
        _modalPrice = (q?.LastPrice ?? 100.00m).ToString("F2");
        _modalSl = "";
        _modalTp = "";
        _modalStrategy = "SwingPullback";
        _modalMessage = "Enter exact decimal values.";
        _modalSubmitting = false;
        _modalClientOrderId = $"HX-{++_orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";
        _showOrderModal = true;
        App?.Invalidate();
    }

    private void DrainPendingEventsOnUiThread()
    {
        var sub = _sub;
        if (sub is null) return;

        bool hasQuotes = sub.QuoteReader.TryPeek(out _);
        bool hasControls = sub.ControlReader.TryPeek(out _);
        if (!hasQuotes && !hasControls) return;

        long tApply = Stopwatch.GetTimestamp();
        try
        {
            Dictionary<string, InstrumentQuote>? latestQuotes = null;
            int batches = 0;
            int updates = 0;
            while (sub.QuoteReader.TryRead(out var qBatch))
            {
                batches++;
                updates += qBatch.UpdatedQuotes.Count;
                latestQuotes ??= new Dictionary<string, InstrumentQuote>(StringComparer.Ordinal);
                foreach (var q in qBatch.UpdatedQuotes)
                    latestQuotes[q.Symbol] = q;
            }

            if (batches > 0 || updates > 0)
            {
                _tracker.RecordConsumedQuoteBatchesAndUpdates(batches, updates);
            }

            if (latestQuotes is not null)
            {
                bool isDefaultOrder = string.IsNullOrWhiteSpace(_filterText)
                    && _sortColumn == WatchlistSortColumn.Symbol
                    && _sortAsc;

                foreach (var q in latestQuotes.Values)
                {
                    if (_quoteIndexBySymbol.TryGetValue(q.Symbol, out int idx))
                    {
                        _allQuotes[idx] = q;
                    }
                }

                if (!isDefaultOrder)
                {
                    RebuildWatchlist(preserveSelection: true);
                }
            }

            while (sub.ControlReader.TryRead(out var ev))
            {
                _tracker.RecordConsumedControlEvent();
                ApplyControlOnUiThread(ev);
            }
        }
        finally
        {
            _tracker.RecordEventApply(tApply);
        }
    }

    public void ApplyControlOnUiThread(SimulationEvent ev)
    {
        switch (ev)
        {
            case AccountUpdatedEvent a:
                _account = a.Account;
                break;
            case PositionsUpdatedEvent p:
                _positions = [.. p.Positions];
                break;
            case OrdersUpdatedEvent o:
                _orders = [.. o.Orders];
                break;
            case CandleTickEvent ctEv:
                var mgr = GetOrCreateCandleManager(ctEv.Symbol);
                mgr.ApplyTick(ctEv.Candle, ctEv.IsNewCandle);
                break;
            case ConnectionChangedEvent connEv:
                _account = _account with { Connection = connEv.Status };
                break;
            case ActivityLoggedEvent act:
                _activities.Insert(0, act.Entry);
                if (_activities.Count > 200) _activities.RemoveAt(_activities.Count - 1);
                break;
        }
    }

    public Hex1bWidget BuildApp(RootContext ctx)
    {
        // TUI-06: Single-threaded UI state mutation before building widget tree
        DrainPendingEventsOnUiThread();

        if (!_initialFocusRequested && App is not null)
        {
            _initialFocusRequested = true;
            if (_scriptTabSelected)
                App.RequestFocus(n => n.GetType().Name.Contains("Editor", StringComparison.Ordinal));
            else
                App.RequestFocus(n => n is global::Hex1b.Nodes.TableNode<InstrumentQuote>);
        }

        string mode = _account.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
        string conn = _account.Connection.ToString().ToUpperInvariant();
        string headerLine = $" Trading Studio (V2 Hex1b 0.176) | Eq: {_account.Equity:C2} | BP: {_account.BuyingPower:C2} | P&L: {_account.UnrealizedPnL:+0.00;-0.00;0.00} | [{mode}] [{conn}] | [{_presetName}]";

        var candles = _activeCandles.Candles;
        var pos = _positions.FirstOrDefault(p => p.Symbol == _selectedSymbol);
        int vis = Math.Clamp(_visibleCandles, 12, Math.Max(12, candles.Count));
        int start = Math.Clamp(candles.Count - vis - _viewEndOffset, 0, Math.Max(0, candles.Count - vis));
        int crossOffset = Math.Clamp(vis - 1 - _crosshairFromEnd, 0, Math.Max(0, vis - 1));
        var chartSnap = ChartViewportEngine.ComputeViewport(
            _selectedSymbol, candles, _activeCandles.Sma20, _activeCandles.Rsi14, start, vis,
            crosshairOffset: crossOffset,
            entryPrice: pos?.EntryPrice,
            stopLossPrice: pos?.StopLossPrice,
            takeProfitPrice: pos?.TakeProfitPrice);

        int leftWidth = _presetName == "ChartFocus" ? 34 : 44;
        int bottomHeight = _presetName == "ChartFocus" ? 7 : (_presetName == "ScriptFocus" ? 15 : 10);

        var topArea = ctx.HSplitter(
            left =>
            [
                left.Text($"Watchlist ({_visibleQuotes.Count}/{_allQuotes.Count}) Sort:{_sortColumn}{(_sortAsc ? "▲" : "▼")}"),
                left.TextBox(_filterText).OnTextChanged(e =>
                {
                    _filterText = e.NewText ?? "";
                    RebuildWatchlist(preserveSelection: true);
                    App?.Invalidate();
                }),
                left.Table(_watchlistSource)
                    .RowKey(q => q.Symbol)
                    .Focus(_focusedWatchlistKey)
                    .OnFocusChanged(k =>
                    {
                        _focusedWatchlistKey = k;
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
                right.Text($"Chart — {_selectedSymbol} ({candles.Count:N0} bars | SMA20+Vol+RSI14 | +/- Zoom ,/. Pan)"),
                right.Surface(s =>
                [
                    s.Layer(surf =>
                    {
                        long tChart = Stopwatch.GetTimestamp();
                        try
                        {
                            int sw = surf.Width;
                            int sh = surf.Height;
                            if (sw < 16 || sh < 10)
                            {
                                if (sw >= 6 && sh >= 1) surf.WriteText(0, 0, "Narrow", Hex1bColor.FromRgb(160, 174, 194));
                                return;
                            }
                            var grid = ChartViewportEngine.RenderColorMultiPanelChart(chartSnap, sw, sh);
                            for (int r = 0; r < sh; r++)
                                for (int c = 0; c < sw; c++)
                                {
                                    var cell = grid[r, c];
                                    if (cell.Glyph != ' ')
                                        surf.WriteChar(c, r, cell.Glyph, Hex1bColor.FromRgb(cell.R, cell.G, cell.B));
                                }
                        }
                        finally
                        {
                            _tracker.RecordChartDraw(tChart);
                            if (!_meaningfulRendered)
                            {
                                _meaningfulRendered = true;
                                _tracker.MarkMeaningfulScreenRendered();
                            }
                        }
                    })
                ]).Fill()
            ],
            leftWidth: leftWidth
        ).FillHeight();

        List<Hex1bWidget> bodyWidgets = [ctx.Text(headerLine), topArea];
        if (_showBottom)
        {
            bodyWidgets.Add(ctx.TabPanel(tp =>
            [
                tp.Tab("Positions", t => [t.Table((IReadOnlyList<Position>)_positions)
                    .RowKey(p => p.PositionId)
                    .Header(h => [h.Cell("Symbol"), h.Cell("Side"), h.Cell("Qty"), h.Cell("Entry"), h.Cell("Last"), h.Cell("Unrl P&L")])
                    .Row((r, p, _) => [r.Cell(p.Symbol), r.Cell(p.Side.ToString()), r.Cell(p.Quantity.ToString("G")), r.Cell(p.EntryPrice.ToString("F2")), r.Cell(p.CurrentPrice.ToString("F2")), r.Cell(p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"))])
                    .Compact()]),
                tp.Tab("Orders", t => [t.Table((IReadOnlyList<OrderRecord>)_orders)
                    .RowKey(o => o.OrderId)
                    .Header(h => [h.Cell("OrderId"), h.Cell("Sym"), h.Cell("Side"), h.Cell("Type"), h.Cell("Qty"), h.Cell("Status"), h.Cell("Strategy")])
                    .Row((r, o, _) => [r.Cell(o.OrderId), r.Cell(o.Symbol), r.Cell(o.Side.ToString()), r.Cell(o.Type.ToString()), r.Cell(o.Quantity.ToString("G")), r.Cell(o.Status.ToString()), r.Cell(o.StrategyName)])
                    .Compact()]),
                tp.Tab($"History ({_historySource.Count})", t => [t.Table(_historySource)
                    .RowKey(h => h.FillId)
                    .Header(h => [h.Cell("FillId"), h.Cell("Sym"), h.Cell("Side"), h.Cell("Qty"), h.Cell("Price"), h.Cell("Realized")])
                    .Row((r, f, _) => [r.Cell(f.FillId), r.Cell(f.Symbol), r.Cell(f.Side.ToString()), r.Cell(f.Quantity.ToString("G")), r.Cell(f.FillPrice.ToString("F2")), r.Cell(f.RealizedPnL.ToString("+0.00;-0.00;0.00"))])
                    .Compact()]),
                tp.Tab("Activity", t => [t.VStack(av => _activities.Take(10)
                    .Select(a => (Hex1bWidget)av.Text($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}"))
                    .ToArray())]),
                tp.Tab($"F# Script ({_opts.EditorLines}L)", t => [t.Editor(_editorState).LineNumbers(true).Fill()])
                    .Selected(_scriptTabSelected)
            ]).FixedHeight(bottomHeight));
        }
        bodyWidgets.Add(ctx.Text("o Order | Ctrl+P Cmd | +/- Zoom | ,/. Pan | [/] Cross | b Panel | w Preset | q Quit"));

        Hex1bWidget mainLayout = ctx.VStack(_ => [.. bodyWidgets]);

        Hex1bWidget rootWidget;
        if (_showOrderModal)
        {
            rootWidget = ctx.ZStack(z =>
            [
                mainLayout,
                z.Backdrop(z.Center(z.Border(b =>
                [
                    b.Text($"Order Ticket — {_modalFrozenSymbol} (Locked)"),
                    b.HStack(h =>
                    [
                        h.Text("Side: "),
                        h.Picker(["Buy", "Sell"], _modalSideIdx).OnSelectionChanged(e => _modalSideIdx = e.SelectedIndex),
                        h.Text("  Type: "),
                        h.Picker(["Market", "Limit", "Stop"], _modalTypeIdx).OnSelectionChanged(e => _modalTypeIdx = e.SelectedIndex)
                    ]),
                    b.HStack(h => [h.Text("Qty:      "), h.TextBox(_modalQty).OnTextChanged(e => _modalQty = e.NewText ?? "")]),
                    b.HStack(h => [h.Text("Price:    "), h.TextBox(_modalPrice).OnTextChanged(e => _modalPrice = e.NewText ?? "")]),
                    b.HStack(h => [h.Text("StopLoss: "), h.TextBox(_modalSl).OnTextChanged(e => _modalSl = e.NewText ?? "")]),
                    b.HStack(h => [h.Text("TakeProf: "), h.TextBox(_modalTp).OnTextChanged(e => _modalTp = e.NewText ?? "")]),
                    b.HStack(h => [h.Text("Strategy: "), h.TextBox(_modalStrategy).OnTextChanged(e => _modalStrategy = e.NewText ?? "")]),
                    b.Text(_modalMessage),
                    b.HStack(h =>
                    [
                        h.Button("Submit Order").OnClick(ev =>
                        {
                            if (_modalSubmitting) return;
                            var side = _modalSideIdx == 0 ? OrderSide.Buy : OrderSide.Sell;
                            var oType = (OrderType)Math.Clamp(_modalTypeIdx, 0, 2);
                            var (ok, req, err) = TradingWorkspaceLogic.ValidateOrderForm(
                                _modalClientOrderId, _modalFrozenSymbol, side, oType,
                                _modalQty, _modalPrice, _modalSl, _modalTp, _modalStrategy);
                            if (!ok || req is null)
                            {
                                _modalMessage = $"INVALID: {err}";
                                App?.Invalidate();
                                return;
                            }
                            _modalSubmitting = true;
                            _modalMessage = "Submitting...";
                            _activeOrderCts?.Cancel();
                            _activeOrderCts?.Dispose();
                            var orderCts = new CancellationTokenSource();
                            _activeOrderCts = orderCts;
                            App?.Invalidate();
                            _ = Task.Run(async () =>
                            {
                                try
                                {
                                    var res = await _service.SubmitOrderAsync(req, orderCts.Token);
                                    if (orderCts.IsCancellationRequested) return;
                                    _modalMessage = $"{res.Outcome}: {res.Message}";
                                    if (res.Accepted) _showOrderModal = false;
                                    else _modalSubmitting = false;
                                    App?.Invalidate();
                                }
                                catch (OperationCanceledException) { }
                                catch (Exception ex)
                                {
                                    if (!orderCts.IsCancellationRequested)
                                    {
                                        _modalMessage = $"ERROR: {ex.Message}";
                                        _modalSubmitting = false;
                                        App?.Invalidate();
                                    }
                                }
                            });
                        }),
                        h.Button("Cancel").OnClick(_ =>
                        {
                            _activeOrderCts?.Cancel();
                            _showOrderModal = false;
                            App?.Invalidate();
                        })
                    ])
                ]).FixedWidth(58)))
            ]);
        }
        else if (_showPaletteModal)
        {
            rootWidget = ctx.ZStack(z =>
            [
                mainLayout,
                z.Backdrop(z.Center(z.Border(b =>
                [
                    b.Text("Command Palette (Ctrl+P)"),
                    b.Button("Open Order Ticket").OnClick(_ => { _showPaletteModal = false; OpenOrderModal(); }),
                    b.Button("Toggle Connection").OnClick(_ => { _showPaletteModal = false; ToggleConnection(); }),
                    b.Button("Cycle Watchlist Sort").OnClick(_ => { _showPaletteModal = false; CycleSort(); }),
                    b.Button("Focus F# Script Tab").OnClick(_ => { _showPaletteModal = false; _scriptTabSelected = true; App?.Invalidate(); }),
                    b.Button("Close").OnClick(_ => { _showPaletteModal = false; App?.Invalidate(); })
                ]).FixedWidth(50)))
            ]);
        }
        else
        {
            rootWidget = mainLayout;
        }

        static bool IsTextInputFocused(Hex1bNode? focused)
        {
            if (focused is TextBoxNode) return true;
            var name = focused?.GetType().Name;
            return name is not null && name.Contains("Editor", StringComparison.Ordinal);
        }

        // TUI-06: Single-letter hotkeys are NOT .Global() and also guard against TextBox/Editor focus
        return rootWidget.InputBindings(b =>
        {
            b.Key(Hex1bKey.P).Ctrl().Global().Action(_ =>
            {
                if (!_showOrderModal) { _showPaletteModal = !_showPaletteModal; App?.Invalidate(); }
            }, "Commands");
            b.Key(Hex1bKey.Escape).Global().Action(e =>
            {
                if (_showOrderModal) { _activeOrderCts?.Cancel(); _showOrderModal = false; App?.Invalidate(); }
                else if (_showPaletteModal) { _showPaletteModal = false; App?.Invalidate(); }
                else if (IsTextInputFocused(e.FocusedNode))
                {
                    e.FocusWhere(n => n is global::Hex1b.Nodes.TableNode<InstrumentQuote>);
                }
            }, "Close Modal / Exit Text Input");

            b.Key(Hex1bKey.OemQuestion).Action(e =>
            {
                if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode))
                {
                    e.FocusWhere(n => n is TextBoxNode);
                }
            }, "Focus Filter Key");

            b.Character(s => s == "/").Action((_, ctx) =>
            {
                if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(ctx.FocusedNode))
                {
                    ctx.FocusWhere(n => n is TextBoxNode);
                }
                return Task.CompletedTask;
            }, "Focus Filter");

            b.Key(Hex1bKey.O).Action(e => { if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode)) OpenOrderModal(); }, "Order");
            b.Key(Hex1bKey.S).Action(e => { if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode)) CycleSort(); }, "Sort");
            b.Key(Hex1bKey.C).Action(e => { if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode)) ToggleConnection(); }, "Connection");
            b.Key(Hex1bKey.B).Action(e => { if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode)) { _showBottom = !_showBottom; PersistWorkspace(); App?.Invalidate(); } }, "Toggle Panel");
            b.Key(Hex1bKey.W).Action(e =>
            {
                if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode))
                {
                    _presetName = _presetName switch { "Default" => "ChartFocus", "ChartFocus" => "ScriptFocus", _ => "Default" };
                    _scriptTabSelected = _presetName == "ScriptFocus";
                    PersistWorkspace();
                    App?.Invalidate();
                }
            }, "Workspace Preset");
            b.Character(s => s is "+" or "=").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _visibleCandles = Math.Max(16, _visibleCandles - 8); PersistWorkspace(); App?.Invalidate(); } }, "Zoom In");
            b.Character(s => s == "-").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _visibleCandles = Math.Min(Math.Max(16, candles.Count), _visibleCandles + 12); PersistWorkspace(); App?.Invalidate(); } }, "Zoom Out");
            b.Character(s => s == ",").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _viewEndOffset = Math.Min(Math.Max(0, candles.Count - _visibleCandles), _viewEndOffset + 10); App?.Invalidate(); } }, "Pan Back");
            b.Character(s => s == ".").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _viewEndOffset = Math.Max(0, _viewEndOffset - 10); App?.Invalidate(); } }, "Pan Fwd");
            b.Character(s => s == "[").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _crosshairFromEnd = Math.Min(_visibleCandles - 1, _crosshairFromEnd + 2); App?.Invalidate(); } }, "Crosshair Left");
            b.Character(s => s == "]").Action(_ => { if (!_showOrderModal && !IsTextInputFocused(App?.FocusedNode)) { _crosshairFromEnd = Math.Max(0, _crosshairFromEnd - 2); App?.Invalidate(); } }, "Crosshair Right");
            b.Key(Hex1bKey.Q).Action(e =>
            {
                if (!_showOrderModal && !_showPaletteModal && !IsTextInputFocused(e.FocusedNode))
                {
                    RequestShutdown?.Invoke();
                    e.RequestStop();
                }
            }, "Quit");
            b.Key(Hex1bKey.Q).Ctrl().Global().Action(e =>
            {
                RequestShutdown?.Invoke();
                e.RequestStop();
            }, "Force Quit");
        });
    }

    public async Task RunWithStreamAsync(Hex1bTerminal terminal, CancellationToken ct)
    {
        var sub = _service.SubscribeDual(quoteCapacity: 64);
        _sub = sub;
        _service.StartStreaming(_opts.UpdatesPerSecond);

        var startTime = DateTimeOffset.UtcNow;
        var pumpTask = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                while (await timer.WaitForNextTickAsync(ct))
                {
                    _tracker.SamplePeak();
                    double elapsed = (DateTimeOffset.UtcNow - startTime).TotalSeconds;

                    if (_opts.WarmupSeconds > 0 && !_steadyStarted && elapsed >= _opts.WarmupSeconds)
                    {
                        _steadyStarted = true;
                        var st = _service.GetProducerStats();
                        _tracker.BeginSteadyState(st.GeneratedQuoteUpdates, st.GeneratedQuoteBatches, sub.QuoteBatchesDropped, 0);
                    }

                    if (_opts.AutoExitAfterDuration && elapsed >= _opts.WarmupSeconds + _opts.DurationSeconds)
                    {
                        RequestShutdown?.Invoke();
                        break;
                    }

                    if (sub.QuoteReader.TryPeek(out _) || sub.ControlReader.TryPeek(out _))
                    {
                        App?.Invalidate();
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, ct);

        try
        {
            await terminal.RunAsync(ct);
        }
        finally
        {
            await pumpTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
    }

    public void CompleteTracking()
    {
        var st = _service.GetProducerStats();
        _tracker.SetProducerTotals(
            st.GeneratedQuoteUpdates,
            st.GeneratedQuoteBatches,
            _sub?.QuoteBatchesDropped ?? 0,
            0);
        if (_sub is not null)
        {
            _service.Unsubscribe(_sub);
            _sub = null;
        }
        PersistWorkspace();
    }

    public void Dispose()
    {
        _activeOrderCts?.Cancel();
        _activeOrderCts?.Dispose();
        _meterListener.Dispose();
        _metrics.Dispose();
    }
}

/// <summary>
/// O(1) key-lookup table data source eliminating linear scans on every 50ms frame (TUI-01).
/// </summary>
public sealed class IndexedTableDataSource<T> : ITableDataSource<T>
{
    private IReadOnlyList<T> _items;
    private readonly Func<T, object> _keySelector;
    private readonly Dictionary<object, int> _indexByKey = new();

    public IndexedTableDataSource(IReadOnlyList<T> items, Func<T, object> keySelector)
    {
        _items = items;
        _keySelector = keySelector;
        RebuildIndex();
    }

    public int Count => _items.Count;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public void ResetItems(IReadOnlyList<T> items)
    {
        _items = items;
        RebuildIndex();
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void RebuildIndex()
    {
        _indexByKey.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            _indexByKey[_keySelector(_items[i])] = i;
        }
    }

    public ValueTask<int> GetItemCountAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(_items.Count);

    public ValueTask<IReadOnlyList<T>> GetItemsAsync(int startIndex, int count, CancellationToken cancellationToken)
    {
        if (startIndex >= _items.Count || count <= 0)
            return ValueTask.FromResult<IReadOnlyList<T>>([]);
        int take = Math.Min(count, _items.Count - startIndex);
        var slice = new List<T>(take);
        for (int i = 0; i < take; i++) slice.Add(_items[startIndex + i]);
        return ValueTask.FromResult<IReadOnlyList<T>>(slice);
    }

    public ValueTask<int?> GetIndexForKeyAsync(object? key, CancellationToken cancellationToken)
    {
        if (key is not null && _indexByKey.TryGetValue(key, out int idx))
            return ValueTask.FromResult<int?>(idx);
        return ValueTask.FromResult<int?>(null);
    }
}
