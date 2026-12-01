using System.Diagnostics;
using Benchmarks.Common.Charting;
using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using ActivityEntry = Benchmarks.Common.Models.ActivityEntry;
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

namespace V2.TUIKit;

public sealed class TuiKitTradingSession : IDisposable
{
    public const string PackageVersion = "1.13.1";

    private readonly BenchmarkRunOptions _opts;
    private readonly SimulatedTradingService _service;
    private readonly BenchmarkSessionTracker _tracker;
    private readonly Dictionary<string, int> _quoteIndexBySymbol = new(StringComparer.Ordinal);
    private readonly List<InstrumentQuote> _allQuotes;
    private readonly List<TuiKitQuoteRow> _allRows;
    private readonly Dictionary<string, TuiKitQuoteRow> _rowsBySymbol = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CandleSeriesManager> _candleManagers = new(StringComparer.Ordinal);

    private List<InstrumentQuote> _visibleQuotes;
    private List<TuiKitQuoteRow> _visibleRows;
    private List<Position> _positions;
    private List<OrderRecord> _orders;
    private readonly List<TradeFill> _history;
    private readonly List<ActivityEntry> _activities;
    private AccountSummary _accountSummary;
    private CandleSeriesManager _activeCandles;

    private string _selectedSymbol;
    private string _filterText = "";
    private WatchlistSortColumn _sortColumn = WatchlistSortColumn.Symbol;
    private bool _sortAsc = true;
    private string _lastBannerNotice = "";
    private int _visibleCandles;
    private int _viewEndOffset;
    private int _crosshairFromEnd;
    private bool _showBottom;
    private string _presetName;

    private bool _meaningfulRendered;
    private bool _steadyStarted;
    private long _frameStartTs;
    private DualChannelSubscription? _sub;
    private TuiApplication? _app;

    private readonly HeaderMeasureWidget _headerWidget;
    private readonly TextField _filterField;
    private readonly DataTable<TuiKitQuoteRow> _watchlistTable;
    private readonly FramedStack _leftPane;
    private readonly MultiPanelChartWidget _chartWidget;
    private readonly FramedStack _topSplit;
    private readonly DataTable<Position> _positionsTable;
    private readonly DataTable<OrderRecord> _ordersTable;
    private readonly DataTable<TradeFill> _historyTable;
    private readonly Pane _activityPane;
    private readonly TextEditor _scriptEditor;
    private readonly TabView _bottomTabs;
    private readonly FramedStack _workspaceStack;
    private readonly StatusBar _statusBar;

    public TuiKitTradingSession(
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
        _allRows = new List<TuiKitQuoteRow>(_allQuotes.Count);
        for (int i = 0; i < _allQuotes.Count; i++)
        {
            var q = _allQuotes[i];
            _quoteIndexBySymbol[q.Symbol] = i;
            var row = new TuiKitQuoteRow(q);
            _allRows.Add(row);
            _rowsBySymbol[q.Symbol] = row;
        }

        _visibleQuotes = _allQuotes;
        _visibleRows = _allRows;
        _positions = [.. initial.Positions];
        _orders = [.. initial.Orders];
        _history = [.. initial.TradeHistory];
        _activities = [.. initial.Activities];
        _accountSummary = initial.Account;

        _selectedSymbol = _quoteIndexBySymbol.ContainsKey(wsConfig.SelectedSymbol)
            ? wsConfig.SelectedSymbol
            : (_allQuotes.FirstOrDefault()?.Symbol ?? "AAPL");

        _activeCandles = GetOrCreateCandleManager(_selectedSymbol);
        _visibleCandles = Math.Clamp(wsConfig.VisibleCandles, 16, Math.Max(16, _activeCandles.Count));
        _showBottom = wsConfig.ShowBottomPanel;
        _presetName = wsConfig.Preset;

        _headerWidget = new HeaderMeasureWidget(() => _frameStartTs = Stopwatch.GetTimestamp(), BuildHeaderText());
        _filterField = new TextField { Placeholder = "Filter symbol/name (/)..." };

        _watchlistTable = new DataTable<TuiKitQuoteRow>
        {
            KeySelector = r => r.Symbol,
            StretchLastColumn = true,
            SortLocally = false
        }
            .Column("Sym", r => r.Symbol)
            .Column("Last", r => r.LastText)
            .Column("Chg%", r => r.ChgText)
            .Column("Vol", r => r.VolText)
            .Column("St", r => r.StatusText);
        _watchlistTable.Bind(_visibleRows);

        _leftPane = new FramedStack(SplitOrientation.Vertical);
        _leftPane.Add(_filterField, StackSize.Fixed(1), "Filter");
        _leftPane.Add(_watchlistTable, StackSize.Weighted(1), $"Watchlist ({_visibleRows.Count}/{_allRows.Count})");

        _chartWidget = new MultiPanelChartWidget(
            _tracker,
            () =>
            {
                var pos = _positions.FirstOrDefault(p => p.Symbol == _selectedSymbol);
                var candles = _activeCandles.Candles;
                int vis = Math.Clamp(_visibleCandles, 12, Math.Max(12, candles.Count));
                int start = Math.Clamp(candles.Count - vis - _viewEndOffset, 0, Math.Max(0, candles.Count - vis));
                int crossOffset = Math.Clamp(vis - 1 - _crosshairFromEnd, 0, Math.Max(0, vis - 1));
                return (_selectedSymbol, candles, _activeCandles.Sma20, _activeCandles.Rsi14, pos, start, vis, crossOffset);
            },
            () =>
            {
                if (!_meaningfulRendered)
                {
                    _meaningfulRendered = true;
                    _tracker.MarkMeaningfulScreenRendered();
                }
            });

        _topSplit = new FramedStack(SplitOrientation.Horizontal);
        _topSplit.Add(_leftPane, StackSize.Weighted(38), $"Watchlist ({_visibleRows.Count}/{_allRows.Count})");
        _topSplit.Add(_chartWidget, StackSize.Weighted(62), $"Chart — {_selectedSymbol} ({_activeCandles.Count:N0} bars | SMA20+Vol+RSI14)");

        _positionsTable = new DataTable<Position> { KeySelector = p => p.PositionId, StretchLastColumn = true }
            .Column("Symbol", p => p.Symbol)
            .Column("Side", p => p.Side.ToString())
            .Column("Qty", p => p.Quantity.ToString("G"))
            .Column("Entry", p => p.EntryPrice.ToString("F2"))
            .Column("Last", p => p.CurrentPrice.ToString("F2"))
            .Column("Unrl P&L", p => p.UnrealizedPnL.ToString("+0.00;-0.00;0.00"));
        _positionsTable.Bind(_positions);

        _ordersTable = new DataTable<OrderRecord> { KeySelector = o => o.OrderId, StretchLastColumn = true }
            .Column("OrderId", o => o.OrderId)
            .Column("Sym", o => o.Symbol)
            .Column("Side", o => o.Side.ToString())
            .Column("Type", o => o.Type.ToString())
            .Column("Qty", o => o.Quantity.ToString("G"))
            .Column("Status", o => o.Status.ToString())
            .Column("Strategy", o => o.StrategyName);
        _ordersTable.Bind(_orders);

        _historyTable = new DataTable<TradeFill> { KeySelector = h => h.FillId, StretchLastColumn = true }
            .Column("FillId", h => h.FillId)
            .Column("Sym", h => h.Symbol)
            .Column("Side", h => h.Side.ToString())
            .Column("Qty", h => h.Quantity.ToString("G"))
            .Column("Price", h => h.FillPrice.ToString("F2"))
            .Column("Realized", h => h.RealizedPnL.ToString("+0.00;-0.00;0.00"));
        _historyTable.Bind(_history);

        _activityPane = new Pane("activity");
        RefreshActivityPane();

        _scriptEditor = new TextEditor
        {
            Text = FSharpIndicatorGenerator.GenerateScript(opts.EditorLines)
        };

        _bottomTabs = new TabView()
            .Add("Positions", _positionsTable)
            .Add("Orders", _ordersTable)
            .Add($"History ({_history.Count})", _historyTable)
            .Add("Activity", _activityPane)
            .Add($"F# Script ({opts.EditorLines}L)", _scriptEditor);

        if (string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
            _bottomTabs.Activate(4);

        _workspaceStack = new FramedStack(SplitOrientation.Vertical);
        RebuildWorkspaceStack();

        _statusBar = new StatusBar()
            .Add("o", "Order")
            .Add("Ctrl+P", "Commands")
            .Add("+/-", "Zoom")
            .Add(",/.", "Pan")
            .Add("b", "Panel")
            .Add("w", "Preset")
            .Add("q", "Quit");
        _statusBar.RightText = $"Sort:{_sortColumn} | {_presetName}";
    }

    public string SelectedSymbol => _selectedSymbol;
    public IReadOnlyList<OhlcvCandle> ActiveCandles => _activeCandles.Candles;
    public IReadOnlyList<decimal?> ActiveSma20 => _activeCandles.Sma20;
    public IReadOnlyList<decimal?> ActiveRsi14 => _activeCandles.Rsi14;
    public IReadOnlyList<InstrumentQuote> VisibleQuotes => _visibleQuotes;
    public DataTable<TuiKitQuoteRow> WatchlistTable => _watchlistTable;
    public TextField FilterField => _filterField;
    public TextEditor ScriptEditor => _scriptEditor;
    public WatchlistSortColumn SortColumn => _sortColumn;

    private string BuildHeaderText()
    {
        string notice = string.IsNullOrEmpty(_lastBannerNotice) ? "" : $" | ! {_lastBannerNotice}";
        return $"Trading Studio (V2 TUIKit 1.13.1) | Eq: {_accountSummary.Equity:C2} | BP: {_accountSummary.BuyingPower:C2} | P&L: {_accountSummary.UnrealizedPnL:+0.00;-0.00;0.00} | [{_accountSummary.Mode}] [{_accountSummary.Connection}] | [{_presetName}]{notice}";
    }

    private CandleSeriesManager GetOrCreateCandleManager(string symbol)
    {
        if (!_candleManagers.TryGetValue(symbol, out var mgr))
        {
            mgr = new CandleSeriesManager(_service.GetCandles(symbol, _opts.CandleCount));
            _candleManagers[symbol] = mgr;
        }
        return mgr;
    }

    private void RefreshActivityPane()
    {
        _activityPane.Clear();
        foreach (var a in _activities.Take(20))
            _activityPane.WriteLine($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}");
    }

    private void RebuildWorkspaceStack()
    {
        _workspaceStack.Remove(_topSplit);
        _workspaceStack.Remove(_bottomTabs);
        if (!_showBottom)
        {
            _workspaceStack.Add(_topSplit, StackSize.Weighted(100));
        }
        else if (_presetName == "ChartFocus")
        {
            _workspaceStack.Add(_topSplit, StackSize.Weighted(75));
            _workspaceStack.Add(_bottomTabs, StackSize.Weighted(25), "Portfolio & F# Script");
        }
        else if (_presetName == "ScriptFocus")
        {
            _workspaceStack.Add(_topSplit, StackSize.Weighted(40));
            _workspaceStack.Add(_bottomTabs, StackSize.Weighted(60), "Portfolio & F# Script");
        }
        else
        {
            _workspaceStack.Add(_topSplit, StackSize.Weighted(65));
            _workspaceStack.Add(_bottomTabs, StackSize.Weighted(35), "Portfolio & F# Script");
        }
    }

    public void PersistWorkspace() =>
        new PhaseCWorkspaceConfig(_presetName, _showBottom, 0.65, _visibleCandles, _selectedSymbol)
            .Save(_opts.WorkspaceConfigPath);

    private void UpdateHeader() => _headerWidget.SetText(BuildHeaderText());

    public void SelectSymbol(string sym, bool persist = true)
    {
        if (sym == _selectedSymbol) return;
        _selectedSymbol = sym;
        _activeCandles = GetOrCreateCandleManager(sym);
        _viewEndOffset = 0;
        _crosshairFromEnd = 0;
        if (persist) PersistWorkspace();
        _app?.RequestRender();
    }

    public void RebuildWatchlist(bool preserveSelection = true)
    {
        string? prev = preserveSelection ? _selectedSymbol : null;
        bool isDefaultOrder = string.IsNullOrWhiteSpace(_filterText)
            && _sortColumn == WatchlistSortColumn.Symbol
            && _sortAsc;

        if (isDefaultOrder)
        {
            _visibleQuotes = _allQuotes;
            _visibleRows = _allRows;
        }
        else
        {
            _visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(_allQuotes, _filterText, _sortColumn, _sortAsc);
            _visibleRows = new List<TuiKitQuoteRow>(_visibleQuotes.Count);
            foreach (var q in _visibleQuotes)
                _visibleRows.Add(_rowsBySymbol[q.Symbol]);
        }

        _watchlistTable.Bind(_visibleRows);

        if (_visibleQuotes.Count > 0)
        {
            int idx = TradingWorkspaceLogic.FindSelectedIndex(_visibleQuotes, prev);
            if (idx >= 0)
            {
                _watchlistTable.Select(idx);
                _selectedSymbol = _visibleQuotes[idx].Symbol;
                _activeCandles = GetOrCreateCandleManager(_selectedSymbol);
            }
        }
        _app?.RequestRender();
    }

    public void ConfigureApplication(TuiApplication app)
    {
        _app = app;
        if (_opts.IdleFps is int fps)
            app.IdleFps = fps;

        app.RenderOverlay = _ =>
        {
            if (_frameStartTs != 0)
            {
                _tracker.EndFrame(_frameStartTs);
                _frameStartTs = 0;
            }
        };

        async void OpenOrderTicketModal()
        {
            if (app.Modals.IsActive) return;
            string frozenSymbol = _selectedSymbol;
            InstrumentQuote? quote = _quoteIndexBySymbol.TryGetValue(frozenSymbol, out int qIdx) ? _allQuotes[qIdx] : null;
            using var modalCts = new CancellationTokenSource();
            var modal = new V2OrderTicketModal(
                frozenSymbol,
                quote?.LastPrice?.ToString("F2") ?? "100.00",
                req => _service.SubmitOrderAsync(req, modalCts.Token),
                () => app.Post(() => app.RequestRender()),
                () => modalCts.Cancel());
            await app.ShowAsync(modal);
            app.RequestRender();
        }

        void CycleSort()
        {
            _sortColumn = (WatchlistSortColumn)(((int)_sortColumn + 1) % 4);
            if (_sortColumn == WatchlistSortColumn.Symbol) _sortAsc = !_sortAsc;
            _statusBar.RightText = $"Sort:{_sortColumn} | {_presetName}";
            RebuildWatchlist(preserveSelection: true);
        }

        void ToggleConnection()
        {
            _service.SetConnectionStatus(
                _accountSummary.Connection == ConnectionStatus.Connected
                    ? ConnectionStatus.Reconnecting
                    : ConnectionStatus.Connected,
                "Operator toggle");
            UpdateHeader();
            app.RequestRender();
        }

        var commandRegistry = new CommandRegistry()
            .Add(new Command("order.new", "New Order Ticket", OpenOrderTicketModal, "Trading"))
            .Add(new Command("chart.zoomin", "Chart Zoom In", () => { _visibleCandles = Math.Max(16, _visibleCandles - 8); PersistWorkspace(); app.RequestRender(); }, "Chart"))
            .Add(new Command("chart.zoomout", "Chart Zoom Out", () => { _visibleCandles = Math.Min(Math.Max(16, _activeCandles.Count), _visibleCandles + 12); PersistWorkspace(); app.RequestRender(); }, "Chart"))
            .Add(new Command("tab.script", "Focus F# Script Editor", () => { _bottomTabs.Activate(4); _workspaceStack.Focus(_bottomTabs); app.RequestRender(); }, "Workspace"))
            .Add(new Command("conn.toggle", "Toggle Connection Status", ToggleConnection, "System"))
            .Add(new Command("app.quit", "Quit Application", () => app.Quit(), "System"));

        async void OpenCommandPaletteModal()
        {
            if (app.Modals.IsActive) return;
            await app.ShowCommandPaletteAsync(commandRegistry);
            app.RequestRender();
        }

        _watchlistTable.SelectionChanged += (_, ev) =>
        {
            int idx = ev.NewValue;
            if (idx >= 0 && idx < _visibleQuotes.Count)
                SelectSymbol(_visibleQuotes[idx].Symbol);
        };

        _filterField.ValueChanged += (_, ev) =>
        {
            _filterText = ev.NewValue ?? "";
            RebuildWatchlist(preserveSelection: true);
        };

        app.AddWidget("header", _headerWidget, r => r.TopAnchored(0, 1).FillWidth(0, 0).WithPadding(0).NoBorder());
        app.AddWidget("workspace", _workspaceStack, r => r.FillWidth(0, 0).FillHeight(1, 1).WithPadding(0).NoBorder());
        app.AddWidget("status", _statusBar, r => r.BottomAnchored(0, 1).FillWidth(0, 0).WithPadding(0).NoBorder());

        app.Focus("workspace");
        if (string.Equals(_opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
        {
            _workspaceStack.Focus(_bottomTabs);
        }
        else
        {
            _workspaceStack.Focus(_topSplit);
            _topSplit.Focus(_leftPane);
            _leftPane.Focus(_watchlistTable);
        }

        app.KeyReceived += e =>
        {
            if (app.Modals.IsActive) return;
            if (e.Code == KeyCode.Escape && (_filterField.IsFocused || _scriptEditor.IsFocused))
            {
                _workspaceStack.Focus(_topSplit);
                _topSplit.Focus(_leftPane);
                _leftPane.Focus(_watchlistTable);
                app.RequestRender();
                return;
            }
            if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.Ctrl && e.Rune is 'p' or 'P')
            {
                OpenCommandPaletteModal();
                return;
            }
            if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.Ctrl && e.Rune is 'q' or 'Q')
            {
                app.Quit();
                return;
            }
            if (e.Code == KeyCode.Character && e.Modifiers == KeyModifiers.None)
            {
                if (_filterField.IsFocused || _scriptEditor.IsFocused) return;
                if (e.Rune == '/') { _workspaceStack.Focus(_topSplit); _topSplit.Focus(_leftPane); _leftPane.Focus(_filterField); app.RequestRender(); }
                else if (e.Rune == 'q') { app.Quit(); }
                else if (e.Rune == 'o') { OpenOrderTicketModal(); }
                else if (e.Rune == 's') { CycleSort(); }
                else if (e.Rune == 'c') { ToggleConnection(); }
                else if (e.Rune is '+' or '=') { _visibleCandles = Math.Max(16, _visibleCandles - 8); PersistWorkspace(); app.RequestRender(); }
                else if (e.Rune == '-') { _visibleCandles = Math.Min(Math.Max(16, _activeCandles.Count), _visibleCandles + 12); PersistWorkspace(); app.RequestRender(); }
                else if (e.Rune == ',') { _viewEndOffset = Math.Min(Math.Max(0, _activeCandles.Count - _visibleCandles), _viewEndOffset + 10); app.RequestRender(); }
                else if (e.Rune == '.') { _viewEndOffset = Math.Max(0, _viewEndOffset - 10); app.RequestRender(); }
                else if (e.Rune == '[') { _crosshairFromEnd = Math.Min(_visibleCandles - 1, _crosshairFromEnd + 2); app.RequestRender(); }
                else if (e.Rune == ']') { _crosshairFromEnd = Math.Max(0, _crosshairFromEnd - 2); app.RequestRender(); }
                else if (e.Rune == 'b') { _showBottom = !_showBottom; RebuildWorkspaceStack(); PersistWorkspace(); app.RequestRender(); }
                else if (e.Rune == 'w')
                {
                    _presetName = _presetName switch { "Default" => "ChartFocus", "ChartFocus" => "ScriptFocus", _ => "Default" };
                    if (_presetName == "ScriptFocus") _bottomTabs.Activate(4);
                    RebuildWorkspaceStack();
                    UpdateHeader();
                    _statusBar.RightText = $"Sort:{_sortColumn} | {_presetName}";
                    PersistWorkspace();
                    app.RequestRender();
                }
            }
        };
    }

    public Task StartStreamingPumpAsync(TuiApplication app, CancellationToken ct)
    {
        var sub = _service.SubscribeDual(quoteCapacity: 64);
        _sub = sub;
        _service.StartStreaming(_opts.UpdatesPerSecond);

        var sessionStart = DateTimeOffset.UtcNow;
        return Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                while (await timer.WaitForNextTickAsync(ct))
                {
                    _tracker.SamplePeak();
                    double elapsed = (DateTimeOffset.UtcNow - sessionStart).TotalSeconds;

                    if (_opts.WarmupSeconds > 0 && !_steadyStarted && elapsed >= _opts.WarmupSeconds)
                    {
                        var st = _service.GetProducerStats();
                        app.Post(() =>
                        {
                            if (!_steadyStarted)
                            {
                                _steadyStarted = true;
                                _tracker.BeginSteadyState(st.GeneratedQuoteUpdates, st.GeneratedQuoteBatches, sub.QuoteBatchesDropped, 0);
                            }
                        });
                    }

                    if (_opts.AutoExitAfterDuration && _opts.DurationSeconds > 0 && elapsed >= _opts.WarmupSeconds + _opts.DurationSeconds)
                    {
                        app.Post(() => app.Quit());
                        break;
                    }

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

                    List<SimulationEvent>? controls = null;
                    while (sub.ControlReader.TryRead(out var ev))
                    {
                        controls ??= [];
                        controls.Add(ev);
                    }

                    if (latestQuotes is null && controls is null)
                        continue;

                    int capBatches = batches;
                    int capUpdates = updates;
                    var capQuotes = latestQuotes;
                    var capControls = controls;

                    app.Post(() =>
                    {
                        long tApply = Stopwatch.GetTimestamp();
                        try
                        {
                            _tracker.RecordConsumedQuoteBatchesAndUpdates(capBatches, capUpdates);

                            bool needHeader = false;
                            if (capQuotes is not null)
                            {
                                ApplyQuotesOnUiThread(capQuotes);
                                needHeader = true;
                            }

                            if (capControls is not null)
                            {
                                foreach (var ev in capControls)
                                {
                                    _tracker.RecordConsumedControlEvent();
                                    ApplyControlOnUiThread(ev, ref needHeader);
                                }
                            }

                            if (needHeader) UpdateHeader();
                            app.RequestRender();
                        }
                        finally
                        {
                            _tracker.RecordEventApply(tApply);
                        }
                    });
                }
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    public void ApplyQuotesOnUiThread(Dictionary<string, InstrumentQuote> latestQuotes)
    {
        bool isDefaultOrder = string.IsNullOrWhiteSpace(_filterText)
            && _sortColumn == WatchlistSortColumn.Symbol
            && _sortAsc;

        foreach (var q in latestQuotes.Values)
        {
            if (_quoteIndexBySymbol.TryGetValue(q.Symbol, out int idx))
            {
                _allQuotes[idx] = q;
                _allRows[idx].Update(q);
            }
        }

        if (!isDefaultOrder)
        {
            RebuildWatchlist(preserveSelection: true);
        }
    }

    public void ApplyControlOnUiThread(SimulationEvent ev, ref bool needHeader)
    {
        switch (ev)
        {
            case PositionsUpdatedEvent p:
                _positions = [.. p.Positions];
                _positionsTable.Bind(_positions);
                break;
            case OrdersUpdatedEvent o:
                _orders = [.. o.Orders];
                _ordersTable.Bind(_orders);
                break;
            case ActivityLoggedEvent a:
                _activities.Insert(0, a.Entry);
                if (_activities.Count > 50) _activities.RemoveAt(_activities.Count - 1);
                RefreshActivityPane();
                break;
            case AccountUpdatedEvent accEv:
                _accountSummary = accEv.Account;
                needHeader = true;
                break;
            case ConnectionChangedEvent connEv:
                _accountSummary = _accountSummary with { Connection = connEv.Status };
                _lastBannerNotice = $"{connEv.Status}: {connEv.Reason}";
                needHeader = true;
                break;
            case CandleTickEvent cEv:
                var mgr = GetOrCreateCandleManager(cEv.Symbol);
                mgr.ApplyTick(cEv.Candle, cEv.IsNewCandle);
                break;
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

    public void Dispose() { }
}

public sealed class TuiKitQuoteRow
{
    private InstrumentQuote _q;
    public TuiKitQuoteRow(InstrumentQuote q)
    {
        _q = q;
        Update(q);
    }

    public string Symbol => _q.Symbol;
    public string LastText { get; private set; } = "";
    public string ChgText { get; private set; } = "";
    public string VolText { get; private set; } = "";
    public string StatusText { get; private set; } = "";

    public void Update(InstrumentQuote q)
    {
        _q = q;
        LastText = q.LastPrice?.ToString($"F{q.PriceDecimals}") ?? (q.IsStale ? "STALE" : "N/A");
        ChgText = q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-";
        VolText = q.Volume.ToString("N0");
        StatusText = q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK");
    }
}

sealed class HeaderMeasureWidget(Action onBeforeRender, string initialText) : IWidget
{
    private readonly Label _label = new(StyledText.From(initialText));
    public void SetText(string text) => _label.Content = StyledText.From(text);
    public Size Measure(Size available) => _label.Measure(available);
    public void Render(ISurface surface)
    {
        onBeforeRender();
        _label.Render(surface);
    }
}

sealed class MultiPanelChartWidget(
    BenchmarkSessionTracker tracker,
    Func<(string Symbol, IReadOnlyList<OhlcvCandle> Candles, IReadOnlyList<decimal?> Sma20, IReadOnlyList<decimal?> Rsi14, Position? Pos, int Start, int Vis, int Cross)> stateProvider,
    Action onRendered) : IWidget
{
    public Size Measure(Size available) => available;

    public void Render(ISurface surface)
    {
        long tChart = Stopwatch.GetTimestamp();
        try
        {
            int w = surface.Size.Width;
            int h = surface.Size.Height;
            if (w < 16 || h < 10)
            {
                if (w >= 6 && h >= 1)
                    surface.DrawText(0, 0, "Narrow", new CellStyle(Color.FromRgb(160, 174, 194), Color.Default));
                return;
            }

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
        finally
        {
            tracker.RecordChartDraw(tChart);
            onRendered();
        }
    }
}

sealed class V2OrderTicketModal : DialogModal
{
    private readonly string _symbol;
    private readonly Func<OrderRequest, Task<OrderSubmissionResult>> _submit;
    private readonly Action _invalidate;
    private readonly Action _onCancel;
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

    public V2OrderTicketModal(
        string symbol,
        string defaultPrice,
        Func<OrderRequest, Task<OrderSubmissionResult>> submit,
        Action invalidate,
        Action onCancel)
    {
        _symbol = symbol;
        _submit = submit;
        _invalidate = invalidate;
        _onCancel = onCancel;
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

        _form.CancelRequested += (_, _) => { _onCancel(); Close(false); };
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
            catch (OperationCanceledException) { }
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
        if (HandleDismiss(key, false))
        {
            _onCancel();
            return true;
        }
        return _form.HandleKey(key);
    }
}
