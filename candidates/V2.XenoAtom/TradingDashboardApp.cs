using System.Diagnostics;
using System.Globalization;
using System.Text;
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
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Styling;

namespace V2.XenoAtom;

public sealed class XenoAtomTradingSession : IDisposable
{
    public const string PackageVersion = "3.12.0";

    private readonly BenchmarkRunOptions _opts;
    private readonly SimulatedTradingService _service;
    private readonly BenchmarkSessionTracker _tracker;
    private readonly Dictionary<string, int> _quoteIndexBySymbol = new(StringComparer.Ordinal);
    private readonly List<InstrumentQuote> _allQuotes;
    private readonly Dictionary<string, QuoteRowModel> _rowModels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CandleSeriesManager> _candleManagers = new(StringComparer.Ordinal);

    private readonly State<AccountSummary> _accountState;
    private readonly State<string> _selectedSymbolState;
    private readonly State<string> _filterState = new("");
    private readonly State<WatchlistSortColumn> _sortColumnState = new(WatchlistSortColumn.Symbol);
    private readonly State<bool> _sortAscState = new(true);
    private readonly State<IReadOnlyList<Position>> _positionsState;
    private readonly State<IReadOnlyList<OrderRecord>> _ordersState;
    private readonly State<IReadOnlyList<ActivityEntry>> _activitiesState;
    private readonly State<int> _chartVersionState = new(0);

    private readonly DataGridListDocument<QuoteRowModel> _watchlistDoc = new();
    private readonly DataGridListDocument<Position> _posDoc = new();
    private readonly DataGridListDocument<OrderRecord> _ordDoc = new();
    private readonly DataGridListDocument<TradeFill> _historyDoc = new();
    private readonly DataGridControl _watchlistGrid;
    private readonly TextBox _filterBox;
    private readonly CodeEditor _codeEditor;
    private readonly LogControl _activityLog;
    private readonly TabControl _bottomTabs;
    private readonly HSplitter _topSplit;
    private readonly VSplitter _mainSplit;
    private readonly DockLayout _workspaceContainer;
    private readonly CommandPalette _palette = new();

    private List<InstrumentQuote> _visibleQuotes = [];
    private CandleSeriesManager _activeCandles;
    private int _visibleCandles;
    private int _viewEndOffset;
    private int _crosshairFromEnd;
    private bool _showBottom;
    private string _presetName;
    private int _orderAttemptSeq;
    private bool _modalOpen;
    private bool _meaningfulRendered;
    private CancellationTokenSource? _activeOrderCts;
    private DualChannelSubscription? _sub;
    private bool _steadyStarted;

    public XenoAtomTradingSession(
        BenchmarkRunOptions opts,
        SimulatedTradingService service,
        BenchmarkSessionTracker tracker,
        TerminalAppOptions appOptions,
        TerminalInstance? customTerminal = null)
    {
        _opts = opts;
        _service = service;
        _tracker = tracker;
        _steadyStarted = opts.WarmupSeconds <= 0;

        var wsConfig = PhaseCWorkspaceConfig.LoadOrDefault(opts.WorkspaceConfigPath);
        var initial = service.GetSnapshot();
        _allQuotes = [.. initial.Watchlist];
        for (int i = 0; i < _allQuotes.Count; i++)
        {
            _quoteIndexBySymbol[_allQuotes[i].Symbol] = i;
        }

        string initialSymbol = _quoteIndexBySymbol.ContainsKey(wsConfig.SelectedSymbol)
            ? wsConfig.SelectedSymbol
            : (_allQuotes.Count > 0 ? _allQuotes[0].Symbol : "AAPL");

        _accountState = new State<AccountSummary>(initial.Account);
        _selectedSymbolState = new State<string>(initialSymbol);
        _positionsState = new State<IReadOnlyList<Position>>(initial.Positions);
        _ordersState = new State<IReadOnlyList<OrderRecord>>(initial.Orders);
        _activitiesState = new State<IReadOnlyList<ActivityEntry>>(initial.Activities);

        _activeCandles = GetOrCreateCandleManager(initialSymbol);
        _visibleCandles = Math.Clamp(wsConfig.VisibleCandles, 16, Math.Max(16, _activeCandles.Count));
        _showBottom = wsConfig.ShowBottomPanel;
        _presetName = wsConfig.Preset;

        ConfigureDocuments(initial);

        bool startInScript = string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase);

        var watchlistView = new DataGridDocumentView(_watchlistDoc, CultureInfo.InvariantCulture);
        _watchlistGrid = new DataGridControl(_watchlistDoc, watchlistView)
            .Columns(
                new DataGridColumn<string>().Key("Sym").Header("Symbol").TypedValueAccessor(QuoteRowModel.SymbolAccessor).ReadOnly(true),
                new DataGridColumn<string>().Key("Last").Header("Last").TypedValueAccessor(QuoteRowModel.LastTextAccessor).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("Chg").Header("Chg%").TypedValueAccessor(QuoteRowModel.ChgTextAccessor).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("Vol").Header("Volume").TypedValueAccessor(QuoteRowModel.VolTextAccessor).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("St").Header("St").TypedValueAccessor(QuoteRowModel.StatusTextAccessor).ReadOnly(true).Width(GridLength.Star(1)))
            .ReadOnly(true)
            .SelectionMode(DataGridSelectionMode.Row)
            .AutoFocus(!startInScript)
            .HorizontalAlignment(Align.Stretch)
            .VerticalAlignment(Align.Stretch);

        RebuildWatchlistDoc(preserveSelection: false);

        var positionsGrid = new DataGridControl(_posDoc)
            .Columns(
                new DataGridColumn<string>().Key("Sym").Header("Symbol").TypedValueAccessor(new BindingAccessor<string>("Sym", o => ((Position)o).Symbol, null!)).ReadOnly(true),
                new DataGridColumn<string>().Key("Side").Header("Side").TypedValueAccessor(new BindingAccessor<string>("Side", o => ((Position)o).Side.ToString(), null!)).ReadOnly(true),
                new DataGridColumn<string>().Key("Qty").Header("Qty").TypedValueAccessor(new BindingAccessor<string>("Qty", o => ((Position)o).Quantity.ToString("G"), null!)).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("Entry").Header("Entry").TypedValueAccessor(new BindingAccessor<string>("Entry", o => ((Position)o).EntryPrice.ToString("F2"), null!)).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("Last").Header("Last").TypedValueAccessor(new BindingAccessor<string>("Last", o => ((Position)o).CurrentPrice.ToString("F2"), null!)).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right),
                new DataGridColumn<string>().Key("PnL").Header("Unrl P&L").TypedValueAccessor(new BindingAccessor<string>("PnL", o => ((Position)o).UnrealizedPnL.ToString("+0.00;-0.00;0.00"), null!)).ReadOnly(true).HeaderAlignment(TextAlignment.Right).CellAlignment(TextAlignment.Right).Width(GridLength.Star(1)))
            .ReadOnly(true)
            .SelectionMode(DataGridSelectionMode.Row);

        var ordersGrid = new DataGridControl(_ordDoc).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);
        var historyGrid = new DataGridControl(_historyDoc).ReadOnly(true).SelectionMode(DataGridSelectionMode.Row);

        _filterBox = new TextBox(_filterState!).Placeholder("Filter symbol/name (/)...");
        _filterBox.TextDocument.Changed += (_, _) => RebuildWatchlistDoc(preserveSelection: true);

        var accountHeader = new TextBlock(() =>
        {
            var a = _accountState.Value;
            string mode = a.Mode == AccountMode.Paper ? "PAPER" : "SIM-LIVE";
            string conn = a.Connection.ToString().ToUpperInvariant();
            return $" Trading Studio (V2 XenoAtom 3.12) | Eq: {a.Equity:C2} | BP: {a.BuyingPower:C2} | P&L: {a.UnrealizedPnL:+0.00;-0.00;0.00} | [{mode}] [{conn}] | [{_presetName}]";
        });

        var watchlistPane = new Border(
            new VStack(
                new TextBlock(() => $"Watchlist ({_visibleQuotes.Count}/{_allQuotes.Count}) Sort:{_sortColumnState.Value}{(_sortAscState.Value ? "▲" : "▼")}"),
                _filterBox,
                _watchlistGrid
            )
        ).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

        var chartCanvas = new Canvas(PaintChartCanvas)
            .HorizontalAlignment(Align.Stretch)
            .VerticalAlignment(Align.Stretch);

        var chartPane = new Border(
            new DockLayout()
                .Top(new TextBlock(() => $"Chart — {_selectedSymbolState.Value} ({_activeCandles.Count:N0} bars | SMA20 + Vol + RSI14 | +/- Zoom ,/. Pan [/] Cross)"))
                .Content(chartCanvas)
        ).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

        _activityLog = new LogControl().HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);
        foreach (var a in _activitiesState.Value.Take(25).Reverse())
            _activityLog.AppendLine($"[{a.TimestampUtc:HH:mm:ss}] [{a.Severity}] {a.Category}: {a.Message}");

        string fsharpScript = FSharpIndicatorGenerator.GenerateScript(opts.EditorLines);
        var fsharpHighlighter = new TextMateCodeEditorSyntaxHighlighter(new TextMateCodeEditorOptions
        {
            FileName = "SwingIndicators.fs",
            LanguageId = "fsharp",
            ScopeName = "source.fsharp"
        });
        _codeEditor = new CodeEditor(fsharpScript)
        {
            ShowLineNumbers = true,
            HighlightCurrentLine = true,
            SyntaxHighlighter = fsharpHighlighter
        }.AutoFocus(startInScript).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

        _bottomTabs = new TabControl(
            new TabPage(new TextBlock("Positions"), positionsGrid),
            new TabPage(new TextBlock("Orders"), ordersGrid),
            new TabPage(new TextBlock($"History ({initial.TradeHistory.Length})"), historyGrid),
            new TabPage(new TextBlock("Activity"), _activityLog),
            new TabPage(new TextBlock($"F# Script ({opts.EditorLines}L)"), _codeEditor)
        ).HorizontalAlignment(Align.Stretch).VerticalAlignment(Align.Stretch);

        if (string.Equals(opts.InitialTab, "Script", StringComparison.OrdinalIgnoreCase))
            _bottomTabs.SelectedIndex = 4;

        _topSplit = new HSplitter(watchlistPane, chartPane).Ratio(0.38);
        _mainSplit = new VSplitter(_topSplit, _bottomTabs).Ratio(wsConfig.TopRatio);
        _workspaceContainer = new DockLayout().Content(_showBottom ? (Visual)_mainSplit : _topSplit);

        var footerBar = new CommandBar(CommandPresentation.CommandBar)
            .HorizontalAlignment(Align.Stretch);

        var root = BuildThemedRoot(accountHeader, _workspaceContainer, footerBar);
        Root = root;

        App = customTerminal is not null
            ? new TerminalApp(root, customTerminal, appOptions)
            : new TerminalApp(root, options: appOptions);

        WireInteractions();
    }

    public Visual Root { get; }
    public TerminalApp App { get; }
    public string SelectedSymbol => _selectedSymbolState.Value;
    public IReadOnlyList<OhlcvCandle> ActiveCandles => _activeCandles.Candles;
    public IReadOnlyList<decimal?> ActiveSma20 => _activeCandles.Sma20;
    public IReadOnlyList<decimal?> ActiveRsi14 => _activeCandles.Rsi14;
    public IReadOnlyList<InstrumentQuote> VisibleQuotes => _visibleQuotes;
    public bool IsOrderModalOpen => _modalOpen;
    public WatchlistSortColumn SortColumn => _sortColumnState.Value;
    public DataGridListDocument<QuoteRowModel> WatchlistDoc => _watchlistDoc;
    public CodeEditor ScriptEditor => _codeEditor;
    public TextBox FilterBox => _filterBox;
    public DataGridControl WatchlistGrid => _watchlistGrid;

    private static Visual BuildThemedRoot(Visual top, Visual content, Visual bottom)
    {
        // TUI-11: High-contrast near-black + cyan palette matching the owner's preferred dark terminal look
        var scheme = new ColorScheme
        {
            Name = "TradingStudioDark",
            Background = Color.Rgb(11, 14, 19),
            Foreground = Color.Rgb(222, 228, 236),
            Black = Color.Rgb(11, 14, 19),
            BrightBlack = Color.Rgb(110, 122, 140),
            Blue = Color.Rgb(38, 139, 210),
            BrightBlue = Color.Rgb(72, 168, 238),
            Cyan = Color.Rgb(0, 200, 222),
            BrightCyan = Color.Rgb(80, 232, 248),
            Green = Color.Rgb(58, 196, 118),
            BrightGreen = Color.Rgb(94, 224, 148),
            Red = Color.Rgb(226, 86, 86),
            BrightRed = Color.Rgb(245, 118, 118),
            Yellow = Color.Rgb(234, 184, 72),
            BrightYellow = Color.Rgb(248, 208, 112),
            Purple = Color.Rgb(164, 126, 224),
            BrightPurple = Color.Rgb(192, 160, 242),
            White = Color.Rgb(210, 218, 228),
            BrightWhite = Color.Rgb(244, 247, 252)
        };

        var baseTheme = Theme.FromScheme(scheme, ThemeSchemeBrightness.Dark, ThemeAccentColor.Cyan);
        var theme = new Theme
        {
            Scheme = scheme,
            Foreground = Color.Rgb(222, 228, 236),
            Background = Color.Rgb(11, 14, 19),
            Surface = Color.Rgb(16, 20, 28),
            SurfaceAlt = Color.Rgb(22, 27, 36),
            PopupSurface = Color.Rgb(18, 23, 32),
            ControlFill = baseTheme.ControlFill,
            ControlFillHover = baseTheme.ControlFillHover,
            ControlFillPressed = baseTheme.ControlFillPressed,
            InputFill = Color.Rgb(18, 22, 30),
            InputFillFocused = Color.Rgb(22, 28, 38),
            Border = Color.Rgb(58, 70, 88),
            FocusBorder = Color.Rgb(0, 208, 228),
            Accent = Color.Rgb(0, 208, 228),
            Selection = Color.Rgb(20, 64, 82),
            Disabled = baseTheme.Disabled,
            Primary = Color.Rgb(0, 200, 222),
            Success = baseTheme.Success,
            Warning = baseTheme.Warning,
            Error = baseTheme.Error,
            Muted = Color.Rgb(126, 138, 156),
            Lines = baseTheme.Lines,
            ScrollBars = baseTheme.ScrollBars
        };

        var borderStyle = BorderStyle.Single with
        {
            BorderCellStyle = Style.None.WithForeground(Color.Rgb(58, 70, 88)),
            FocusedBorderCellStyle = Style.None.WithForeground(Color.Rgb(0, 208, 228))
        };

        var gridStyle = DataGridStyle.Default with
        {
            ShowVerticalLines = false,
            ShowHeaderSeparator = true,
            ColumnSpacing = 1,
            CellPadding = new Thickness(1, 0, 1, 0),
            HeaderStyle = Style.None.WithForeground(Color.Rgb(160, 174, 194)).WithTextStyle(TextStyle.Bold),
            SelectedFocused = Style.None.WithBackground(Color.Rgb(20, 74, 96)).WithForeground(Color.Rgb(245, 250, 255)),
            SelectedUnfocused = Style.None.WithBackground(Color.Rgb(24, 34, 46)).WithForeground(Color.Rgb(220, 228, 236))
        };

        var tabStyle = TabControlStyle.Compact with
        {
            TabPadding = new Thickness(1, 0, 1, 0),
            StripStyle = Style.None.WithBackground(Color.Rgb(16, 20, 28)),
            TabStyle = Style.None.WithForeground(Color.Rgb(136, 148, 166)),
            TabSelectedStyle = Style.None.WithForeground(Color.Rgb(0, 218, 238)).WithBackground(Color.Rgb(20, 48, 62)).WithTextStyle(TextStyle.Bold)
        };

        var cmdBarStyle = CommandBarStyle.Default with
        {
            Background = Color.Rgb(16, 20, 28),
            Foreground = Color.Rgb(190, 200, 214),
            KeyBackground = Color.Rgb(22, 54, 68),
            KeyForeground = Color.Rgb(80, 232, 248),
            Separator = " · "
        };

        var dock = new DockLayout()
            .Top(top)
            .Content(content)
            .Bottom(bottom)
            .HorizontalAlignment(Align.Stretch)
            .VerticalAlignment(Align.Stretch);

        dock.Style(theme);
        dock.Style(borderStyle);
        dock.Style(gridStyle);
        dock.Style(tabStyle);
        dock.Style(cmdBarStyle);
        return dock;
    }

    private void ConfigureDocuments(TradingStateSnapshot initial)
    {
        _watchlistDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, QuoteRowModel.SymbolAccessor));
        _watchlistDoc.AddColumn(new DataGridColumnInfo("Last", "Last", typeof(string), true, QuoteRowModel.LastTextAccessor));
        _watchlistDoc.AddColumn(new DataGridColumnInfo("Chg", "Chg%", typeof(string), true, QuoteRowModel.ChgTextAccessor));
        _watchlistDoc.AddColumn(new DataGridColumnInfo("Vol", "Volume", typeof(string), true, QuoteRowModel.VolTextAccessor));
        _watchlistDoc.AddColumn(new DataGridColumnInfo("St", "St", typeof(string), true, QuoteRowModel.StatusTextAccessor));

        _posDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((Position)o).Symbol, null!)));
        _posDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((Position)o).Side.ToString(), null!)));
        _posDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((Position)o).Quantity.ToString("G"), null!)));
        _posDoc.AddColumn(new DataGridColumnInfo("Entry", "Entry", typeof(string), true, new BindingAccessor<string>("Entry", o => ((Position)o).EntryPrice.ToString("F2"), null!)));
        _posDoc.AddColumn(new DataGridColumnInfo("Last", "Last", typeof(string), true, new BindingAccessor<string>("Last", o => ((Position)o).CurrentPrice.ToString("F2"), null!)));
        _posDoc.AddColumn(new DataGridColumnInfo("PnL", "Unrl P&L", typeof(string), true, new BindingAccessor<string>("PnL", o => ((Position)o).UnrealizedPnL.ToString("+0.00;-0.00;0.00"), null!)));
        SyncPositionsDoc();

        _ordDoc.AddColumn(new DataGridColumnInfo("Id", "OrderId", typeof(string), true, new BindingAccessor<string>("Id", o => ((OrderRecord)o).OrderId, null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((OrderRecord)o).Symbol, null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((OrderRecord)o).Side.ToString(), null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("Type", "Type", typeof(string), true, new BindingAccessor<string>("Type", o => ((OrderRecord)o).Type.ToString(), null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((OrderRecord)o).Quantity.ToString("G"), null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("St", "Status", typeof(string), true, new BindingAccessor<string>("St", o => ((OrderRecord)o).Status.ToString(), null!)));
        _ordDoc.AddColumn(new DataGridColumnInfo("Strat", "Strategy", typeof(string), true, new BindingAccessor<string>("Strat", o => ((OrderRecord)o).StrategyName, null!)));
        SyncOrdersDoc();

        _historyDoc.AddColumn(new DataGridColumnInfo("Id", "FillId", typeof(string), true, new BindingAccessor<string>("Id", o => ((TradeFill)o).FillId, null!)));
        _historyDoc.AddColumn(new DataGridColumnInfo("Sym", "Symbol", typeof(string), true, new BindingAccessor<string>("Sym", o => ((TradeFill)o).Symbol, null!)));
        _historyDoc.AddColumn(new DataGridColumnInfo("Side", "Side", typeof(string), true, new BindingAccessor<string>("Side", o => ((TradeFill)o).Side.ToString(), null!)));
        _historyDoc.AddColumn(new DataGridColumnInfo("Qty", "Qty", typeof(string), true, new BindingAccessor<string>("Qty", o => ((TradeFill)o).Quantity.ToString("G"), null!)));
        _historyDoc.AddColumn(new DataGridColumnInfo("Px", "Price", typeof(string), true, new BindingAccessor<string>("Px", o => ((TradeFill)o).FillPrice.ToString("F2"), null!)));
        _historyDoc.AddColumn(new DataGridColumnInfo("PnL", "Realized", typeof(string), true, new BindingAccessor<string>("PnL", o => ((TradeFill)o).RealizedPnL.ToString("+0.00;-0.00;0.00"), null!)));
        using (_historyDoc.BeginUpdate())
        {
            foreach (var h in initial.TradeHistory) _historyDoc.AddRow(h);
        }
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

    private void SyncPositionsDoc()
    {
        using (_posDoc.BeginUpdate())
        {
            if (_posDoc.Rows.Count > 0) _posDoc.RemoveRows(0, _posDoc.Rows.Count);
            foreach (var p in _positionsState.Value) _posDoc.AddRow(p);
        }
    }

    private void SyncOrdersDoc()
    {
        using (_ordDoc.BeginUpdate())
        {
            if (_ordDoc.Rows.Count > 0) _ordDoc.RemoveRows(0, _ordDoc.Rows.Count);
            foreach (var o in _ordersState.Value) _ordDoc.AddRow(o);
        }
    }

    public void RebuildWatchlistDoc(bool preserveSelection = true)
    {
        string? prev = preserveSelection ? _selectedSymbolState.Value : null;
        _visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(
            _allQuotes, _filterState.Value, _sortColumnState.Value, _sortAscState.Value);

        using (_watchlistDoc.BeginUpdate())
        {
            if (_watchlistDoc.Rows.Count > 0) _watchlistDoc.RemoveRows(0, _watchlistDoc.Rows.Count);
            foreach (var q in _visibleQuotes)
            {
                if (!_rowModels.TryGetValue(q.Symbol, out var rm))
                {
                    rm = new QuoteRowModel(q);
                    _rowModels[q.Symbol] = rm;
                }
                else
                {
                    rm.Update(q);
                }
                _watchlistDoc.AddRow(rm);
            }
        }

        if (_visibleQuotes.Count > 0)
        {
            int idx = TradingWorkspaceLogic.FindSelectedIndex(_visibleQuotes, prev);
            if (idx >= 0)
            {
                _watchlistGrid.CurrentCell = new DataGridCell(idx, 0);
                _watchlistGrid.SelectedRow = idx;
                SelectSymbol(_visibleQuotes[idx].Symbol, persist: false);
            }
        }
    }

    public void SelectSymbol(string sym, bool persist = true)
    {
        if (sym == _selectedSymbolState.Value) return;
        _selectedSymbolState.Value = sym;
        _activeCandles = GetOrCreateCandleManager(sym);
        _viewEndOffset = 0;
        _crosshairFromEnd = 0;
        _chartVersionState.Value++;
        if (persist) PersistWorkspace();
    }

    private void PaintChartCanvas(CanvasContext ctx)
    {
        long tFrame = _tracker.BeginFrame();
        long tChart = Stopwatch.GetTimestamp();
        try
        {
            _ = _chartVersionState.Value;
            string sym = _selectedSymbolState.Value;
            var pos = _positionsState.Value.FirstOrDefault(p => p.Symbol == sym);
            var candles = _activeCandles.Candles;
            int vis = Math.Clamp(_visibleCandles, 12, Math.Max(12, candles.Count));
            int start = Math.Clamp(candles.Count - vis - _viewEndOffset, 0, Math.Max(0, candles.Count - vis));
            int crossOffset = Math.Clamp(vis - 1 - _crosshairFromEnd, 0, Math.Max(0, vis - 1));

            var snap = ChartViewportEngine.ComputeViewport(
                sym, candles, _activeCandles.Sma20, _activeCandles.Rsi14, start, vis,
                crosshairOffset: crossOffset,
                entryPrice: pos?.EntryPrice,
                stopLossPrice: pos?.StopLossPrice,
                takeProfitPrice: pos?.TakeProfitPrice);

            int w = ctx.Bounds.Width;
            int h = ctx.Bounds.Height;
            ctx.Clear(new Rune(' '), Style.None);

            if (w < 16 || h < 10)
            {
                string msg = w >= 8 ? "Narrow" : ".";
                ctx.WriteText(0, 0, msg.AsSpan(0, Math.Min(msg.Length, w)), Style.None.WithForeground(Color.Rgb(160, 174, 194)));
                return;
            }

            var grid = ChartViewportEngine.RenderColorMultiPanelChart(snap, w, h);
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++)
                {
                    var cell = grid[r, c];
                    if (cell.Glyph != ' ')
                        ctx.SetPixel(c, r, new Rune(cell.Glyph), Style.None.WithForeground(Color.Rgb(cell.R, cell.G, cell.B)));
                }
            }
        }
        finally
        {
            _tracker.RecordChartDraw(tChart);
            _tracker.EndFrame(tFrame);
            if (!_meaningfulRendered)
            {
                _meaningfulRendered = true;
                _tracker.MarkMeaningfulScreenRendered();
            }
        }
    }

    private bool IsTextEditingFocused()
    {
        if (_modalOpen) return true;
        var focused = App.FocusedElement;
        return focused is TextEditorBase;
    }

    private void WireInteractions()
    {
        _watchlistGrid.KeyDown((_, e) =>
        {
            if (e.Key is TerminalKey.Up or TerminalKey.Down or TerminalKey.PageUp or TerminalKey.PageDown or TerminalKey.Home or TerminalKey.End or TerminalKey.Enter)
            {
                App.Post(() =>
                {
                    int row = _watchlistGrid.SelectedRow;
                    if (row >= 0 && row < _visibleQuotes.Count)
                        SelectSymbol(_visibleQuotes[row].Symbol);
                });
            }
        });

        _filterBox.KeyDown((_, e) =>
        {
            if (e.Key == TerminalKey.Escape)
            {
                App.Focus(_watchlistGrid);
                e.Handled = true;
            }
        });

        _codeEditor.KeyDown((_, e) =>
        {
            if (e.Key == TerminalKey.Escape)
            {
                App.Focus(_watchlistGrid);
                e.Handled = true;
            }
        });

        void AddSafeCmd(string id, string label, KeyGesture gesture, Action action, CommandImportance importance = CommandImportance.Primary, CommandPresentation pres = CommandPresentation.CommandBar | CommandPresentation.CommandPalette)
        {
            App.AddGlobalCommand(new Command
            {
                Id = id,
                LabelMarkup = label,
                Name = label,
                Gesture = gesture,
                Importance = importance,
                Presentation = pres,
                ConsumesGestureWhenUnavailable = false,
                CanExecute = _ => !IsTextEditingFocused(),
                Execute = _ => action()
            });
        }

        AddSafeCmd("FocusFilter", "Filter", new KeyGesture('/'), () => App.Post(() => App.Focus(_filterBox)), CommandImportance.Secondary);
        AddSafeCmd("Order", "Order", new KeyGesture('o'), OpenOrderDialog);
        AddSafeCmd("Sort", "Sort", new KeyGesture('s'), CycleSort);
        AddSafeCmd("Conn", "Conn", new KeyGesture('c'), ToggleConnection, CommandImportance.Secondary);
        AddSafeCmd("ZoomIn", "Zoom+", new KeyGesture('+'), () => { _visibleCandles = Math.Max(16, _visibleCandles - 8); _chartVersionState.Value++; PersistWorkspace(); }, CommandImportance.Secondary);
        AddSafeCmd("ZoomInEq", "Zoom+", new KeyGesture('='), () => { _visibleCandles = Math.Max(16, _visibleCandles - 8); _chartVersionState.Value++; PersistWorkspace(); }, CommandImportance.Tertiary, CommandPresentation.CommandPalette);
        AddSafeCmd("ZoomOut", "Zoom-", new KeyGesture('-'), () => { _visibleCandles = Math.Min(Math.Max(16, _activeCandles.Count), _visibleCandles + 12); _chartVersionState.Value++; PersistWorkspace(); }, CommandImportance.Secondary);
        AddSafeCmd("PanLeft", "Pan<", new KeyGesture(','), () => { _viewEndOffset = Math.Min(Math.Max(0, _activeCandles.Count - _visibleCandles), _viewEndOffset + 10); _chartVersionState.Value++; }, CommandImportance.Tertiary, CommandPresentation.CommandPalette);
        AddSafeCmd("PanRight", "Pan>", new KeyGesture('.'), () => { _viewEndOffset = Math.Max(0, _viewEndOffset - 10); _chartVersionState.Value++; }, CommandImportance.Tertiary, CommandPresentation.CommandPalette);
        AddSafeCmd("CrossLeft", "Cross<", new KeyGesture('['), () => { _crosshairFromEnd = Math.Min(_visibleCandles - 1, _crosshairFromEnd + 2); _chartVersionState.Value++; }, CommandImportance.Tertiary, CommandPresentation.CommandPalette);
        AddSafeCmd("CrossRight", "Cross>", new KeyGesture(']'), () => { _crosshairFromEnd = Math.Max(0, _crosshairFromEnd - 2); _chartVersionState.Value++; }, CommandImportance.Tertiary, CommandPresentation.CommandPalette);
        AddSafeCmd("ToggleBottom", "Panel", new KeyGesture('b'), () => { _showBottom = !_showBottom; _workspaceContainer.Content(_showBottom ? (Visual)_mainSplit : _topSplit); PersistWorkspace(); });
        AddSafeCmd("Preset", "Preset", new KeyGesture('w'), CyclePreset);

        App.AddGlobalCommand(new Command
        {
            Id = "Palette",
            LabelMarkup = "Cmd",
            Name = "Command Palette",
            Gesture = new KeyGesture('p', TerminalModifiers.Ctrl),
            Importance = CommandImportance.Primary,
            Presentation = CommandPresentation.CommandBar,
            Execute = _ => _palette.Show()
        });

        AddSafeCmd("Quit", "Quit", new KeyGesture('q'), () => RequestShutdown?.Invoke());

        App.AddGlobalCommand(new Command
        {
            Id = "ForceQuit",
            LabelMarkup = "Force Quit",
            Name = "Force Quit",
            Gesture = new KeyGesture('q', TerminalModifiers.Ctrl),
            Importance = CommandImportance.Tertiary,
            Presentation = CommandPresentation.CommandPalette,
            Execute = _ => RequestShutdown?.Invoke()
        });
    }

    public Action? RequestShutdown { get; set; }

    public void CycleSort()
    {
        var next = (WatchlistSortColumn)(((int)_sortColumnState.Value + 1) % 4);
        if (next == WatchlistSortColumn.Symbol) _sortAscState.Value = !_sortAscState.Value;
        _sortColumnState.Value = next;
        RebuildWatchlistDoc(preserveSelection: true);
    }

    public void CyclePreset()
    {
        _presetName = _presetName switch { "Default" => "ChartFocus", "ChartFocus" => "ScriptFocus", _ => "Default" };
        if (_presetName == "ChartFocus") { _topSplit.Ratio(0.28); _mainSplit.Ratio(0.75); }
        else if (_presetName == "ScriptFocus") { _topSplit.Ratio(0.35); _mainSplit.Ratio(0.40); _bottomTabs.SelectedIndex = 4; }
        else { _topSplit.Ratio(0.38); _mainSplit.Ratio(0.65); }
        PersistWorkspace();
    }

    public void ToggleConnection()
    {
        var next = _accountState.Value.Connection switch
        {
            ConnectionStatus.Connected => ConnectionStatus.Stale,
            ConnectionStatus.Stale => ConnectionStatus.Disconnected,
            _ => ConnectionStatus.Connected
        };
        _service.SetConnectionStatus(next, $"Connection switched to {next} via hotkey.");
    }

    public void OpenOrderDialog()
    {
        if (_modalOpen) return;
        _modalOpen = true;
        _activeOrderCts?.Cancel();
        _activeOrderCts?.Dispose();
        var orderCts = new CancellationTokenSource();
        _activeOrderCts = orderCts;

        string frozenSymbol = _selectedSymbolState.Value;
        InstrumentQuote? q = _quoteIndexBySymbol.TryGetValue(frozenSymbol, out int idx) ? _allQuotes[idx] : null;
        string clientOrderId = $"XA-{++_orderAttemptSeq}-{DateTimeOffset.UtcNow.Ticks}";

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
            if (submitting || orderCts.IsCancellationRequested) return;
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
                    var res = await _service.SubmitOrderAsync(req, orderCts.Token);
                    if (orderCts.IsCancellationRequested) return;
                    App.Post(() =>
                    {
                        if (orderCts.IsCancellationRequested) return;
                        statusState.Value = $"{res.Outcome}: {res.Message}";
                        if (res.Accepted)
                        {
                            _modalOpen = false;
                            dlg?.Close();
                        }
                        else
                        {
                            submitting = false;
                        }
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!orderCts.IsCancellationRequested)
                        App.Post(() => { statusState.Value = $"ERROR: {ex.Message}"; submitting = false; });
                }
            });
        });

        var cancelBtn = new Button("Cancel");
        cancelBtn.Click((_, _) =>
        {
            orderCts.Cancel();
            _modalOpen = false;
            dlg?.Close();
        });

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

    public async Task RunWithStreamAsync(CancellationToken ct)
    {
        // TUI-05/TUI-07: Subscribe to lossless dual channels BEFORE starting producer
        var sub = _service.SubscribeDual(quoteCapacity: 64);
        _sub = sub;
        _service.StartStreaming(_opts.UpdatesPerSecond);

        var sessionStart = DateTimeOffset.UtcNow;
        var flushTask = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                while (await timer.WaitForNextTickAsync(ct))
                {
                    _tracker.SamplePeak();

                    var elapsed = (DateTimeOffset.UtcNow - sessionStart).TotalSeconds;
                    if (_opts.WarmupSeconds > 0 && !_steadyStarted && elapsed >= _opts.WarmupSeconds)
                    {
                        var st = _service.GetProducerStats();
                        App.Post(() =>
                        {
                            if (!_steadyStarted)
                            {
                                _steadyStarted = true;
                                _tracker.BeginSteadyState(st.GeneratedQuoteUpdates, st.GeneratedQuoteBatches, sub.QuoteBatchesDropped, 0);
                            }
                        });
                    }

                    if (_opts.AutoExitAfterDuration && elapsed >= _opts.WarmupSeconds + _opts.DurationSeconds)
                    {
                        App.Post(() => RequestShutdown?.Invoke());
                        break;
                    }

                    // Drain available batches in the background, then marshal mutation onto the UI thread (TUI-06)
                    Dictionary<string, InstrumentQuote>? latestQuotes = null;
                    int drainedQuoteBatches = 0;
                    int drainedQuoteUpdates = 0;
                    while (sub.QuoteReader.TryRead(out var qBatch))
                    {
                        drainedQuoteBatches++;
                        drainedQuoteUpdates += qBatch.UpdatedQuotes.Count;
                        latestQuotes ??= new Dictionary<string, InstrumentQuote>(StringComparer.Ordinal);
                        foreach (var q in qBatch.UpdatedQuotes)
                            latestQuotes[q.Symbol] = q;
                    }

                    List<SimulationEvent>? controls = null;
                    while (sub.ControlReader.TryRead(out var ctrlEv))
                    {
                        controls ??= [];
                        controls.Add(ctrlEv);
                    }

                    if (latestQuotes is null && controls is null)
                        continue;

                    int batches = drainedQuoteBatches;
                    int quotes = drainedQuoteUpdates;
                    var capturedQuotes = latestQuotes;
                    var capturedControls = controls;

                    App.Post(() =>
                    {
                        long tApply = Stopwatch.GetTimestamp();
                        try
                        {
                            _tracker.RecordConsumedQuoteBatchesAndUpdates(batches, quotes);

                            if (capturedQuotes is not null)
                            {
                                ApplyQuotesOnUiThread(capturedQuotes);
                            }

                            if (capturedControls is not null)
                            {
                                foreach (var ev in capturedControls)
                                {
                                    _tracker.RecordConsumedControlEvent();
                                    ApplyControlOnUiThread(ev);
                                }
                            }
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

        try
        {
            await App.RunAsync(ct);
        }
        finally
        {
            await flushTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
    }

    public void ApplyQuotesOnUiThread(Dictionary<string, InstrumentQuote> latestQuotes)
    {
        bool isDefaultOrder = string.IsNullOrWhiteSpace(_filterState.Value)
            && _sortColumnState.Value == WatchlistSortColumn.Symbol
            && _sortAscState.Value;

        foreach (var q in latestQuotes.Values)
        {
            if (_quoteIndexBySymbol.TryGetValue(q.Symbol, out int idx))
            {
                _allQuotes[idx] = q;
            }
            if (isDefaultOrder && _rowModels.TryGetValue(q.Symbol, out var rm))
            {
                rm.Update(q);
            }
        }

        if (!isDefaultOrder)
        {
            RebuildWatchlistDoc(preserveSelection: true);
        }
    }

    public void ApplyControlOnUiThread(SimulationEvent ev)
    {
        switch (ev)
        {
            case AccountUpdatedEvent a:
                _accountState.Value = a.Account;
                break;
            case PositionsUpdatedEvent p:
                _positionsState.Value = p.Positions;
                SyncPositionsDoc();
                break;
            case OrdersUpdatedEvent o:
                _ordersState.Value = o.Orders;
                SyncOrdersDoc();
                break;
            case CandleTickEvent ct:
                var mgr = GetOrCreateCandleManager(ct.Symbol);
                mgr.ApplyTick(ct.Candle, ct.IsNewCandle);
                if (ct.Symbol == _selectedSymbolState.Value)
                    _chartVersionState.Value++;
                break;
            case ConnectionChangedEvent conn:
                _accountState.Value = _accountState.Value with { Connection = conn.Status };
                break;
            case ActivityLoggedEvent act:
                _activityLog.AppendLine($"[{act.Entry.TimestampUtc:HH:mm:ss}] [{act.Entry.Severity}] {act.Entry.Category}: {act.Entry.Message}");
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

    public void PersistWorkspace() =>
        new PhaseCWorkspaceConfig(_presetName, _showBottom, _mainSplit.Ratio, _visibleCandles, _selectedSymbolState.Value)
            .Save(_opts.WorkspaceConfigPath);

    public void Dispose()
    {
        _activeOrderCts?.Cancel();
        _activeOrderCts?.Dispose();
    }
}

public sealed class QuoteRowModel
{
    public static readonly BindingAccessor<string> SymbolAccessor =
        new("Sym", o => ((QuoteRowModel)o).Symbol, null!);
    public static readonly BindingAccessor<string> LastTextAccessor =
        new("Last", o => ((QuoteRowModel)o).LastText, null!);
    public static readonly BindingAccessor<string> ChgTextAccessor =
        new("Chg", o => ((QuoteRowModel)o).ChgText, null!);
    public static readonly BindingAccessor<string> VolTextAccessor =
        new("Vol", o => ((QuoteRowModel)o).VolText, null!);
    public static readonly BindingAccessor<string> StatusTextAccessor =
        new("St", o => ((QuoteRowModel)o).StatusText, null!);

    private string _symbol;
    private string _lastText = "";
    private string _chgText = "";
    private string _volText = "";
    private string _statusText = "";

    public QuoteRowModel(InstrumentQuote q)
    {
        _symbol = q.Symbol;
        Update(q);
    }

    public void Update(InstrumentQuote q)
    {
        LastText = q.LastPrice?.ToString($"F{q.PriceDecimals}") ?? (q.IsStale ? "STALE" : "N/A");
        ChgText = q.ChangePercent?.ToString("+0.00;-0.00;0.00") ?? "-";
        VolText = q.Volume.ToString("N0");
        StatusText = q.IsStale ? "STL" : (q.LastPrice is null ? "MIS" : "OK");
    }

    public string Symbol => BindingManager.Current.GetValue(this, ref _symbol, SymbolAccessor);

    public string LastText
    {
        get => BindingManager.Current.GetValue(this, ref _lastText, LastTextAccessor);
        set => BindingManager.Current.SetValue(this, ref _lastText, value, LastTextAccessor);
    }

    public string ChgText
    {
        get => BindingManager.Current.GetValue(this, ref _chgText, ChgTextAccessor);
        set => BindingManager.Current.SetValue(this, ref _chgText, value, ChgTextAccessor);
    }

    public string VolText
    {
        get => BindingManager.Current.GetValue(this, ref _volText, VolTextAccessor);
        set => BindingManager.Current.SetValue(this, ref _volText, value, VolTextAccessor);
    }

    public string StatusText
    {
        get => BindingManager.Current.GetValue(this, ref _statusText, StatusTextAccessor);
        set => BindingManager.Current.SetValue(this, ref _statusText, value, StatusTextAccessor);
    }
}
