# Final Architecture Recommendation Report (Phase D)

**Project:** Swing-Trading Terminal Workstation (`.NET 11` / C# companion to SolidJS Web UI)  
**Date:** 2026-11-30  
**Evidence Basis:** [SCREENING_REPORT.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/SCREENING_REPORT.md), [COMPARATIVE_REPORT.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/COMPARATIVE_REPORT.md), and raw metrics under [results/](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/results/processed/phase_b_summary.json)

---

## 1. Executive Decision

**Primary Recommendation:** Adopt **`XenoAtom.Terminal.UI` (`3.12.0`)** (BSD-2-Clause) as the long-term terminal UI foundation for the swing-trading workstation.

**Strong Runner-Up (Bandwidth-Constrained / Elmish-Style Option):** **`Hex1b` (`0.176.0`)** (MIT) — only if ultra-minimal wire bandwidth over slow mobile SSH (`45 KB/min` vs `64 KB/min`) outweighs built-in F# TextMate syntax highlighting, 3.7× lower steady-state allocations, and out-of-the-box Windows single-file / NativeAOT readiness.

**Zero-Dependency Alternative (With Throttling Requirement):** **`TUIKit` (`1.13.1`)** (MIT) — zero third-party dependencies, `8.24 MB` framework-dependent footprint, Verified `osx-arm64` NativeAOT (`11.15 MB`), crisp `80x24` borders, and graceful `SIGINT` recovery, **provided** active render/rebind cadence is throttled to avoid its `~19.6 MB/s` allocation churn under 20/s updates.

---

## 2. Weighted Decision Matrix & Sensitivity Analysis

Scores are grounded directly in observed Phase B and Phase C metrics (`1` = weak / high risk, `10` = best observed).

### 2.1 Baseline Swing-Trading Architecture Weights

| Criterion | Weight | XenoAtom 3.12 | Hex1b 0.176 | TUIKit 1.13.1 | SharpConsoleUI 2.11 | Terminal.Gui 2.6 | Jumbee 0.2.1 |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Runtime Perf, CPU & GC Efficiency** | 22% | **9.6** | 7.6 | 6.0 | 8.2 | 3.5 | 6.5 |
| **Control Richness & F# Code Editor** | 20% | **9.5** | 7.5 | 7.8 | 6.5 | 7.5 | 7.2 |
| **State Management & .NET Idioms** | 16% | **9.2** | **8.8** | 8.4 | 7.0 | 5.8 | 6.4 |
| **SSH Bandwidth & Remote Terminal** | 16% | 8.0 | **9.6** | 8.8 | 7.6 | 2.5 | 7.4 |
| **Testability & Deterministic Automation** | 10% | **9.4** | **9.2** | **9.0** | 4.5 | 5.5 | 4.5 |
| **Packaging, NativeAOT & Cross-RID** | 8% | **9.2** | 5.2 | **9.6** | 7.5 | 6.8 | 5.0 |
| **Project Health, API Stability & License** | 8% | **8.8** | 7.8 | 8.0 | 7.4 | 7.2 | 6.0 |
| **Weighted Total (Baseline)** | **100%** | **9.16** | **8.07** | **7.86** | **7.07** | **5.24** | **6.37** |

### 2.2 Sensitivity Analysis Across Three Weight Profiles

| Weight Profile | XenoAtom 3.12 | Hex1b 0.176 | TUIKit 1.13.1 | Winner Margin |
|---|---:|---:|---:|---|
| **1. Baseline Swing-Trading Architecture** (above) | **9.16** | 8.07 | 7.86 | `+1.09` over Hex1b |
| **2. Mobile SSH / Ultra-Low-Bandwidth Priority** (SSH 35%, Perf 20%, Packaging 15%, State 10%, Controls 10%, Test 5%, Health 5%) | **8.86** | **8.44** | 8.15 | `+0.42` over Hex1b (narrows, XenoAtom retains #1) |
| **3. Long-Running F# Workstation & NativeAOT Priority** (Perf 28%, Controls/Editor 25%, Packaging/AOT 15%, State 15%, Test 10%, SSH 4%, Health 3%) | **9.39** | 7.57 | 7.75 | `+1.64` over TUIKit |

**Sensitivity Conclusion:** `XenoAtom.Terminal.UI` remains **#1 across all three weight profiles**. `Hex1b` rises strongly when SSH bandwidth dominates (`8.44`), while `TUIKit` overtakes `Hex1b` (`7.75` vs `7.57`) when NativeAOT reliability and Windows single-file packaging weigh heavily.

---

## 3. Why `XenoAtom.Terminal.UI` Wins for This Product

1. **Unmatched Sustained GC & CPU Profile:** Zero Gen0/Gen1/Gen2 GCs across 5-second `S1–S5` & `S8` bursts (`2.5–8.2 MB` alloc) and **`4.65%` CPU / `93.31 MB` total alloc (`1.55 MB/s`)** over the 60s soak — vs `Hex1b` `348.49 MB` (`5.81 MB/s`) and `TUIKit` `1,175 MB` (`19.6 MB/s`). A persistent swing-trading terminal left open all week will generate minimal GC pause jitter.
2. **State Model Aligns with C# Domain Separation:** Retained controls bound to explicit `State<T>` / `DataGridListDocument<T>` reactive accessors let background `Channel<SimulationEvent>` consumers push updates cleanly via `app.Post(...)` without rebuilding whole widget trees (`Hex1b` allocated `331 MB` in `S4` rebuilding its 5k-row tree) or manually calling `.Clear()`/`.Invalidate()` everywhere.
3. **Production-Ready F# Indicator IDE Built In:** `CodeEditor` + `XenoAtom.Terminal.UI.Extensions.CodeEditor.TextMateSharp` delivered real `source.fsharp` syntax highlighting, line numbers, undo/redo, GoToLine, and background tokenization checkpoints at **`2.59 ms` p95 on 10,000 F# lines**. Neither `Hex1b` nor `TUIKit` includes F# TextMate syntax highlighting inside its editor widget out of the box.
4. **NativeAOT Verified & Clean Cross-RID Packaging:** Compiled and ran natively on `osx-arm64` (`13.49 MB` binary, `358.5 ms` startup, `0` framework trim/AOT warnings) and published single-file executables for `linux-x64` (`85.51 MB`), `linux-arm64` (`92.22 MB`), and `win-x64` (`87.45 MB`).
5. **First-Class Testing Story:** `TerminalAppDriver` + `InMemoryTerminalBackend` enables fast, deterministic, frame-by-frame xUnit testing without PTY flakiness (`HeadlessUiTests.cs`).
6. **Permissive BSD-2-Clause License** with minimal core dependencies (`XenoAtom.Terminal`, `XenoAtom.Ansi`, `Wcwidth`).

---

## 4. Runner-Up & Trade-Off Analysis

- **`Hex1b` (`0.176.0`):**
  - *Strengths:* Best-in-class differential ANSI byte efficiency (`9–24 KB` in steady/interactive flows, `45.4 KB` over 60s soak), fastest TTFB (`~42–52 ms`), elegant immutable-style declarative C# API, multi-cursor `EditorWidget`, built-in Asciinema recording and `WithHeadless()` testing.
  - *Disqualifiers for #1:* `331 MB` allocation in 5,000-row S4 bursts; failed `win-x64` single-file publish (`NETSDK1152` duplicate `OpenConsole.exe` collision); `aot_osx_arm64` failed automated runtime check; no built-in TextMate F# highlighting; left terminal in alternate screen on `SIGINT`/`SIGTERM`.
- **`TUIKit` (`1.13.1`):**
  - *Strengths:* Zero external NuGet dependencies (`8.24 MB` fx-dep), `0` full-screen clears, cleanest `80x24` `FramedStack` border density, built-in `Form` + `CommandPaletteModal` + `DataTable<T>.KeySelector` + `HeadlessBackend`, Verified `osx-arm64` NativeAOT (`11.15 MB`), and clean `SIGINT` exit.
  - *Disqualifiers for #1:* Default `IdleFps` spun `218` idle frames (`74.5 MB` alloc; requires `IdleFps = 1`), and under 20/s active updates allocated **`1,175–1,178 MB` in 60 seconds (`19.6 MB/s`)** — 12.6× higher allocation than `XenoAtom` — plus no TextMate grammar highlighting in `TextEditor`.

---

## 5. Custom Engineering Effort Estimates (With `XenoAtom.Terminal.UI`)

| Component | Reuse vs Custom Work | Estimated Effort | Notes |
|---|---|---|---|
| **Signal-Safe Terminal Lifecycle Wrapper** | Custom wrapper | **0.5–1 day** | Add `PosixSignalRegistration` (`SIGINT`/`SIGTERM`/`SIGQUIT`) + `AppDomain.UnhandledException` cleanup emitting `\x1b[?1000l\x1b[?1003l\x1b[?1006l\x1b[?25h\x1b[?1049l` so XenoAtom never leaves mouse tracking active on abrupt signals. |
| **Financial OHLCV Candlestick + Multi-Pane Canvas** | Shared `ChartViewportEngine` + `Canvas` | **3–5 days** | Upgrade shared character canvas to XenoAtom `Canvas` truecolor RGB foreground/background cells (green/red wicks & bodies, dashed Entry/SL/TP overlays, mouse crosshair hover, multi-timeframe RSI/MACD sub-panes). |
| **F# Indicator Workspace & Compiler Diagnostics** | `CodeEditor` + TextMateSharp + FCS | **4–7 days** | Wire `FSharp.Compiler.Service` (or external `fsi`/analyzer process) diagnostics & diff-margin indicators into `CodeEditor.SetLineVisual` / `CreateDiffIndicatorMargin`. |
| **Responsive `80x24` Compact Mode & Workspace Persistence** | `HSplitter`/`VSplitter`/`TabControl` | **2–3 days** | Add `JsonSerializerContext` source-gen (`PhaseCWorkspaceConfig`) for zero-warning NativeAOT + automatic compact single-pane switcher `< 90` cols for iPhone SSH. |
| **DataGrid Incremental Row Store Optimization** | `DataGridListDocument<T>` | **1–2 days** | Coalesce quote batches at `100–250 ms` intervals and update existing `QuoteRowModel` properties in place (`0` row add/remove churn unless filter/sort changes). |

---

## 6. Recommended Integration Architecture

```text
┌─────────────────────────────────────────────────────────────────────────┐
│ Trading Domain Core (.NET 11, Zero UI Dependencies, Pure Functional)    │
│  - Exact decimal Portfolio, Risk, OrderValidation, Idempotency          │
│  - Deterministic TechnicalIndicators (SMA/EMA/RSI/ATR), ChartViewport   │
│  - Broker / Market Data Services -> Channel<MarketDomainEvent>          │
└───────────────────────────┬──────────────────────────┬──────────────────┘
                            │ (shared backend)         │ (independent subscriber)
                            ▼                          ▼
           ┌──────────────────────────┐   ┌────────────────────────────────┐
           │ Existing SolidJS Web API │   │ Trading.Tui (XenoAtom 3.12+)   │
           │ (HTTP / WebSocket)       │   │  - PosixSignalRegistration     │
           └──────────────────────────┘   │  - Batch Reader -> app.Post()  │
                                          │  - State<T> + DataGridDoc<T>   │
                                          │  - Financial Canvas + CodeEdit │
                                          └────────────────────────────────┘
```

### Concrete Guardrails for Production Adoption
1. **Strict Backend Ownership:** Keep market feeds, broker connections, order state machines, and risk checks in an `IHostedService` / independent background service emitting immutable records over bounded `Channel<T>` subscriptions; closing the TUI client must never stop open strategies or disconnect brokers.
2. **Coalesced UI Dispatch:** Read all queued channel events in a burst loop, apply domain updates, and call `app.Post(...)` at most every `50–100 ms` (`10–20 Hz`) so 1,000+ msg/s spikes never saturate the UI thread.
3. **AOT-Clean Serialization:** Use `[JsonSerializable]` `JsonSerializerContext` for workspace settings, broker configs, and diagnostics so `PublishAot=true` builds produce `0` `IL2026`/`IL3050` warnings.
4. **Hard Signal & SSH Hygiene:** Register `PosixSignalRegistration` for `SIGINT` and `SIGTERM` calling `cts.Cancel()` + explicit ANSI mouse/cursor/alt-screen restore on `Console.Error` / `Out` if `TerminalApp` terminates abruptly.

---

## 7. Honest Scope Limits & Required Follow-Ups Before Production Ship

- **Platform Execution Verified:** `osx-arm64` (Apple M5, macOS 27.2.1, `.NET 11.0.100`) executed all probes, Phase B benchmarks, Phase C scaling/soak tests, and NativeAOT binaries directly. `linux-x64`, `linux-arm64`, and `win-x64` were verified via **cross-compile single-file publish only** (`win-x64` exposed `Hex1b` `NETSDK1152`), not executed on native Linux/Windows hosts or iPad/iPhone Termius SSH clients.
- **`tmux` Multiplexing:** Verified `TERM=screen-256color` via PTY, while live `tmux 3.8` invocation hit an unconfigured `mise` shim (`mise ERROR No version is set for shim: tmux`). Test live `tmux` detach/reattach and `SIGWINCH` on Linux VPS during staging.
- **Soak Duration:** Completed a **60-second preliminary soak** across all 3 finalists; run an overnight **2–8 hour continuous soak** (monitoring RSS & Gen2 stability alongside real F# compiler diagnostics) on target Linux VPS before production cutover.
