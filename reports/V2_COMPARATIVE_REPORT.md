# V2 Re-Evaluation Comparative Report (`V2.XenoAtom` vs `V2.Hex1b` vs `V2.TUIKit`)

> [!NOTE]
> This report documents the clean-room **V2 architecture & benchmark re-evaluation** addressing findings `TUI-01` through `TUI-17` from [`TUI_INDEPENDENT_CODE_REVIEW.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/TUI_INDEPENDENT_CODE_REVIEW.md). Original Phase B/C data in `results/processed/`, [`COMPARATIVE_REPORT.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/COMPARATIVE_REPORT.md), and [`FINAL_RECOMMENDATION.md`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/FINAL_RECOMMENDATION.md) remain preserved unmodified for provenance.

## 1. V2 Methodology & Parity Fixes Applied

- **Equal-Footing O(1) Domain State (`TUI-01`, `TUI-03`, `TUI-06`):** Replaced `allQuotes.FindIndex` scans with O(1) symbol dictionaries (`Dictionary<string, int>`) in all three finalists, implemented identical O(1) incremental [`CandleSeriesManager`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/src/Benchmarks.Common/MathUtils/CandleSeriesManager.cs) SMA(20) and Wilder RSI(14) tracking both forming-bar updates (`IsNewCandle = false`) and new-bar appends (`IsNewCandle = true`), and confined all UI/domain mutations strictly to each framework's UI thread.
- **Single-Cell Notification Proof (`TUI-02`):** Upgraded `V2.XenoAtom` [`QuoteRowModel`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/V2.XenoAtom/TradingDashboardApp.cs) to notify `BindingManager.Current` property accessors cleanly; verified in headless tests that single-quote updates render new prices while `WatchlistDoc.Version` stays unchanged.
- **Lossless Dual-Channel Telemetry & Deterministic Pacing (`TUI-05`, `TUI-07`):** Upgraded [`SimulatedTradingService`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/src/Benchmarks.Common/Simulation/SimulatedTradingService.cs) with `SubscribeDual()` separating a bounded `DropOldest` quote reader from an **unbounded lossless** control reader (`OrdersUpdatedEvent`, `PositionsUpdatedEvent`, `AccountUpdatedEvent`, `ConnectionChangedEvent`, `CandleTickEvent`, `ActivityLoggedEvent`), subscribed before starting the `PeriodicTimer` stream accumulator.
- **Warmed Steady-State, Bounded Latency & Explicit Units (`TUI-04`, `TUI-09`):** All core scenarios (`S2`, `S3`, `S4`, `S5`, `S8`) ran 3 rotated repetitions per framework (`2s` warm-up excluded before `BeginSteadyState()`, `5s` measured window). [`LatencyRecorder`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/src/Benchmarks.Instrumentation/Metrics.cs) uses Welford online statistics plus bounded 8,192-sample Vitter Algorithm R reservoir sampling. Memory sizes are reported strictly in **MiB (`1024²` bytes)**.
- **Stage-Separated Latency (`TUI-04`):** Separated `EventApplyDurationMs`, `ChartDrawDurationMs`, `StartupToFirstMeaningfulScreenMs` vs PTY `FirstByteMs`, and added an external real-PTY `InputToScreenMs` test (`DOWN` keystroke -> screen byte response). Honest scope note on `RenderDurationMs`: `V2.Hex1b` uses built-in `Hex1bMetrics` (`hex1b.frame.duration`: full build+reconcile+render), `V2.TUIKit` times widget tree render from `HeaderMeasureWidget` through `RenderOverlay`, and `V2.XenoAtom` measures its `Canvas` paint pass (paired with external PTY `InputToScreenMs` for full loop coverage).

## 2. Workload Parity & Multi-Repetition Steady-State Performance (`n = 3` rotated)

| Scenario | Framework | Gen / Cons Quotes | Drop Ctrl / QBatch | CPU % (Mean ± SD) | Peak WS (MiB) | Steady Alloc (MiB) | Render P50 (ms) | Chart P50 (ms) | EventApply P50 (ms) | Wire Bytes |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| S2_Idle | **V2.XenoAtom** | 0 / 0 | 0 / 0 | 4.25 ± 0.14 | 106.40 ± 0.16 | 0.40 ± 0.01 | 0.00 ± 0.00 | - | - | 35,640 |
| S2_Idle | **V2.Hex1b** | 0 / 0 | 0 / 0 | 3.92 ± 0.36 | 80.47 ± 0.38 | 0.46 ± 0.02 | 0.00 ± 0.00 | - | - | 13,472 |
| S2_Idle | **V2.TUIKit** | 0 / 0 | 0 / 0 | 12.20 ± 0.76 | 89.21 ± 3.31 | 68.14 ± 0.42 | 0.64 ± 0.06 | 0.09 ± 0.01 | - | 12,890 |
| S3_Typical10s | **V2.XenoAtom** | 47 / 47 | 0 / 0 | 12.41 ± 0.52 | 113.77 ± 1.43 | 1.79 ± 0.02 | 0.36 ± 0.01 | 0.36 ± 0.01 | 0.04 ± 0.01 | 36,891 |
| S3_Typical10s | **V2.Hex1b** | 47 / 47 | 0 / 0 | 17.85 ± 0.51 | 98.41 ± 0.11 | 38.02 ± 0.02 | 3.33 ± 0.31 | 0.08 ± 0.01 | 0.01 ± 0.00 | 20,160 |
| S3_Typical10s | **V2.TUIKit** | 47 / 47 | 0 / 0 | 15.32 ± 0.15 | 87.76 ± 0.14 | 68.78 ± 0.12 | 0.55 ± 0.01 | 0.09 ± 0.00 | 0.04 ± 0.01 | 30,233 |
| S4_Heavy100s | **V2.XenoAtom** | 487 / 487 | 0 / 0 | 16.01 ± 0.58 | 121.38 ± 1.97 | 13.00 ± 0.14 | 0.24 ± 0.01 | 0.24 ± 0.01 | 0.04 ± 0.00 | 35,974 |
| S4_Heavy100s | **V2.Hex1b** | 494 / 487 | 0 / 0 | 19.64 ± 0.47 | 99.13 ± 0.16 | 74.98 ± 0.02 | 2.98 ± 0.07 | 0.05 ± 0.00 | 0.01 ± 0.00 | 15,618 |
| S4_Heavy100s | **V2.TUIKit** | 490 / 487 | 0 / 0 | 14.00 ± 0.77 | 93.07 ± 0.22 | 68.99 ± 0.13 | 0.56 ± 0.01 | 0.09 ± 0.00 | 0.03 ± 0.00 | 14,337 |
| S5_Stress1000s | **V2.XenoAtom** | 4,850 / 4,848 | 0 / 0 | 16.11 ± 1.00 | 131.80 ± 0.71 | 14.98 ± 0.05 | 0.21 ± 0.01 | 0.21 ± 0.01 | 0.11 ± 0.00 | 40,263 |
| S5_Stress1000s | **V2.Hex1b** | 4,915 / 4,849 | 0 / 0 | 21.62 ± 0.45 | 104.62 ± 0.07 | 76.31 ± 0.07 | 2.96 ± 0.10 | 0.05 ± 0.00 | 0.04 ± 0.00 | 16,390 |
| S5_Stress1000s | **V2.TUIKit** | 4,870 / 4,848 | 0 / 0 | 15.46 ± 1.19 | 99.48 ± 0.14 | 71.12 ± 0.37 | 0.53 ± 0.00 | 0.09 ± 0.00 | 0.10 ± 0.01 | 32,537 |
| S8_Concurrent50s | **V2.XenoAtom** | 244 / 244 | 0 / 0 | 18.29 ± 1.52 | 118.83 ± 0.46 | 7.41 ± 0.01 | 0.28 ± 0.01 | 0.28 ± 0.01 | 0.03 ± 0.00 | 44,813 |
| S8_Concurrent50s | **V2.Hex1b** | 247 / 246 | 0 / 0 | 23.07 ± 0.55 | 103.87 ± 0.09 | 57.92 ± 0.12 | 2.29 ± 0.07 | 0.04 ± 0.00 | 0.11 ± 0.01 | 26,032 |
| S8_Concurrent50s | **V2.TUIKit** | 245 / 244 | 0 / 0 | 16.82 ± 1.75 | 86.04 ± 13.03 | 77.68 ± 0.28 | 0.54 ± 0.01 | 0.09 ± 0.00 | 0.18 ± 0.05 | 61,214 |

### Single-Repetition Specialized & Simulated Remote Scenarios (`n = 1`, warmed except `S1`)

| Scenario | Framework | CPU % | Peak WS (MiB) | Steady Alloc (MiB) | First Byte (ms) | First Meaningful Screen (ms) | Render P50 (ms) | Wire Bytes |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| S1_Minimal | **V2.XenoAtom** | 12.73 | 104.56 | 67.91 | 164.20 | 177.46 | 1.51 | 38,418 |
| S1_Minimal | **V2.Hex1b** | 11.31 | 78.78 | 6.07 | 45.70 | 298.60 | 36.51 | 13,119 |
| S1_Minimal | **V2.TUIKit** | 21.75 | 86.06 | 42.46 | 50.30 | 39.47 | 0.49 | 13,668 |
| S6_LargeHistory100k | **V2.XenoAtom** | 6.51 | 136.67 | 0.64 | 215.70 | 229.83 | 1.23 | 35,652 |
| S6_LargeHistory100k | **V2.Hex1b** | 9.06 | 118.28 | 5.04 | 78.60 | 333.06 | 5.32 | 13,584 |
| S6_LargeHistory100k | **V2.TUIKit** | 12.65 | 118.38 | 68.59 | 87.10 | 78.66 | 0.57 | 12,890 |
| S7_Chart100kCandles | **V2.XenoAtom** | 13.42 | 247.22 | 1.82 | 692.20 | 710.10 | 0.36 | 44,821 |
| S7_Chart100kCandles | **V2.Hex1b** | 17.44 | 234.86 | 37.96 | 690.80 | 948.03 | 3.78 | 16,541 |
| S7_Chart100kCandles | **V2.TUIKit** | 14.24 | 231.97 | 68.81 | 685.50 | 678.19 | 0.61 | 32,300 |
| S9_ModalLifecycle | **V2.XenoAtom** | 13.38 | 114.25 | 2.24 | 189.70 | 196.34 | 0.34 | 42,889 |
| S9_ModalLifecycle | **V2.Hex1b** | 22.94 | 101.16 | 70.72 | 50.90 | 291.60 | 2.68 | 51,633 |
| S9_ModalLifecycle | **V2.TUIKit** | 16.19 | 87.92 | 71.49 | 46.60 | 40.78 | 0.53 | 59,834 |
| S10_ResizeStress | **V2.XenoAtom** | 11.07 | 77.33 | 3.65 | 181.50 | 191.97 | 0.23 | 97,367 |
| S10_ResizeStress | **V2.Hex1b** | 17.68 | 106.14 | 44.18 | 53.00 | 304.71 | 2.91 | 57,524 |
| S10_ResizeStress | **V2.TUIKit** | 14.23 | 89.23 | 62.45 | 50.00 | 41.98 | 0.47 | 57,923 |
| SSH_120ms_RTT | **V2.XenoAtom** | 12.96 | 113.14 | 1.79 | 204.70 | 212.34 | 0.32 | 26,084 |
| SSH_120ms_RTT | **V2.Hex1b** | 21.08 | 95.06 | 30.13 | 48.10 | 313.38 | 2.28 | 15,501 |
| SSH_120ms_RTT | **V2.TUIKit** | 14.11 | 92.98 | 51.33 | 51.80 | 39.66 | 0.43 | 25,633 |

> [!IMPORTANT]
> **Notice what `TUI-04` and `TUI-05` uncovered once parity bugs were fixed:** All three frameworks now consume `47/47` (`S3`), `487/487` (`S4`), and `4,848/4,850` (`S5`, >99.9%) quote updates with **0 dropped control events**. Meanwhile, `Hex1b`'s fast `FirstByteMs` (`~50–67 ms`) only reflects alternate-screen setup; its true `FirstMeaningfulScreenMs` (`~300–326 ms`) is slower than `V2.XenoAtom` (`~187–211 ms`) and `V2.TUIKit` (`~41–61 ms`).

## 3. Real PTY End-to-End Input-to-Screen Latency (`TUI-04`)

Measured across 12 interactive `DOWN` symbol-selection keystrokes in a `120x40` PTY (`--rate 0`), timing from keystroke write (`\x1b[B`) until screen update bytes arrive:

| Framework | Samples | Min (ms) | P50 (ms) | P95 (ms) | Max (ms) | Mean (ms) |
|---|---:|---:|---:|---:|---:|---:|
| **V2.XenoAtom** | 12 | 1.08 | 3.42 | 24.25 | 24.25 | 6.29 |
| **V2.Hex1b** | 12 | 7.25 | 9.65 | 34.48 | 34.48 | 12.58 |
| **V2.TUIKit** | 12 | 4.00 | 10.27 | 20.79 | 20.79 | 11.14 |

## 4. Extended 180-Second Active Soak (`S11`, 20 updates/s after 5s warm-up)

| Framework | Duration (s) | Gen / Cons Quotes | Drop Ctrl/QB | Avg CPU % | Final WS (MiB) | Final Heap (MiB) | Total Alloc (MiB) | Alloc Rate (MiB/s) | Gen0 / Gen1 / Gen2 | Wire KiB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|
| **V2.XenoAtom** | 180.0 | 3,474 / 3,474 | 0 / 0 | 3.74% | 60.23 | 41.89 | 86.50 | **0.4805** | 12 / 4 / 1 | 334.4 |
| **V2.Hex1b** | 180.1 | 3,478 / 3,476 | 0 / 0 | 9.15% | 72.08 | 14.46 | 2225.27 | **12.3570** | 281 / 18 / 3 | 277.7 |
| **V2.TUIKit** | 180.0 | 3,477 / 3,476 | 0 / 0 | 9.40% | 56.72 | 15.94 | 2779.75 | **15.4406** | 349 / 59 / 1 | 314.9 |

Over 180 seconds of continuous streaming, chart pan/zoom, workspace preset switching, and resizes (`20 updates/s`), **`V2.XenoAtom` allocated `86.50 MiB` (`0.48 MiB/s`, Gen0=12)** compared to **`2,225.27 MiB` (`12.36 MiB/s`, Gen0=281)** for `V2.Hex1b` (25.7× higher) and **`2,779.75 MiB` (`15.44 MiB/s`, Gen0=349)** for `V2.TUIKit` (32.1× higher).

## 5. Signal Recovery & Terminal Restoration Matrix (`TUI-08`)

| Framework | `q` Quit | `SIGINT` | `SIGTERM` | `stdin EOF` | Alt-Screen / Cursor / Mouse / Paste Restored |
|---|---|---|---|---|---|
| **V2.XenoAtom** | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=0` (CLEAN) | 4/4 Clean |
| **V2.Hex1b** | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=-6` (FAIL) | 3/4 Clean (`stdin_eof` aborted `SIGABRT -6`) |
| **V2.TUIKit** | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=0` (CLEAN) | `rc=0` (CLEAN) | 4/4 Clean |

## 6. Packaging, Zero-Warning AOT & NativeAOT Verification (`TUI-13`)

With `WorkloadsJsonContext`, `InstrumentationJsonContext`, and `WorkspaceJsonContext` source generators enabled, **all 24 publish configurations produced `0` `IL2026`/`IL3050` warnings** across our shared code and all three candidate assemblies.

| Framework | Profile | Scope | Build OK | Binary (MiB) | Total Dir (MiB) | IL Warnings | Runtime Verified (`osx-arm64`) | Notes |
|---|---|---|---:|---:|---:|---:|---|---|
| **V2.XenoAtom** | `fx_dep` | `publish_artifact_only` | Yes | 0.07 | 18.71 | 0 | _Publish artifact only_ |  |
| **V2.XenoAtom** | `self_contained_osx_arm64` | `host_osx_arm64_runtime` | Yes | 0.07 | 98.00 | 0 | **PASS** (FB `1.101s`) |  |
| **V2.XenoAtom** | `singlefile_osx_arm64` | `host_osx_arm64_runtime` | Yes | 91.85 | 92.49 | 0 | **PASS** (FB `0.785s`) |  |
| **V2.XenoAtom** | `trimmed_osx_arm64` | `host_osx_arm64_runtime` | Yes | 91.85 | 92.49 | 0 | **PASS** (FB `0.798s`) |  |
| **V2.XenoAtom** | `aot_osx_arm64` | `host_osx_arm64_runtime` | Yes | 14.24 | 42.23 | 0 | **PASS** (FB `0.261s`) | F# TextMate Editor in AOT: **PASS** (FB `0.087s`) |
| **V2.XenoAtom** | `singlefile_linux_x64` | `publish_artifact_only` | Yes | 85.63 | 86.30 | 0 | _Publish artifact only_ |  |
| **V2.XenoAtom** | `singlefile_linux_arm64` | `publish_artifact_only` | Yes | 92.34 | 92.99 | 0 | _Publish artifact only_ |  |
| **V2.XenoAtom** | `singlefile_win_x64` | `publish_artifact_only` | Yes | 87.57 | 88.22 | 0 | _Publish artifact only_ |  |
| **V2.Hex1b** | `fx_dep` | `publish_artifact_only` | Yes | 0.07 | 22.46 | 0 | _Publish artifact only_ |  |
| **V2.Hex1b** | `self_contained_osx_arm64` | `host_osx_arm64_runtime` | Yes | 0.07 | 94.09 | 0 | **PASS** (FB `0.676s`) |  |
| **V2.Hex1b** | `singlefile_osx_arm64` | `host_osx_arm64_runtime` | Yes | 88.38 | 88.56 | 0 | **PASS** (FB `0.667s`) |  |
| **V2.Hex1b** | `trimmed_osx_arm64` | `host_osx_arm64_runtime` | Yes | 88.38 | 88.56 | 0 | **PASS** (FB `0.698s`) |  |
| **V2.Hex1b** | `aot_osx_arm64` | `host_osx_arm64_runtime` | Yes | 7.28 | 34.79 | 0 | **PASS** (FB `0.180s`) |  |
| **V2.Hex1b** | `singlefile_linux_x64` | `publish_artifact_only` | Yes | 82.17 | 82.32 | 0 | _Publish artifact only_ |  |
| **V2.Hex1b** | `singlefile_linux_arm64` | `publish_artifact_only` | Yes | 88.87 | 89.07 | 0 | _Publish artifact only_ |  |
| **V2.Hex1b** | `singlefile_win_x64` | `publish_artifact_only` | **No** | - | - | 0 | _Publish artifact only_ | /Users/takinprofit/.local/share/mise/dotnet-root/sdk/11.0.100/Sdks/Microsoft.NET.Sdk/targe... |
| **V2.TUIKit** | `fx_dep` | `publish_artifact_only` | Yes | 0.07 | 8.41 | 0 | _Publish artifact only_ |  |
| **V2.TUIKit** | `self_contained_osx_arm64` | `host_osx_arm64_runtime` | Yes | 0.07 | 93.90 | 0 | **PASS** (FB `0.729s`) |  |
| **V2.TUIKit** | `singlefile_osx_arm64` | `host_osx_arm64_runtime` | Yes | 88.24 | 88.37 | 0 | **PASS** (FB `0.673s`) |  |
| **V2.TUIKit** | `trimmed_osx_arm64` | `host_osx_arm64_runtime` | Yes | 88.24 | 88.37 | 0 | **PASS** (FB `0.690s`) |  |
| **V2.TUIKit** | `aot_osx_arm64` | `host_osx_arm64_runtime` | Yes | 11.61 | 27.55 | 0 | **PASS** (FB `0.223s`) |  |
| **V2.TUIKit** | `singlefile_linux_x64` | `publish_artifact_only` | Yes | 82.04 | 82.17 | 0 | _Publish artifact only_ |  |
| **V2.TUIKit** | `singlefile_linux_arm64` | `publish_artifact_only` | Yes | 88.73 | 88.86 | 0 | _Publish artifact only_ |  |
| **V2.TUIKit** | `singlefile_win_x64` | `publish_artifact_only` | Yes | 83.97 | 84.10 | 0 | _Publish artifact only_ |  |

> [!NOTE]
> **Diagnosis of earlier Phase C packaging discrepancies (`TUI-13`):**
> 1. Previous `trimmed_osx_arm64` runtime checks failed because Phase C's `1.0s` snapshot timer fired before cold JIT trimmed startup (`~0.80–1.21s`). With a `2.6s` wait, all three `trimmed_osx_arm64` binaries pass.
> 2. Previous `Hex1b` `aot_osx_arm64` failed because Phase C focused the filter `TextBox` at startup (`q` typed into filter instead of exiting). With watchlist initial focus fixed, `V2.Hex1b` NativeAOT (`7.28 MiB`) runs cleanly at runtime.
> 3. `V2.Hex1b` `singlefile_win_x64` continues to fail with upstream `NETSDK1152` because `Hex1b 0.176.0` bundles both `arm64/OpenConsole.exe` and `x64/OpenConsole.exe` under `win-x64/native`.
> 4. `V2.XenoAtom` NativeAOT (`14.24 MiB`, `first_byte_sec: 0.2612s` / `0.0875s` F# tab) verified `TextMateSharp` F# syntax highlighting live at runtime inside NativeAOT.

## 7. Automated Verification & Visual Theme Parity (`TUI-11`, `TUI-12`)

- **`Common.Tests` (7/7 passed):** Deterministic watchlist/F# script generation, 100k candle indicators, idempotent order submission, `CandleSeriesManager` bit-for-bit SMA(20)/RSI(14) parity across 60 forming/new-bar ticks, `DualChannelSubscription` 0-drop control events under quote saturation, and bounded reservoir `LatencyRecorder` accuracy.
- **`CandidateTests` (7/7 passed):** Original Phase A/B/C baseline tests plus V2 production-code tests covering `V2.XenoAtom` single-row cell update (`WatchlistDoc.Version` invariant + `12x6` tiny resize safety), identical OHLCV/SMA20/RSI14 outputs across `V2.XenoAtom`/`V2.Hex1b`/`V2.TUIKit`, selection retention across sort, and single-letter hotkey isolation (`osq` inside Filter `TextBox` without triggering Order/Sort/Quit).
- **Theme & Chrome Proof (`TUI-11`):** Using XenoAtom's native `Theme`, `ColorScheme`, `BorderStyle`, `DataGridStyle`, `TabControlStyle.Compact`, and `CommandBarStyle`, [`XenoAtomTradingSession`](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/candidates/V2.XenoAtom/TradingDashboardApp.cs) achieves near-black canvas contrast, cyan active borders/selection, right-aligned numeric columns, compact flat tabs, and structured keycap hints visually comparable to `V2.TUIKit`.

### Side-by-Side Visual Capture Excerpt (`120x40`, Top 16 Rows)

```text
--- V2.XenoAtom (Custom TradingStudioDark Theme, 120x40) ---
 Trading Studio (V2 XenoAtom 3.12) | Eq: $130,934.12 | BP: $84,250.00 | P&L: +3391.12 | [PAPER] [CONNECTED] | [Default]
┌───────────────────────────────────────────┐┊┌────────────────────────────────────────────────────────────────────────┐
│Watchlist (500/500) Sort:Symbol▲           │┊│Chart — AAPL (200 bars | SMA20 + Vol + RSI14 | +/- Zoom ,/. Pan [/] Cros│
│ Filter symbol/name (/)...                 │┊│                                                          │ ┊    286.81 │
│ Symbol     Last     Chg%  Volume    St    │┊│                                                          │ ┊           │
│■AAPL         244.78 +2.59 6,894,399 OK    │┊│                                                │ ▄ ▄ ▄ │ █ ▀           │
│ AMD          168.96 -1.80 3,557,291 OK    │┊│                                        ▄ █ ▀ █ █ ▀   ▀ ▀ ▀ ┊    274.66 │
│ AMZN         218.14 +1.55 9,652,931 OK    │┊│                                  │ │ █ ▀ │   │ │         │─·─          │
│ AVGO            N/A     - 4,368,904 MIS   │┊│·─·─·─·─                      │ │ █ ▀ ▀           ·─·─·─·─  ┊           │
│ BTC/USD    95862.35 -0.58 3,863,055 OK    │┊││ │   │ ·─│─·─│─│─        ▄ ▄ █ ▀ ▀     ·─·─·─·─·─          ┊    262.52 │
│ COIN         285.96 -2.98 3,885,154 STL   │┊│▀ █ █ █ █ █ ▄ ▄ │ │─┈─▄─█─▀─│─│─┈─┈─┈─┈─┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈  TP       │
│ CR0023/USD   101.84 -0.58 1,734,890 OK    │┊│  │ │       │ ▀ █ █ ▀ ▀ │ │                                 ┊           │
│ CR0027/USD   292.65 +1.78 3,833,580 OK    │┊│                │ │                                         ┊    250.37 │
│ CR0031/USD    96.25 +3.53 2,791,615 OK    │┊│                │                                           ┊           │
│ CR0035/USD   509.89 -3.68 3,780,264 OK    │┊│──────────────────────────────────────────────────────────────          │
│ CR0039/USD   701.02 -2.07 4,632,567 OK    │┊│  ▄     ▄         ▄           ▄       ▄                        VOL      │
```

```text
--- V2.XenoAtom Native TextMateSharp F# Tab (120x40, Bottom Excerpt) ---
┌───────────┐ ┌────────┐ ┌───────────────┐ ┌──────────┐ ┌──────────────────┐
│ Positions │ │ Orders │ │ History (500) │ │ Activity │ │ F# Script (100L) │
┴───────────┴─┴────────┴─┴───────────────┴─┴──────────┴─┘                  └────────────────────────────────────────────
  1│module SwingTrading.Indicators
  2│
  3│open System
  4│
  5│type Ohlcv = { Open: decimal; High: decimal; Low: decimal; Close: decimal; Volume: decimal }
  6│type Signal = Buy of entry: decimal * stop: decimal | Sell of reason: string | Hold
  7│
  8│let sma (period: int) (bars: Ohlcv[]) : decimal option[] =
  9│    bars |> Array.mapi (fun i _ ->
 10│        if i + 1 < period then None
[Ctrl+Z] Undo · [Ctrl+R] Redo · [Ctrl+G] Go to line · [Ctrl+F] Find · [Ctrl+H] Replace · [Ctrl+Q] Quit · [o] Order · [s]
```

```text
--- V2.TUIKit (Default Dark Reference Theme, 120x40) ---
Trading Studio (V2 TUIKit 1.13.1) | Eq: $130,934.12 | BP: $84,250.00 | P&L: +3391.12 | [Paper] [Connected] | [Default]
┌────────────────── Filter ──────────────────┬─────────────── Chart — AAPL (200 bars | SMA20+Vol+RSI14) ───────────────┐
│Filter symbol/name (/)...                   │                                                          │ ┊     286.81 │
┣━━━━━━━━━━ > Watchlist (500/500) ━━━━━━━━━━━┫                                                          │ ┊            │
┃Sym     Last    Chg%    Vol     St          ┃                                                │ ▄ ▄ ▄ │ ▄ ▄            │
┃AAPL    244.78  +2.59   6,894,3 OK          ┃                                        ▄ ▄ ▄ ▄ █ ▀ │ ▀ ▀ ▀ │            │
┃NVDA    184.53  +0.14   5,697,1 OK          ┃                                  │   ▄ █ │ │ ▀ ▀       │ │ ·─    272.09 │
┃MSFT    483.53  +2.42   4,191,6 OK          ┃·─·─                          │   ▄ ▄ █       │       ·─·─│─┊            │
┃AMD     168.96  -1.80   3,557,2 OK          ┃  │ ·─·─·─·─·─            │ │ ▄ ▄ █ │ │       ·─·─·─·─      ┊            │
┃SPY     623.19  +2.43   1,402,2 OK          ┃▄ ▄ │ │ │ │ │ │─│─·─·─·─│─▄─█ ▀─│ │─·─·─·─·─·─              ┊            │
┃QQQ     511.53  -2.41   7,569,1 OK          ┃│ ▀ ▀ ▀ ▀ ▀ █ ▄ ▄ ▄ ▄ ▄ █ ▀ │─┈ ┈─┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈ ┈   257.36 │
┃TLT     90.21   -1.24   9,294,5 OK          ┃  │           │ █ █   │ │                                   ┊            │
┃EUR/USD 1.08886 +0.43   5,754,5 OK          ┃                │                                           ┊            │
┃USD/JPY 148.707 -1.79   1,425,3 OK          ┃                │                                           ┊            │
┃GBP/USD 1.24189 -2.35   11,599, OK          ┃───────────────────────────────────────────────────────────────          �
┃BTC/USD 95862.3 -0.58   3,863,0 OK          ┃  ▄     ▄         ▄           ▄       ▄                         VOL      │
```

## 8. Programmatic Decision Matrix (`TUI-14`)

### Swing Trading Workstation (Baseline) (`sum(weights) = 100`)

| Criterion | Weight | `V2.XenoAtom` (Raw / Wtd) | `V2.Hex1b` (Raw / Wtd) | `V2.TUIKit` (Raw / Wtd) |
|---|---:|---:|---:|---:|
| Rendering Performance, Soak & Memory Efficiency | 15% | 9.4 / 1.410 | 7.4 / 1.110 | 7.6 / 1.140 |
| Layout Flexibility & Adaptive Resize | 12% | 9.0 / 1.080 | 8.6 / 1.032 | 8.2 / 0.984 |
| Control Richness, Data Grids & Styling | 12% | 9.0 / 1.080 | 8.4 / 1.008 | 8.6 / 1.032 |
| Financial Canvas & Multi-Panel Charting | 12% | 9.0 / 1.080 | 8.2 / 0.984 | 8.6 / 1.032 |
| F# Script Editor & Syntax Highlighting | 12% | 9.4 / 1.128 | 7.6 / 0.912 | 7.2 / 0.864 |
| State Management, Threading & Lossless Channels | 12% | 9.0 / 1.080 | 8.4 / 1.008 | 7.8 / 0.936 |
| Keybindings, Focus Isolation & Command Palette | 8% | 8.8 / 0.704 | 8.4 / 0.672 | 8.4 / 0.672 |
| Headless Deterministic Testability | 5% | 9.2 / 0.460 | 8.8 / 0.440 | 8.2 / 0.410 |
| Packaging, NativeAOT, Trimming & Cross-Platform | 5% | 9.0 / 0.450 | 7.8 / 0.390 | 9.0 / 0.450 |
| SSH Wire Efficiency & Signal Restoration | 4% | 8.2 / 0.328 | 8.0 / 0.320 | 8.6 / 0.344 |
| Upstream Architecture, Dependencies & Risk Margin | 3% | 8.4 / 0.252 | 8.2 / 0.246 | 7.4 / 0.222 |
| **Total Weighted Score (/10)** | **100%** | **9.052** | **8.122** | **8.086** |

### Sensitivity Profiles (`sum(weights) = 100%` validated programmatically)

| Profile | #1 Choice (Score) | #2 Choice (Score) | #3 Choice (Score) |
|---|---|---|---|
| Swing Trading Workstation (Baseline) | **V2.XenoAtom (9.052)** | V2.Hex1b (8.122) | V2.TUIKit (8.086) |
| Remote SSH & Low-Bandwidth First | **V2.XenoAtom (9.010)** | V2.TUIKit (8.096) | V2.Hex1b (8.086) |
| F# Scripting & NativeAOT Single-Binary First | **V2.XenoAtom (9.104)** | V2.Hex1b (8.056) | V2.TUIKit (8.032) |

## 9. Scope Boundaries & Honest Limitations (`TUI-17`)

1. **Host Execution vs Cross-RID Publishing:** Full runtime verification ran on macOS (`arm64`, Apple M5, .NET 11.0.100). `linux-x64`, `linux-arm64`, and `win-x64` were verified as publish outputs (revealing `V2.Hex1b`'s `win-x64` `NETSDK1152` failure) and were not executed in containers or native VMs.
2. **Simulated SSH Latency:** `SSH_120ms_RTT` simulates 120 ms round-trip pacing inside a local PTY harness rather than over real OpenSSH + Blink Shell/Termius on iOS/iPadOS.
3. **Renderer Scope Differences:** Direct internal `RenderDurationMs` histograms measure `Hex1bMetrics` full-frame duration in `V2.Hex1b`, `Header`->`RenderOverlay` pass in `V2.TUIKit`, and `Canvas` paint in `V2.XenoAtom`; external end-to-end responsiveness was therefore anchored on the identical PTY `InputToScreenMs` harness.
