# V2 Final Architectural Recommendation

> [!NOTE]
> Supersedes provisional baseline [`FINAL_RECOMMENDATION.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/FINAL_RECOMMENDATION.md) with equal-footing V2 evidence incorporating all fixes from [`TUI_INDEPENDENT_CODE_REVIEW.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/TUI_INDEPENDENT_CODE_REVIEW.md). Full benchmark tables and test matrices are in [`V2_COMPARATIVE_REPORT.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/V2_COMPARATIVE_REPORT.md).

## 1. Executive Decision

**Adopt `XenoAtom.Terminal.UI` (`3.12.0`) as the primary .NET 11 Terminal UI foundation**, with **`Hex1b` (`0.176.0`)** retained as the clean backup only if your architecture prioritizes pure functional virtual-DOM composition over steady-state GC allocation efficiency and native TextMate F# editing.

- **Baseline Swing Trading Profile:** `V2.XenoAtom` **9.052** vs `V2.TUIKit` **8.086** vs `V2.Hex1b` **8.122**
- **Remote SSH Profile:** `V2.XenoAtom` **9.010** vs `V2.TUIKit` **8.096** vs `V2.Hex1b` **8.086**
- **F# Scripting & NativeAOT Profile:** `V2.XenoAtom` **9.104** vs `V2.Hex1b` **8.056** vs `V2.TUIKit` **8.032**

## 2. Why `XenoAtom.Terminal.UI` Still Wins After Closing Every Parity Gap

When `V2.XenoAtom`, `V2.Hex1b`, and `V2.TUIKit` were refactored onto identical O(1) quote indexing, identical incremental `CandleSeriesManager` SMA20/RSI14 computation, identical lossless `SubscribeDual()` streaming, and UI-thread state ownership:

1. **26×–32× Lower Long-Running Memory Allocation (`180s` Soak):** `V2.XenoAtom` allocated **86.50 MiB** total (**0.4805 MiB/s**, CPU **3.74%**, Gen0=12) while `V2.Hex1b` allocated **2225.27 MiB** (**12.36 MiB/s**, CPU **9.15%**, Gen0=281) and `V2.TUIKit` allocated **2779.75 MiB** (**15.44 MiB/s**, CPU **9.40%**, Gen0=349).
2. **~2.8×–3× Faster Interactive Input-to-Screen Latency:** Measured externally in PTY (`DOWN` keystroke -> updated frame), `V2.XenoAtom` responded at **P50 3.42 ms** vs `V2.Hex1b` **9.65 ms** and `V2.TUIKit` **10.27 ms**.
3. **True Single-Cell Binding Notifications Without Full-Tree Rebuild:** `V2.XenoAtom` [`QuoteRowModel`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/V2.XenoAtom/TradingDashboardApp.cs) updates individual cell strings via `BindingManager.Current` while holding `WatchlistDoc.Version` constant (verified in headless `TerminalAppDriver` tests).
4. **NativeAOT + First-Class `TextMateSharp` F# Script Editor:** `V2.XenoAtom` compiles to a **14.24 MiB** `osx-arm64` NativeAOT binary with **0 trim/AOT warnings** and verified F# syntax-highlighted editing live in PTY at **87.5 ms** first byte.
5. **Visual Theme Control Resolved (`TUI-11`):** Applying custom `ColorScheme`, `Theme`, `BorderStyle`, `DataGridStyle` (right-aligned numeric columns), `TabControlStyle.Compact`, and `CommandBarStyle` eliminates `RootLoopsDark`'s default purple chrome and achieves clean dark/cyan workstation density comparable to `TUIKit`.
6. **Zero-Drop Signal & Platform Hygiene (`TUI-08`, `TUI-13`):** `V2.XenoAtom` and `V2.TUIKit` exited `rc=0` cleanly across `q`, `SIGINT`, `SIGTERM`, and closed `stdin` pipe EOF, and published cleanly across `osx-arm64`, `linux-x64`, `linux-arm64`, and `win-x64`. `V2.Hex1b 0.176.0` failed on closed stdin pipe (`SIGABRT -6`) and failed `singlefile_win_x64` due to duplicate `OpenConsole.exe` (`NETSDK1152`).

## 3. Mandatory Architectural Guardrails for Production Implementation

Even with `XenoAtom.Terminal.UI` selected, production trading workstation code MUST enforce the safeguards validated in [`V2.XenoAtom`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/V2.XenoAtom/TradingDashboardApp.cs):

1. **Dual-Channel Isolation (`SubscribeDual`):** Never share a single `DropOldest` channel between high-frequency market ticks and order/position/connection/activity events; order and execution state must flow on a lossless control channel.
2. **Strict UI-Thread Ownership:** Coalesce quote ticks in background tasks (`50 ms` `PeriodicTimer`), then marshal state updates via `App.Post(...)` so `CandleSeriesManager`, `DataGridListDocument`, and `State<T>` are mutated exclusively on the UI thread.
3. **Focus-Isolated Hotkeys & Initial Grid Focus:** Disable global single-letter `ExitGesture` (`ExitGesture = null`), guard single-letter commands with `CanExecute = _ => !IsTextEditingFocused()` (`TextEditorBase`) + `ConsumesGestureWhenUnavailable = false`, and set `AutoFocus(true)` explicitly on the initial workspace pane (`_watchlistGrid`).
4. **Per-Dialog Cancellation & Idempotent `ClientOrderId`:** Freeze symbol + `ClientOrderId` when opening the Order Ticket, and cancel dialog UI callbacks via a per-modal `CancellationTokenSource` if dismissed while submission is in flight.
5. **Source-Generated JSON (`JsonSerializerContext`):** Keep `[JsonSerializable]` contexts on all persisted workspace/telemetry models so trimmed and NativeAOT builds remain at `0` IL warnings.
6. **Explicit POSIX Signal Handling & Terminal Verification:** Register `PosixSignalRegistration` (`SIGINT`/`SIGTERM`) triggering `App.Stop()`, and test target deployment terminals (`Linux`, `Windows`, `iPadOS Blink/Termius`) before production rollout.

## 4. Reproducible Artifacts & Commands

- **V2 Comparative Report:** [`reports/V2_COMPARATIVE_REPORT.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/V2_COMPARATIVE_REPORT.md)
- **V2 Benchmark Runner:** [`scripts/run_v2_benchmarks.py`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/run_v2_benchmarks.py)
- **V2 Soak Runner:** [`scripts/run_v2_soak.py`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/run_v2_soak.py)
- **V2 Packaging & Signal Suites:** [`scripts/measure_v2_packaging.py`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/measure_v2_packaging.py), [`scripts/verify_v2_signals.py`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/scripts/verify_v2_signals.py)
- **Unit & Headless Suites:** [`tests/Common.Tests/SimulationTests.cs`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/tests/Common.Tests/SimulationTests.cs), [`tests/CandidateTests/HeadlessUiTests.cs`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/tests/CandidateTests/HeadlessUiTests.cs)
- **Machine-Readable Outputs:** [`results/v2/processed/v2_benchmarks.json`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/v2/processed/v2_benchmarks.json), [`results/v2/processed/v2_soak.json`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/v2/processed/v2_soak.json), [`results/v2/processed/v2_packaging.json`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/v2/processed/v2_packaging.json), [`results/v2/processed/v2_signals.json`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/v2/processed/v2_signals.json), [`results/v2/processed/v2_score_summary.json`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/v2/processed/v2_score_summary.json)
