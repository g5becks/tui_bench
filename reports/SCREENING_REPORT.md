# Phase A Screening Report (Deliverable 2)

**Date:** 2026-11-30  
**Environment:** macOS 27.2.1 (`osx-arm64`), Apple M5 (10 cores, 24 GiB RAM), .NET SDK `11.0.100`, `TERM=xterm-256color`, `COLORTERM=truecolor`.  
**Probe Harness:** `scripts/pty_harness.py` (real POSIX PTY, `120x40` initial -> `SIGWINCH` resize to `80x24` -> scripted key exit, answering `\x1b[6n` CPR and `\x1b[c` DA1 queries).

## 1. Phase A Minimum Working Probe Results (Verified)

All 15 probe projects (`candidates/probes/Probe.*`) compiled cleanly targeting `net11.0` with `.NET SDK 11.0.100`. Below are the exact observed PTY metrics from `results/raw/probes/*.json` and `*.screen.txt`:

| Candidate | Build `net11.0` | Exit Code | First Byte (s) | Total Bytes (2s) | Async Tick Visible | Resize (`80x24`) | Alt Screen Restored | Cursor Visible Restored | Mouse Modes Disabled | Clean Single-Key `'q'` Exit | Screening Decision |
|---|---|---:|---:|---:|---|---|---|---|---|---|---|
| **Hex1b 0.176.0** | Verified | `0` | 0.0328 | **4,847** | Verified (`Tick: 11`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **XenoAtom.Terminal.UI 3.12.0** | Verified | `0` | 0.1222 | 20,092 | Verified (`Tick: 16`) | Verified | Yes (`true`*) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **SharpConsoleUI 2.11.0** | Verified | `0` | 0.0587 | 22,443 | Verified (`Tick: 16`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **Terminal.Gui 2.6.0** | Verified | `0` | 0.1430 | 105,074 | Verified (`Tick: 9`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **Jumbee.Console 0.2.1** | Verified | `0` | 0.1875 | 10,386 | Verified (`Tick: 16`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **TUIKit 1.13.1** | Verified | `0` | 0.1391 | 22,769 | Verified (`Tick: 16`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ADVANCE** |
| **Ratatui.cs 0.3.3** | Verified | `0` | 0.2637 | 4,808 | Partial (`Tick: 1`*) | Verified | Yes (`true`) | Yes (`true`) | N/A (`[]`) | Yes | **ELIMINATED** |
| **Termina 0.17.1** | Verified | `0` | 0.1190 | 19,651 | Verified (`Tick: 16`) | Verified | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ELIMINATED** |
| **Spectre.Tui.App 0.14.0** | Verified | `0` | 0.1544 | 3,307 | Verified (`Tick: 16`) | Verified | Yes (`true`) | Yes (`true`) | N/A (`[]`) | Yes | **ELIMINATED** |
| **ConsoleForge 0.4.0** | Verified | `0` | 0.1991 | 17,429 | Verified (`Tick: 15`) | Verified | Yes (`true`) | Yes (`true`) | N/A (`[]`) | Yes | **ELIMINATED** |
| **Consolonia 12.1.4.18** | Verified* | `0` | 0.1782 | 8,668 | Verified (`Tick: 10`) | Partial (row repaint artifact) | Yes (`true`) | Yes (`true`) | Yes (`[]`) | Yes | **ELIMINATED** |
| **RazorConsole 1.0.0-alpha** | Verified | `0` | 0.1810 | 9,051 | Verified (`Tick: 15`) | Overflow (`>80 cols`) | Yes (`true`) | **FAILED (`false`)** | N/A (`[]`) | Button Enter | **ELIMINATED** |
| **TerminalNinja 1.5.0** | Verified | `0` | 0.1645 | 2,351 | Verified (`Tick: 15`) | Unverified (`ToString` rows) | No alt screen | **FAILED (`false`)** | **FAILED (`1003, 1006` left on)** | Yes | **ELIMINATED** |
| **SageTUI 0.9.10 (F#)** | Verified | **143 (timeout)** | 0.1499 | 7,126 | Verified (`Tick: 15`) | Verified | **FAILED** (on timeout) | **FAILED** | **FAILED (`1000,1002,1006` left on)** | **FAILED** (requires `\r` due to `ICANON`) | **ELIMINATED** |
| **Spectre.Console 0.57.2** | Verified | `0` | 0.1404 | 41,900 | Verified (`Tick: 16`) | Verified | No alt screen | Yes (`true`) | N/A | Yes | **Baseline Only** |

### Important Empirical Findings from Phase A Probes

1. **XenoAtom Startup Sequence Interleaving (Observed):** In `results/raw/probes/xenoatom_raw.cast`, `XenoAtom.Terminal` emitted `\x1b[?` followed immediately by `\x1b[?u\x1b[c` and then `1049h`, splitting the `\x1b[?1049h` enter-alternate-screen CSI sequence around capability queries. Exit cleanly emitted `\x1b[?1049l`. Also `State<T>` mutations must be marshaled onto the UI thread (`app.Post(...)`); background mutations do not trigger UI redraws directly.
2. **Terminal.Gui v2 Byte Volume (Observed):** `Probe.TerminalGui` emitted **105,074 bytes** over 2 seconds (21.7× Hex1b's 4,847 bytes and 5.2× XenoAtom's 20,092 bytes) for a 5-row table ticking at 10 Hz. We will investigate whether this comes from `tableView.Update()` invalidating the whole frame or `Terminal.Gui`'s ANSI output diffing in Phase B.
3. **SharpConsoleUI Capability Probe Blocking (Observed):** When the PTY harness did not answer `\x1b[6n` (CPR) around its `👨‍👩‍👧‍👦` grapheme-width probe, `SharpConsoleUI` blocked for `1.0002s` before rendering. Once the PTY answered `\x1b[6n`, first-byte time dropped to `58.7 ms` and rendering succeeded cleanly.
4. **TerminalNinja Terminal Corruption (Failed Check):** `TerminalNinja 1.5.0` hid the cursor and enabled mouse tracking modes `1003` and `1006`, then exited cleanly (`exit_code: 0`) **without** re-showing the cursor or disabling mouse tracking, leaving the user's shell unusable. Additionally, `DataGridTextColumn.Binding` rendered `InstrumentQuote.ToString()` rather than property values in code-behind usage.
5. **RazorConsole Cursor Leak & Resize Overflow (Failed Check):** `RazorConsole` did not emit `\x1b[?25h` on `Lifetime.StopApplication()`, leaving the terminal cursor hidden. Its `SpectreTable` also clipped/overflowed right past 80 columns after resize.
6. **SageTUI macOS `termios` Raw-Mode Defect (Failed Check):** In `results/raw/probes/sage_raw2.cast`, `SageTUI 0.9.10` echoed `'q'` back to the screen and ignored it until `\r` (`ENTER`) was sent (`Probe.SageTUI_nl.json` exited `0` immediately after `ENTER`), proving canonical line-buffering (`ICANON`) + `ECHO` remained active on `osx-arm64`.
7. **Consolonia Build & Rendering Friction (Observed):** `Consolonia 12.1.4.18` bundles `Avalonia.BuildServices` whose `AvaloniaStatsTask` failed with `UnauthorizedAccessException` in sandboxed builds until `UsedAvaloniaProducts=` was cleared; `ModernDarkTheme` threw `XamlLoadException` without compiled XAML; code-behind `StackPanel` updates left partial text (`84 62`) after resize.

## 2. Advancing vs Eliminated Decisions

### Advancing to Phase B (6 Candidates)
1. **Terminal.Gui v2 (`2.6.0`)** — Mature ecosystem, virtualized `TableView` (`ITableSource`), `GraphView`, `TextView` + `TextMateSharp`, full dialog/menu/window stack.
2. **XenoAtom.Terminal.UI (`3.12.0`)** — Zero heavy core dependencies, BSD-2-Clause, reactive `State<T>` bindings, `DataGridControl`, `CodeEditor` (`TextMateSharp`), `Canvas`/charts, `CommandPalette`, `TerminalAppDriver` test harness.
3. **SharpConsoleUI (`2.11.0`)** — Desktop-like overlapping windows with per-window async threads, `TableControl`, `MultilineEditControl`, `CanvasControl`, `LineGraph`/`BarGraph`/`Sparkline`.
4. **Hex1b (`0.176.0`)** — Declarative React/Flutter-style widget reconciliation, lowest PTY bandwidth (`4,847 B`), built-in `Responsive` / `Splitter` / `Table` / `Form` / `WindowPanel` / `KgpImage` / `Sixel`, strong headless testing (`Hex1bTerminal`).
5. **Jumbee.Console (`0.2.1`)** — Native C# retained-mode GUI with `DataTable`, `CodeEditor` / `MultiTabCodeEditor`, `Canvas` (Braille/HalfBlock/Quadrant), `Plot` (`ConsolePlot.CandleSeries`), `SplitPanel`, `10,386 B` probe output.
6. **TUIKit (`1.13.1`)** — Zero-dependency `net10.0` library with `DataTable<T>` + `DataTableLoader<T>`, `TextEditor` (find/replace/undo/redo), `BrailleCanvas`, `ColumnChart`, `Form` validation/dirty tracking, `CommandPaletteModal`, `HeadlessBackend`.

### Eliminated in Phase A (with Rationale)
- **TerminalNinja (`1.5.0`)**: Failed terminal state restoration (cursor hidden + mouse modes `1003`/`1006` left enabled on exit); immature `DataGrid` binding.
- **SageTUI (`0.9.10`)**: Failed single-key input on macOS PTY (`ICANON`/`ECHO` not disabled); F#-centric API adds unnecessary friction for a C# codebase.
- **RazorConsole (`0.7.0` / `1.0.0-alpha`)**: Failed cursor restoration on exit; pulls full ASP.NET Core Blazor stack; lacks data-grid virtualization, splitters, and code editor.
- **Consolonia (`12.1.4.18`)**: Heavy Avalonia 12 + XAML build tooling burden; `net8.0` TFM; incomplete code-behind resize repaint; lacks built-in terminal charting/editing primitives.
- **Ratatui.cs (`0.3.3`)**: Ships native Rust FFI shared libraries across 8 RIDs with minimal C# wrapper docs (3 types), manual native disposal, missing GitHub LICENSE file, and no C# forms/virtualized data-grid/editor ergonomics.
- **Termina (`0.17.1`)**: Lacks built-in `Table`/`DataGrid`, split-pane workspace, candlestick canvas, and syntax-highlighted code editor (designed for streaming LLM/agent CLIs).
- **Spectre.Tui (`0.14.0`)**: Explicitly experimental/under construction; lacks layout containers, splitters, dialogs, forms, and mouse support.
- **ConsoleForge (`0.4.0`)**: Too early/minimal widget set (no virtualized grid, splitters, charts, or mouse support).
- **Mire (`0.8.0`), ConsoleMonster (`3.0.2`), ConsoleFramework (`0.0.3`), Terminal.Gui.Elmish, FsSpectre**: F#-only, CLI/PowerShell-focused, or dormant (2020–2024).
- **Spectre.Console (`0.57.2`)**: Confirmed unsuitable as a persistent TUI (`41,900 B` full redraws in `Live`, no alt-screen/focus/mouse/layout tree); retained solely as CLI baseline.
