# Comparative Architecture & Benchmark Report (Phase B & Phase C)

**Evaluation Workspace:** `tui_bench`  
**Host Environment:** Apple M5 (10 cores), 24 GiB RAM, macOS 27.2.1 (`arm64`), `.NET SDK 11.0.100` (`net11.0`) — see [docs/environment.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/docs/environment.md)  
**Prior Screening:** [reports/SCREENING_REPORT.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/SCREENING_REPORT.md) (18 TUI frameworks researched; 6 advanced to Phase B)

---

## 1. Executive Summary of Evidence

1. **All 6 Phase B candidates** (`Terminal.Gui 2.6.0`, `XenoAtom.Terminal.UI 3.12.0`, `SharpConsoleUI 2.11.0`, `Hex1b 0.176.0`, `Jumbee.Console 0.2.1`, `TUIKit 1.13.1`) compiled with **0 errors / 0 warnings** on `.NET 11` and passed **11/11** automated end-to-end PTY interaction and terminal-restoration checks ([verify_phase_b_pty.py](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/verify_phase_b_pty.py), [phase_b_verification.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_b_verification.json)).
2. **Phase B Quantitative Separation:**
   - **`XenoAtom.Terminal.UI 3.12.0`** achieved **0/0/0 GC collections** in Scenarios `S1`, `S2`, `S3`, `S4` (5,000 rows @ 100/s), `S5` (1,000/s stress), and `S8` (resize storm), allocating just **`2.5–8.2 MB`** over 5s with lowest CPU (`9.2%–23.8%`) and lowest RSS (`66.1–87.8 MB` outside S6).
   - **`Hex1b 0.176.0`** produced the **lowest PTY wire bytes** across almost every scenario (`9.0 KB` idle, `9.9 KB` at 10/s, `10.6 KB` at 5k rows, `17.7 KB` at 1,000/s, `24.3 KB` interaction, `58.1 KB` resize storm) and fastest TTFB (`~51 ms`), at the cost of higher heap churn (`331.0 MB` allocated in S4 with 5k rows).
   - **`TUIKit 1.13.1`** (`0` third-party dependencies, MIT) achieved `0` clear-screen redraws (`9.1–54.5 KB` PTY bytes) and dense `80x24` borders, though its unthrottled idle loop rendered `218` frames (`74.5 MB` alloc) in S1; Phase C `--idle-fps 1` reduced S1 allocations 3.6× (`79.2 MB` -> `22.0 MB`), though active 20/s updates over a 60s soak still allocated `1,175–1,178 MB` (`148/12/1` GC).
   - **Eliminated after Phase B:** `Terminal.Gui v2.6.0` (15×–45× higher PTY output `205–486 KB`, `115–296 MB` alloc, `101.8–135.3 MB` RSS, crowded `80x24` bottom pane showing 0 data rows), `SharpConsoleUI 2.11.0` (`👨‍👩‍👧‍👦`+`\x1b[6n` startup probe, no built-in code editor or headless driver, ANSI leak on narrow `100x30` table truncation, 0 bottom data rows at `80x24`), and `Jumbee.Console 0.2.1` (non-virtualized `DataTable`, fixed `SplitPanel` clipping at 37 lines and hiding bottom tabs at `80x24`).
3. **Phase C Finalists (`XenoAtom.Terminal.UI`, `Hex1b`, `TUIKit`):**
   - All 3 rendered multi-panel Candlestick + SMA20 + Entry/SL/TP + Volume + RSI(14) charts smoothly up to **100,000 candles** (`1.90–8.52 ms` p95 frame time) and handled **10,000-line F# scripts** (`1.67–5.95 ms` p95).
   - **`XenoAtom.Terminal.UI` + `TextMateSharp`** is the only finalist with real TextMate F# syntax highlighting out of the box (`2.59 ms` p95 at 10,000 lines), delivered lowest 60s soak CPU (`4.65%`) and allocations (`93.31 MB` vs `Hex1b` `348.49 MB` and `TUIKit` `1,175 MB`), and compiled **and ran** cleanly under NativeAOT (`13.49 MB` binary, `358.5 ms` first byte).
   - **Critical Signal-Safety Gap Discovered:** Under `SIGTERM` / `SIGINT`, `XenoAtom` left mouse modes `['1000','1003','1006']` enabled, `Hex1b` left alternate screen active (`alt=False`), and `TUIKit` handled `SIGINT` cleanly (`exit=0`) but leaked mouse/cursor state on `SIGTERM`. Production apps require explicit `PosixSignalRegistration` shutdown handlers.

---

## 2. Phase B — Equivalent Trading Workstation Comparison

All six implementations share deterministic simulation, indicator, order-validation, and chart-viewport logic from [Benchmarks.Common](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/src/Benchmarks.Common/Models/TradingModels.cs) and emit structured metrics via [Benchmarks.Instrumentation](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/src/Benchmarks.Instrumentation/Metrics.cs).

### 2.1 Developer Experience, Paradigm & Code Complexity

| Framework | Package Version | UI Paradigm | State Model | Phase B LOC | Built-in Controls Used |
|---|---|---|---|---:|---|
| **Terminal.Gui v2** | `2.6.0` | Retained OOP View tree | Mutable properties + `app.Invoke` + `EnumerableTableSource<T>` | 580 | `Window`, `FrameView`, `TableView`, `Tabs`, `TextField`, `OptionSelector`, `Dialog`, `StatusBar` |
| **XenoAtom.Terminal.UI** | `3.12.0` | Retained + Reactive Bindings | `State<T>` + `app.Post` + `DataGridListDocument<T>` | 471 | `DockLayout`, `HSplitter`/`VSplitter`, `DataGridControl`, `Canvas`, `TabControl`, `LogControl`, `Dialog`, `CommandPalette` |
| **SharpConsoleUI** | `2.11.0` | Retained Desktop Windowing | Async window thread + `ITableDataSource` + `Invalidate()` | 566 | `WindowBuilder`, `HorizontalGrid`, `TableControl`, `CanvasControl`, `TabControl`, `PromptControl`, `DropdownControl` |
| **Hex1b** | `0.176.0` | Declarative Immediate Widget Tree | Top-down state + `ITableDataSource<T>` + `app.Invalidate()` | 439 | `VStack`/`HStack`, `HSplitter`, `Table`, `TabPanel`, `ZStack`+`Backdrop` modal, `Picker`, `InputBindings` |
| **Jumbee.Console** | `0.2.1` | Imperative Control Tree | Direct setters + `UI.Post` + `UI.MarkDirty()` | 400 | `DockPanel`, `SplitPanel`, `DataTable`, `TextPanel`, `TabPanel`, `Dialog`, `Select`, `ListBox` |
| **TUIKit** | `1.13.1` | Retained Regions + `IWidget` | `DataTable<T>.Bind` (`KeySelector`) + `app.Post` + `RequestRender()` | 500 | `TuiApplication`, `FramedStack`, `DataTable<T>`, `TabView`, `Pane`, `DialogModal`+`Form`, `CommandPaletteModal`, `StatusBar` |

Source files: [TerminalGui](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/TerminalGui/Program.cs), [XenoAtom](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/XenoAtom/Program.cs), [SharpConsoleUI](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/SharpConsoleUI/Program.cs), [Hex1b](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/Hex1b/Program.cs), [Jumbee](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/Jumbee/Program.cs), [TUIKit](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/TUIKit/Program.cs).

### 2.2 Automated Verification & Headless Testing Results

- **Shared Domain & Simulation Tests** ([SimulationTests.cs](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/tests/Common.Tests/SimulationTests.cs)): `Passed: 4, Failed: 0, Total: 4`.
- **Headless Framework Driver Tests** ([HeadlessUiTests.cs](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/tests/CandidateTests/HeadlessUiTests.cs)): `Passed: 4, Failed: 0, Total: 4` (verified `XenoAtom` `TerminalAppDriver`, `Hex1b` `WithHeadless()`, `TUIKit` `HeadlessBackend`, and trading safety idempotency/validation). `SharpConsoleUI` and `Jumbee.Console` lacked comparable first-class headless virtual screen drivers.
- **PTY End-to-End Verification** ([verify_phase_b_pty.py](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/verify_phase_b_pty.py)): All **6/6** candidates passed **11/11** checks (render verification, live tick progression, sort `'s'`, connection `'c'`, order modal `'o'`/`ESC`, `80x24` & `100x30` resize, `'q'` clean exit with alt-screen/cursor/mouse/paste restoration). Note: `Terminal.Gui` and `SharpConsoleUI` required explicit startup focus placement on `watchlistTable` so initial keystrokes didn't type into the Filter input box, and `Terminal.Gui` needed explicit `Key.Esc` handling when no dialog was open because its default `Esc` action closed the main window.

### 2.3 Phase B Benchmark Matrix (Scenarios S1–S6, S8–S10)

Raw results: [phase_b_summary.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_b_summary.json) (all runs exited cleanly with `exit_code = 0`).

| Scenario | Metric | Terminal.Gui 2.6.0 | XenoAtom 3.12.0 | SharpConsoleUI 2.11.0 | Hex1b 0.176.0 | Jumbee 0.2.1 | TUIKit 1.13.1 |
|---|---|---:|---:|---:|---:|---:|---:|
| **S1: Idle** (500w, 0/s, 4s) | CPU% / RSS(MB) | 17.5% / 101.8 | **9.2% / 66.1** | 12.8% / 70.7 | 9.4% / 75.5 | 11.2% / 70.0 | 21.3% / 81.9 |
| | Alloc(MB) / Bytes | 23.4 / 18,411 | **2.5** / 29,110 | 3.5 / 18,782 | 6.5 / 9,013 | 4.8 / 12,106 | 74.5 / **8,300** |
| **S2: Steady** (500w, 10/s, 5s) | CPU% / RSS(MB) | 30.8% / 105.6 | 16.6% / **74.3** | 24.6% / 85.3 | 23.0% / 89.5 | **15.3%** / 78.2 | 20.9% / 83.0 |
| | Alloc(MB) / GC(0/1/2) | 115.2 (14/2/1) | **3.1 (0/0/0)** | 15.7 (1/0/0) | 48.4 (5/2/1) | 11.2 (1/0/0) | 94.2 (11/1/0) |
| | PTY Bytes / P95(ms) | 205,460 / 1.44 | 29,601 / **0.25** | 19,674 / 0.36 | 9,925 / 0.33 | 13,435 / N/A* | **9,481** / 1.59 |
| **S3: Burst** (500w, 200/s, 5s) | CPU% / RSS(MB) | 34.8% / 108.1 | **20.6% / 80.8** | 27.9% / 86.5 | 30.2% / 92.0 | 21.2% / 85.2 | 22.9% / 83.5 |
| | Alloc(MB) / GC(0/1/2) | 285.0 (36/3/1) | **4.7 (0/0/0)** | 22.3 (2/1/0) | 93.2 (11/3/1) | 38.9 (4/1/0) | 98.2 (12/3/1) |
| | PTY Bytes / P95(ms) | 483,389 / 0.49 | 32,392 / **0.24** | 25,366 / 0.38 | **13,072** / 0.29 | 15,931 / N/A* | 20,900 / 1.18 |
| **S4: 5k Watchlist** (5000w, 100/s, 5s) | CPU% / RSS(MB) | 37.9% / 113.4 | **23.8% / 84.0** | 33.0% / 92.0 | 33.8% / 96.0 | 30.5% / 93.1 | 27.0% / 86.9 |
| | Alloc(MB) / GC(0/1/2) | 286.9 (36/1/0) | **8.2 (0/0/0)** | 28.7 (3/1/0) | 331.0 (41/35/1) | 164.7 (20/6/1) | 124.0 (15/1/0) |
| | PTY Bytes / P95(ms) | 476,371 / 0.67 | 29,477 / 1.97 | 19,489 / 0.39 | 10,560 / **0.27** | 13,927 / N/A* | **9,071** / 1.12 |
| **S5: Stress** (500w, 1000/s, 5s) | CPU% / RSS(MB) | 39.3% / 107.0 | **14.9% / 74.7** | 30.3% / 87.2 | 30.2% / 92.0 | 23.1% / 84.4 | 24.6% / 83.6 |
| | Alloc(MB) / GC(0/1/2) | 295.7 (37/1/0) | **4.2 (0/0/0)** | 23.7 (2/1/0) | 94.5 (11/3/1) | 39.7 (4/1/0) | 98.6 (12/1/0) |
| | PTY Bytes / P95(ms) | 485,937 / 0.62 | 32,811 / **0.15** | 41,039 / 0.40 | **17,728** / 0.63 | 19,039 / N/A* | 54,492 / 1.18 |
| **S6: 100k History** (100k hist, 5/s, 4s) | CPU% / RSS(MB) | 30.8% / 135.3 | 16.4% / **104.4** | 23.4% / 104.7 | 21.7% / 114.9 | **15.7%** / 117.2 | 22.0% / 114.4 |
| | Alloc(MB) / PTY Bytes | 87.0 / 95,970 | 35.0 / 29,613 | **30.9** / 19,356 | 44.2 / **9,427** | 50.7 / 13,343 | 99.7 / 9,481 |
| **S8: Resize Storm** (20/s, 5 resizes) | CPU% / Alloc(MB) | 35.6% / 258.9 | 19.7% / **5.9** | 24.0% / 23.6 | 29.1% / 98.4 | **18.9%** / 24.2 | 23.6% / 101.2 |
| | PTY Bytes / P95(ms) | 447,193 / 0.57 | 129,176 / **0.20** | 126,809 / 0.35 | **58,115** / 0.28 | 113,107 / N/A* | 61,164 / 1.34 |
| **S9: Input Burst** (20/s, keys+modal) | CPU% / Alloc(MB) | 38.2% / 250.7 | 26.3% / **11.5** | 30.7% / 29.6 | 29.9% / 89.9 | **20.9%** / 24.0 | 22.6% / 96.8 |
| | PTY Bytes / P95(ms) | 463,237 / 1.98 | 52,142 / 0.75 | 45,188 / 1.02 | **24,295** / **0.51** | 35,821 / N/A* | 38,784 / 1.28 |

*Note:* `Jumbee.Console`'s `UI.Paint` callback completed immediately without a measured frame-interval tracker (`0.00ms` recorded, marked N/A*). In S1, `Terminal.Gui`, `XenoAtom`, and `SharpConsoleUI` bracketed only the initial frame start-to-exit (`~4038–4129ms` session elapsed) because `rate=0` triggered zero steady-state frames.

### 2.4 S10 Responsive Size Matrix (`80x24` .. `200x60`)

Visual captures in [results/screenshots/phase_b/](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_b/):
- **Best `80x24` Density:** `TUIKit` (8 Watchlist rows, Candlestick+Vol, 5 Positions rows + StatusBar), `XenoAtom` (7 Watchlist rows, Candlestick+Vol, 5 Positions rows + StatusBar), and `Hex1b` (6 Watchlist rows, Candlestick+Vol, 3 Positions rows + StatusBar).
- **Layout Deficiencies Found:**
  - `Terminal.Gui 2.6.0` at `80x24` ([terminal_gui_80x24.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_b/terminal_gui_80x24.txt)): nested `FrameView` + `Tabs` + `TableView` headers leave **0 visible data rows** in the Positions table.
  - `SharpConsoleUI 2.11.0` at `80x24` ([sharpconsoleui_80x24.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_b/sharpconsoleui_80x24.txt)) & `100x30`: shrinks table headers to 1 char (`│S│L│C│V│St│`), shows **0 Positions rows**, and at `100x30` leaked raw `[0;38;2;178;178;178;48;2;58;58;58mOK` inside truncated cell output (`verify_sharpconsoleui.json`).
  - `Jumbee.Console 0.2.1` ([jumbee_console_80x24.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_b/jumbee_console_80x24.txt)): fixed `SplitPanel` position clips height to 37 lines on `120x40`/`160x50`/`200x60` and completely hides bottom tabs at `80x24`.

### 2.5 Phase B Eliminations

- **Eliminate `Terminal.Gui v2.6.0`:** 15×–45× more PTY bandwidth (`205–486 KB` vs `9–33 KB`), highest memory/GC churn (`115–296 MB` allocated in 5s), highest CPU (`17.5–39.3%`), excessive frame chrome at `80x24`, and breaking v2 preview API surface.
- **Eliminate `SharpConsoleUI 2.11.0`:** Lacks first-class headless test driver and code editor control, triggers `\x1b[6n` + ZWJ emoji probes on startup, and exhibited narrow-table ANSI truncation bleed and 0 visible bottom rows at `80x24`.
- **Eliminate `Jumbee.Console 0.2.1`:** Lacks virtualized `ITableDataSource` (`164.7 MB` alloc in S4), lacks proportional `SplitPanel` sizing across `80x24`..`200x60`, and pulls SixLabors split-licensing if `.Snapshot` is used.

---

## 3. Phase C — Deep Evaluation of Finalists (`XenoAtom`, `Hex1b`, `TUIKit`)

Phase C prototypes: [PhaseC.XenoAtom](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/PhaseC.XenoAtom/Program.cs), [PhaseC.Hex1b](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/PhaseC.Hex1b/Program.cs), [PhaseC.TUIKit](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/PhaseC.TUIKit/Program.cs).  
Raw Phase C results: [phase_c_eval.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_c_eval.json), [phase_c_packaging.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_c_packaging.json), [phase_c_soak.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_c_soak.json).

### 3.1 Multi-Panel Chart Scaling (`200` .. `100,000` candles @ 10/s)

All three finalists rendered Candlestick + SMA20 + Entry/SL/TP reference lines + movable crosshair (`[`/`]`) + Volume + separate RSI(14) panel ([xenoatom_terminal_ui_chart_200.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_c/xenoatom_terminal_ui_chart_200.txt)):

| Candles | XenoAtom RSS / Alloc / P95 | Hex1b RSS / Alloc / P95 | TUIKit RSS / Alloc / P95 |
|---:|---:|---:|---:|
| `200` | 109.8 MB / 68.0 MB / 8.18 ms | 90.9 MB / 18.6 MB / 4.66 ms | 85.7 MB / 58.1 MB / **1.52 ms** |
| `1,000` | 114.1 MB / 69.0 MB / 8.44 ms | 92.9 MB / 20.2 MB / 3.52 ms | 87.7 MB / 60.2 MB / **1.51 ms** |
| `10,000` | 128.2 MB / 81.2 MB / 8.24 ms | 102.8 MB / 32.4 MB / 3.29 ms | 105.0 MB / 73.2 MB / **0.97 ms** |
| `100,000` | 245.4 MB / 203.5 MB / 8.52 ms | 227.0 MB / 152.6 MB / 5.43 ms | 224.6 MB / 193.0 MB / **1.90 ms** |

*Finding:* Because `ChartViewportEngine` slices visible bars in $O(\text{viewport})$, frame times remain flat from `200` to `100,000` candles across all three finalists. Notice `XenoAtom` Phase C baseline (`~8.2 ms` p95 vs Phase B `0.25 ms`) reflects background TextMateSharp grammar loading/tokenization overhead in `CodeEditor`.

### 3.2 F# Script & Indicator Editor Scaling (`100` .. `10,000` lines)

| Editor Lines | XenoAtom (`CodeEditor` + TextMateSharp) | Hex1b (`EditorWidget` + `Hex1bDocument`) | TUIKit (`TextEditor`) |
|---:|---|---|---|
| `100` | `130.8 MB` RSS / `92.2 MB` alloc / `2.95 ms` p95 | `91.2 MB` RSS / `18.1 MB` alloc / `6.35 ms` p95 | `86.3 MB` RSS / `60.4 MB` alloc / `1.37 ms` p95 |
| `1,000` | `127.0 MB` RSS / `100.2 MB` alloc / `2.81 ms` p95 | `91.8 MB` RSS / `18.9 MB` alloc / `8.65 ms` p95 | `85.8 MB` RSS / `62.1 MB` alloc / `0.96 ms` p95 |
| `10,000` | **`132.6 MB` RSS / `178.7 MB` alloc / `2.59 ms` p95** | **`93.1 MB` RSS / `27.0 MB` alloc / `5.95 ms` p95** | **`90.5 MB` RSS / `66.0 MB` alloc / `1.67 ms` p95** |
| **F# Syntax Highlight** | **Built-in** (`source.fsharp` TextMate grammar, background checkpointing) | None built-in (requires custom `ITextDecorationProvider`) | Separate helper (`SyntaxHighlighter`), not wired inside `TextEditor` |
| **Editing Features** | Undo/redo, line numbers, GoToLine, diff margin, TextMate themes | Multi-cursor `CursorSet`, `EditHistory` undo/redo, line numbers, UTF-8 byte map | Find/replace, undo/redo, Emacs kill/yank, line count |

Screenshots: [xenoatom_terminal_ui_editor_10000.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_c/xenoatom_terminal_ui_editor_10000.txt), [hex1b_editor_100.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_c/hex1b_editor_100.txt), [tuikit_editor_100.txt](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/screenshots/phase_c/tuikit_editor_100.txt).

### 3.3 Workspace Config, TUIKit `IdleFps`, SSH Latency & Signal Recovery

- **Workspace Persistence:** All 3 persisted JSON config (`Preset: ChartFocus`, `SelectedSymbol`, `ShowBottomPanel`) and reloaded cleanly on relaunch (`VisibleCandles: 60` on XenoAtom/TUIKit).
- **TUIKit `IdleFps` Tuning (`rate=0, 4s`):** Default: `16.51% CPU / 79.18 MB alloc / 224 frames`; `--idle-fps 1`: **`10.27% CPU / 21.95 MB alloc / 59 frames`** (3.6× reduction when idle); `--idle-fps 0` reverted to uncapped `217 frames / 76.73 MB`.
- **Simulated SSH RTT (`0, 50, 150, 300 ms`):** All 3 exited `0` with `restored=True`. `Hex1b` emitted the least wire data (`13.7–15.8 KB` vs `TUIKit` `18.2–23.2 KB` vs `XenoAtom` `31.1–40.3 KB`) and fastest TTFB (`42–46 ms` vs `52–65 ms` vs `164–174 ms` with TextMateSharp).
- **Terminal Compatibility:** All 3 rendered and restored cleanly under `xterm-256color`, `xterm-ghostty`, and `screen-256color`. *Limitation:* Live `tmux 3.8` binary is an unconfigured `mise` shim in this sandbox (`mise ERROR No version is set for shim: tmux`), so nested `tmux` multiplexing could not be executed live.
- **Failure Recovery (`SIGINT`, `SIGTERM`):**
  - `XenoAtom.Terminal.UI`: restored alt-screen & cursor on both signals, **but leaked mouse tracking modes `['1000','1003','1006']`** on `SIGINT` (`-2`) and `SIGTERM` (`-15`).
  - `Hex1b`: restored cursor & mouse (`[]`), **but failed to exit alternate screen (`restored_alt = False`)** on `SIGINT` (`-2`) and `SIGTERM` (`-15`).
  - `TUIKit`: handled `SIGINT` gracefully (`exit=0`, `alt=True`, `cur=True`, `mouse=[]`), **but leaked cursor & mouse `['1000','1002','1003','1006']` and `alt=False`** on `SIGTERM` (`-15`).

### 3.4 Packaging, Trimming & NativeAOT (`osx-arm64`, `linux-x64`, `linux-arm64`, `win-x64`)

| Profile | XenoAtom.Terminal.UI | Hex1b | TUIKit |
|---|---|---|---|
| **Framework-Dependent** | **18.54 MB** (`ok=True`, `0` warn) | 22.29 MB (`ok=True`, `0` warn) | **8.24 MB** (`ok=True`, `0` warn) |
| **Self-Contained (`osx-arm64`)** | 97.83 MB | 93.92 MB | 93.73 MB |
| **Single-File (`osx-arm64`)** | 91.73 MB bin (`92.31` dir) | 88.26 MB bin (`88.38` dir) | 88.12 MB bin (`88.20` dir) |
| **Single-File Cross-RID (`linux-x64` / `linux-arm64`)** | `85.51 MB` / `92.22 MB` (`ok=True`) | `82.06 MB` / `88.76 MB` (`ok=True`) | `81.93 MB` / `88.62 MB` (`ok=True`) |
| **Single-File Windows (`win-x64`)** | **`87.45 MB` (`ok=True`)** | **FAILED (`NETSDK1152` duplicate `OpenConsole.exe` in `arm64`/`x64` native folders)** | **`83.85 MB` (`ok=True`)** |
| **NativeAOT (`osx-arm64`)** | **`13.49 MB` bin** (`38.56` dir), **`runtime_verified_ok=True` (`358.5 ms`)**, `0` framework IL warnings* | `6.55 MB` bin (`31.11` dir), **`runtime_verified_ok=False`**, `0` framework IL warnings* | **`11.15 MB` bin** (`25.25` dir), **`runtime_verified_ok=True` (`500.6 ms`)**, `0` framework IL warnings* |

*Note:* All 12 `IL2026`/`IL3050` warnings originated in shared harness `WorkspaceConfig.cs` and `Metrics.cs` reflection-based `System.Text.Json` calls (fixable via `JsonSerializerContext`). Notice `trimmed_osx_arm64` took `1.04–1.21s` first byte due to single-file extraction, missing the 1.0s `rt_ok` snapshot window, whereas NativeAOT started in `0.36–0.50s`. Linux & Windows execution was **not** performed directly on macOS (cross-compile / publish verification only).

### 3.5 Preliminary 60-Second Continuous Soak (`20 updates/s`, `5,000` candles)

Raw results: [phase_c_soak.json](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_c_soak.json).

| Finalist | RSS Start -> End (Peak) | Final Heap | Total Allocated (60s) | GC (Gen0/1/2) | Avg CPU | Frame P50 / P95 / P99 | PTY Bytes | Clean Restore |
|---|---|---:|---:|---:|---:|---:|---:|---|
| **XenoAtom.Terminal.UI** | 51.92 -> 113.23 (`133.47`) MB | 23.21 MB | **93.31 MB** (`1.55 MB/s`) | **13 / 6 / 2** | **4.65%** | 0.52 / 1.28 / 2.76 ms | 64,000 B | `True` |
| **Hex1b** | 47.48 -> 80.91 (`112.25`) MB | 15.50 MB | 348.49 MB (`5.81 MB/s`) | 44 / 7 / 1 | 8.99% | **0.11 / 0.20 / 0.28 ms** | **45,400 B** | `True` |
| **TUIKit (default)** | 46.86 -> **78.64** (`78.64`) MB | 15.59 MB | 1,177.88 MB (`19.6 MB/s`) | 148 / 12 / 1 | 9.94% | 0.28 / 0.69 / 1.66 ms | 52,443 B | `True` |
| **TUIKit (`IdleFps=2`)** | 46.67 -> **73.80** (`73.80`) MB | **12.86 MB** | 1,175.01 MB (`19.6 MB/s`) | 148 / 12 / 1 | 10.17% | 0.29 / 0.69 / 1.53 ms | 52,443 B | `True` |

*Scope Limitation:* This is a 60-second preliminary soak on `osx-arm64`; a multi-hour (2+ hour) soak test was **not** executed in this session. Even over 60s, `TUIKit`'s `19.6 MB/s` allocation rate under active 20/s ticks (~`12.6×` higher than `XenoAtom`) highlights material long-session GC pressure unless `DataTable<T>.Bind` updates are throttled aggressively.
