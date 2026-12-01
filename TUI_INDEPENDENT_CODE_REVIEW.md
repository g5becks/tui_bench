# Independent TUI Framework Evaluation — Code Review and Implementation Notes

**Review date:** November 30, 2026  
**Repository:** [g5becks/tui_bench](https://github.com/g5becks/tui_bench)  
**Purpose:** Preserve findings for the eventual Swing Trader Studio terminal interface implementation.  
**Status:** Reference document; not an instruction to begin work now.

## 1. Executive assessment

The initial Gemini investigation is valuable: it screened a broad set of frameworks, built working prototypes, collected real PTY measurements, exercised financial charting and script editors, and exposed packaging and terminal-lifecycle issues. Preserve that work and its original results.

**XenoAtom.Terminal.UI 3.12.0 remains the provisional preferred framework**, principally because of its reactive retained-mode architecture, control inventory, extensible canvas, integrated TextMate code editor, headless testing facilities, and demonstrated macOS NativeAOT execution.

However, the source review establishes that the benchmark implementations do not always perform equivalent work, and that some reported rendering metrics measure different operations. The performance ranking is consequently less conclusive than the original report suggests. TUIKit 1.13.1 and Hex1b 0.176.0 should remain viable alternatives until the important discrepancies are resolved. TUIKit's default visual presentation is also the owner's preferred reference.

The goal is not to repeat the entire framework investigation, build a production trading terminal inside this benchmark repository, or pursue theoretical optimizations indefinitely. Resolve uncertainties that could affect the framework choice, data correctness, or implementation effort. Reuse the valuable prototype code where appropriate, but do not assume it is production-ready.

### Evidence and scope

This is a static review of selected committed source files, scripts, processed benchmark results, and the supplied Phase A–D reports. The reviewer did not independently compile or run the projects, inspect every file, or verify the upstream libraries' internals. GitHub links refer to the reviewed `main` paths; they are not pinned to a commit, so line numbers may drift. Capture the actual revision when revisiting these findings.

Evidence labels used below:

- **Confirmed:** Directly visible in the reviewed code or committed results.
- **Risk / hypothesis:** A plausible consequence that requires an experiment or deeper source inspection.
- **Recommendation:** A proposed implementation direction, not an observed framework capability or a settled product architecture decision.

No repository changes were made during this review.

## 2. Priority summary

| ID | Priority | Finding | Classification |
|---|---|---|---|
| TUI-01 | High | Unequal watchlist update strategies | Confirmed |
| TUI-02 | High | XenoAtom row-model changes lack obvious notification | Risk to verify |
| TUI-03 | High | Unequal candle and indicator update semantics | Confirmed |
| TUI-04 | High | Non-equivalent rendering instrumentation; whole-session sample | Confirmed |
| TUI-05 | High | S5 stress workload differs substantially across candidates | Confirmed; cause unknown |
| TUI-06 | High | Unsynchronized shared state and dirty flags | Risk to verify |
| TUI-07 | High | Quote and critical lifecycle events share a lossy channel | Confirmed design; consequences to verify |
| TUI-08 | High | Abnormal terminal shutdown and startup protocol issues | Reported observations |
| TUI-09 | Medium | Short runs and insufficient steady-state/soak evidence | Confirmed scope limitation |
| TUI-10 | Medium | Shared chart engine obscures native rendering comparison | Confirmed |
| TUI-11 | Medium | Default styling and unequal layout choices | Confirmed |
| TUI-12 | Medium | Limited automated interaction and correctness coverage | Confirmed scope limitation |
| TUI-13 | Medium | Packaging and NativeAOT conclusions need qualification | Confirmed scope limitation |
| TUI-14 | Medium | Weighted scoring arithmetic and subjective precision | Confirmed |
| TUI-15 | Medium | Framework maturity and maintenance risks insufficiently substantiated | Further assessment |
| TUI-16 | Medium | Benchmark scripts can obscure failure/missing metrics | Confirmed design risk |
| TUI-17 | Medium | Remote terminal tests are predominantly simulated | Confirmed scope limitation |

## 3. TUI-01 — Watchlist workload is not equivalent

**Priority:** High  
**Evidence:** Confirmed implementation differences.

### XenoAtom: reuse existing row models

Source: [Phase B XenoAtom, lines 421–447](https://github.com/g5becks/tui_bench/blob/main/candidates/XenoAtom/Program.cs#L421-L447); [Phase C XenoAtom, lines 467–486](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L467-L486).

For the default symbol-ascending, unfiltered view, existing objects are updated in place:

```csharp
foreach (var q in allQuotes)
{
    if (rowModels.TryGetValue(q.Symbol, out var rm))
        rm.Update(q);
}
```

The document is rebuilt when another filter/sort configuration is active. The default path avoids reconstructing every row.

### Hex1b: copy the watchlist for each market batch

Source: [Phase B Hex1b, lines 344–357](https://github.com/g5becks/tui_bench/blob/main/candidates/Hex1b/Program.cs#L344-L357); [Phase C Hex1b, lines 404–416](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L404-L416).

```csharp
if (string.IsNullOrWhiteSpace(filterText) &&
    sortColumn == WatchlistSortColumn.Symbol && sortAsc)
    visibleQuotes = [.. allQuotes];
```

This creates a new list for every applicable batch, even when the order and membership have not changed. The custom `ListTableDataSource<T>` also allocates slices in `GetItemsAsync` and uses a linear search for `GetIndexForKeyAsync`. Its collection-changed event has no-op accessors. Those decisions should be reviewed before attributing allocations to Hex1b's declarative architecture.

Source: [Phase C Hex1b data source](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L481-L499).

### TUIKit: filter, sort, bind, and select again

Source: [Phase B TUIKit, lines 149–167](https://github.com/g5becks/tui_bench/blob/main/candidates/TUIKit/Program.cs#L149-L167); [Phase C TUIKit, lines 202–220](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L202-L220).

```csharp
visibleQuotes = TradingWorkspaceLogic.FilterAndSortWatchlist(
    allQuotes, filterText, sortColumn, sortAsc);
watchlistTable.Bind(visibleQuotes);
```

TUIKit also restores selection and requests rendering. This path is called in response to market batches rather than only when membership, sorting, or filtering requires it. Phase C TUIKit dispatches after draining available channel events, whereas XenoAtom and Hex1b have separate approximately 50 ms coalescing loops. These are not equivalent UI update policies.

### Why it matters

In S4 (5,000 symbols, nominal 100 updates/s, five seconds), the reported allocations are 8.15 MB for XenoAtom, 330.96 MB for Hex1b, and 124.02 MB for TUIKit. The differences are real for these prototypes, but their causes cannot be assigned solely to the frameworks. Copying, rebinding, sorting, dispatch frequency, and control behavior are all possible contributors.

### Implementation guidance

- Maintain stable identity by symbol, order ID, position ID, or another domain key.
- Avoid rebuilding entire collections on every quote update where the framework offers a suitable incremental mechanism.
- Only re-sort/re-filter when the active predicate or ordering actually requires it. Define whether live price sorting is immediate or batched; keep it consistent across candidates.
- Replace repeated `allQuotes.FindIndex(...)` lookups with an index map or suitable keyed store if profiling warrants it. This lookup is present in the reviewed implementations and is not a framework limitation.
- Use each framework idiomatically. Do not impose a universal UI abstraction or require identical source code.
- If a framework genuinely requires full binding or reconstruction to deliver equivalent behavior, document that cost as part of the evaluation.

**Acceptance:** At identical generated workloads and consistent display-update policy, all candidates show correct visible values, stable selection, and correct ordering/filtering. Report remaining allocations and CPU with the implementation strategy documented.

## 4. TUI-02 — Verify XenoAtom's reactive row updates

**Priority:** High  
**Evidence:** Plain field assignment confirmed; stale-cell behavior not independently demonstrated.

Source: [Phase C XenoAtom, lines 499–509](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L499-L509).

```csharp
sealed class QuoteRowModel
{
    private InstrumentQuote _q;
    public QuoteRowModel(InstrumentQuote q) => _q = q;
    public void Update(InstrumentQuote q) => _q = q;
    public string Symbol => _q.Symbol;
    // Other getters format values from _q.
}
```

`Update` only replaces `_q`. There is no explicit `State<T>` mutation, property-change notification, document invalidation, or cell-change notification in this method. It is possible that framework behavior or another invalidation causes the grid to read the changed getters; the reviewed code does not establish that this happens reliably for each relevant update.

A live tick counter, changing account balance, or successful clean exit is insufficient to prove that watchlist cells refresh correctly. A stale table could produce deceptively favorable CPU, allocation, and PTY-byte results.

### Validation

1. Start a deterministic fixture with a known selected symbol and known visible price, change, and volume.
2. Change only that visible row, without resizing, changing selection, or triggering unrelated account/chart changes.
3. Assert the resulting cell buffer or decoded PTY screen contains the new values within the defined update interval.
4. Test visible and off-screen rows, scrolling, sorting, filtering, selection retention, and consecutive changes.
5. Inspect the upstream grid/document binding contract and use its intended notification mechanism where needed.
6. Repeat the allocation and bandwidth tests after correctness is demonstrated.

**Acceptance:** The latest expected visible quote is rendered without requiring unrelated redraws. The benchmark must not reward skipped UI work.

## 5. TUI-03 — Candle and indicator semantics differ

**Priority:** High  
**Evidence:** Confirmed.

Source: [Phase C XenoAtom, lines 437–440](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L437-L440); [Phase C Hex1b, lines 430–433](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L430-L433); [Phase C TUIKit, lines 391–396](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L391-L396).

XenoAtom:

```csharp
case CandleTickEvent ct when ct.Symbol == selectedSymbolState.Value:
    if (candles.Count > 0) candles[^1] = ct.Candle;
    dirtyChart = true;
    break;
```

Hex1b follows the same replacement-only pattern. TUIKit does additional work:

```csharp
case CandleTickEvent cEv when cEv.Symbol == selectedSymbol:
    if (cEv.IsNewCandle) candles.Add(cEv.Candle);
    else if (candles.Count > 0) candles[^1] = cEv.Candle;
    sma20 = TechnicalIndicators.CalculateSma(candles, 20);
    rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
    break;
```

| Operation | XenoAtom | Hex1b | TUIKit |
|---|---|---|---|
| Replace current candle | Yes | Yes | Yes |
| Append a new candle | No | No | Yes |
| Recalculate SMA20 on update | No | No | Yes |
| Recalculate RSI14 on update | No | No | Yes |

This discrepancy appears in Phase B as well. XenoAtom and Hex1b can display stale indicator values, and new-candle events can overwrite the previous bar rather than extending history. TUIKit performs additional full-series work that can be expensive for large histories. The contribution of that work to the measured allocation gap has not been isolated.

### Implementation guidance

- Share one deterministic candle and indicator update model across the benchmark implementations.
- Distinguish replacement of the forming candle from insertion of a new candle, including initial empty data, corrections, gaps, duplicate timestamps, and symbol/timeframe switches as applicable.
- Prefer incremental SMA/RSI where practical, reusing the project's existing indicator expertise rather than building a separate indicator engine for the benchmark.
- For a forming candle, ensure repeated updates replace provisional indicator state rather than permanently advancing rolling state multiple times.
- Validate incremental values against a trusted full-recomputation reference.
- Keep financial and indicator calculations separate from framework-specific rendering.

**Acceptance:** All finalists display the same OHLCV, SMA, and RSI values after an identical sequence containing replacements and new bars, including at large history sizes. Allocation comparisons use equivalent calculations.

## 6. TUI-04 — Rendering metrics measure different operations

**Priority:** High  
**Evidence:** Confirmed.

### Phase B invalid whole-session sample

Source: [Phase B XenoAtom, lines 454–456](https://github.com/g5becks/tui_bench/blob/main/candidates/XenoAtom/Program.cs#L454-L456).

```csharp
long firstFrame = tracker.BeginFrame();
await app.RunAsync(cts.Token);
tracker.EndFrame(firstFrame);
```

This measures the entire application lifetime, not the first rendered frame. In addition, the Phase B coalescing callback records state-update work as a frame sample (lines 425–446).

The committed [Phase B summary](https://github.com/g5becks/tui_bench/blob/main/results/processed/phase_b_summary.json) contains XenoAtom maximum "render" samples around 5,044 ms (S2), 5,048 ms (S4), and 5,056 ms (S5). These reflect the erroneous session sample, not evidence of multi-second frame stalls. They also distort aggregate percentiles, means, and any first-render metric derived from those samples.

### Phase C timing boundaries

| Candidate | What the reviewed code times |
|---|---|
| XenoAtom | Chart canvas callback |
| Hex1b | `BuildApp` widget construction |
| TUIKit | `MultiPanelChartWidget.Render` callback |

Sources: [XenoAtom canvas](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L122-L153), [Hex1b BuildApp](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L144-L149) and [end of BuildApp](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L377-L379), [TUIKit chart renderer](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L432-L456).

The reported soak samples are 245 for XenoAtom, 1,114 for Hex1b, and 3,309 for TUIKit. These are counts of instrumented operations, not demonstrably equivalent physical frames or refresh rates. Do not infer precise FPS from them.

### Corrected instrumentation

Separate the following measurements:

- Event receipt and state application.
- Queue delay before UI-thread dispatch.
- Widget construction/reconciliation or layout, where observable.
- Chart calculation and drawing callback duration.
- Framework render/flush completion, where supported.
- Bytes received through the PTY, with clearly specified sampling boundaries.
- Input-to-observable-screen-change latency: inject a known action and detect its expected rendered effect.
- Time to first meaningful screen and time to interaction readiness, distinct from time to first byte (which can be an ANSI capability query).

A PTY observes terminal output, not actual display pixels; do not call it physical display latency. Ensure all candidates use equivalent measurement boundaries for cross-framework comparisons. Keep internal timings for diagnosis but label them precisely.

**Acceptance:** Remove the whole-session sample, publish the measurement definitions, distinguish missing measurements from zero, and rerun representative latency benchmarks. Do not directly compare canvas-only time to widget-build time as full rendering speed.

## 7. TUI-05 — S5 stress-test workload mismatch

**Priority:** High  
**Evidence:** Confirmed discrepancy; cause not established.

Source: [Phase B summary](https://github.com/g5becks/tui_bench/blob/main/results/processed/phase_b_summary.json).

| Metric, S5 | XenoAtom | Hex1b | TUIKit |
|---|---:|---:|---:|
| Configured quote updates/s | 1,000 | 1,000 | 1,000 |
| Recorded events received | 73 | 340 | 343 |
| Recorded render samples | 22 | 95 | 269 |
| Total allocation, reported MB | 4.20 | 94.49 | 98.58 |

XenoAtom received roughly one fifth as many recorded events as the other implementations. In S4 it received 338, comparable to Hex1b's 337 and TUIKit's 343. This is a material confounder in the favorable S5 result.

Source: [simulation stream loop, lines 383–405](https://github.com/g5becks/tui_bench/blob/main/src/Benchmarks.Common/Simulation/SimulatedTradingService.cs#L383-L405).

The producer batches quote updates at a maximum nominal 50 Hz and uses a delay after doing work. The configured quote-update rate therefore is not the same as event count or necessarily the achieved rate. An event can represent multiple quotes; the stream also emits other event types. `StartStreaming` occurs before `Subscribe` in XenoAtom and Hex1b, but after subscription in TUIKit; this can also introduce unequal startup delivery.

Possible explanations include producer scheduling, task failures, channel dropping, differences in consumer behavior, or benchmark/run-specific problems. None is established by the current results alone.

### Validation

Record generated event count and generated individual quote count, by type; achieved production rate; subscriber registration; consumed events; dropped events; sequence gaps; coalesced updates; pending queue depth; and final state correctness. Use a deterministic event tape or an independently paced producer where useful. Report both throughput and overload behavior. Do not merely set the same command-line `--rate` and assume equivalent work.

**Acceptance:** Explain the original mismatch, demonstrate equivalent offered workloads, and verify the final state before comparing stress-test resource measurements.

## 8. TUI-06 — Thread ownership, lifecycle, and selection consistency

**Priority:** High  
**Evidence:** Shared-state patterns confirmed; specific races require reproduction.

Sources: [XenoAtom Phase C background loops](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L401-L497), [Hex1b Phase C background loops](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.Hex1b/Program.cs#L389-L479), [TUIKit Phase C background loops](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L341-L413).

The prototypes contain background tasks that modify lists, selected-symbol-related chart state, and dirty flags. UI code can read related state concurrently. Some updates use a lock or `app.Post`; others do not. A lock around quote updates does not establish ownership of all chart or UI state.

Examples to investigate:

- XenoAtom `dirtyWatchlist` and `dirtyChart` are set by one task and read/cleared by another. A set between the read and clear could be lost; no atomic exchange or synchronization is apparent in that code.
- XenoAtom reads `selectedSymbolState.Value` from the worker and mutates `candles` while UI commands can replace the selected symbol and candle list. Check framework thread-affinity rules and whether a delayed event can be applied to the wrong selection.
- Hex1b mutates positions, orders, activity lists, and candles outside its widget construction callback. Invalidation does not by itself guarantee a consistent snapshot.
- TUIKit updates indicator arrays and candles in the worker while the chart widget reads them. Its UI dispatch frequency also depends on the producer/consumer drain cadence.
- Some tasks are launched with `_ = Task.Run(...)`; cancellation is requested on shutdown, but the shown XenoAtom/Hex1b paths do not explicitly await those worker tasks before saving results. Check shutdown ordering, fault observation, and whether metrics are sampled while work is still in flight.
- XenoAtom's watchlist document rebuild updates `selectedSymbolState` but does not obviously synchronize the selected grid row or call `SelectSymbol` to reload candles when filtering changes the selected instrument. TUIKit's rebuild similarly assigns `selectedSymbol` directly. Test this instead of assuming selection and chart remain consistent.
- XenoAtom's watchlist selection handler is tied to certain key presses. Verify mouse selection and programmatic selection update the chart too.
- Global single-letter commands and the `q` exit gesture need testing while a text field or editor has focus. Confirm typing a script cannot accidentally trigger trading actions, navigation, or shutdown.
- Simulated order submission callbacks should not update a disposed or superseded dialog, permit an ambiguous resubmission, or use a symbol different from the frozen order context. The current examples are prototypes, not a validated order lifecycle implementation.

### Implementation guidance

Keep a clear owner for UI state. Use immutable snapshots or bounded, safely coalesced batches, applying framework state mutations on the proper UI thread. Use sequence numbers or generations for selected-symbol changes and async responses. Avoid unbounded `Post` queues. Track and await long-lived workers, observe exceptions, and dispose subscriptions in an orderly shutdown.

Use the simplest mechanism that satisfies correctness; do not introduce an elaborate architecture simply to replace small prototype loops.

**Acceptance:** Deterministic stress tests show no lost invalidations, cross-symbol contamination, inconsistent chart/indicator snapshots, unexpected selection changes, duplicated subscriptions, unobserved task faults, or actions caused by text entry. Shutdown drains/cancels work according to documented policy.

## 9. TUI-07 — Lossy event channels must distinguish event semantics

**Priority:** High  
**Evidence:** Confirmed simulation design; no production event loss established.

Source: [SimulatedTradingService.Subscribe](https://github.com/g5becks/tui_bench/blob/main/src/Benchmarks.Common/Simulation/SimulatedTradingService.cs#L145-L152) and [Publish](https://github.com/g5becks/tui_bench/blob/main/src/Benchmarks.Common/Simulation/SimulatedTradingService.cs#L421-L428).

```csharp
Channel.CreateBounded<SimulationEvent>(new BoundedChannelOptions(boundedCapacity)
{
    FullMode = BoundedChannelFullMode.DropOldest,
    SingleReader = true,
    SingleWriter = false
});
```

The simulator broadcasts quote batches alongside position, order, account, connection, and activity events through this mechanism. `TryWrite` alone is not a count of all evictions when using `DropOldest`.

For a benchmark this can conceal workload discrepancies. In a trading interface, silently losing an order-state transition or connection failure is a much more important concern than dropping superseded price ticks.

### Implementation guidance

- Coalesce replaceable market quotes by key where appropriate.
- Preserve authoritative order, position, risk, and connection semantics, or detect gaps and explicitly resynchronize using an authoritative snapshot/revision protocol.
- Do not blindly retry unknown order outcomes. The backend must own reconciliation and idempotency.
- Clearly label disconnected or stale data. A responsive UI must not imply that cached information is current.
- Keep the engine independent of UI lifetime; closing, crashing, or disconnecting a terminal session must not stop automated trading.
- Do not choose a final transport or introduce a new message bus solely as a consequence of this benchmark.

**Acceptance:** Under deliberate queue saturation, latest quote state converges and important lifecycle state cannot silently disappear. Verify simulated command deduplication, frozen confirmation parameters, slow responses, unknown outcomes, and reconnect/resync behavior.

## 10. TUI-08 — Terminal restoration and protocol handling

**Priority:** High before distributing a real terminal client.  
**Evidence:** Observed in the original reports; not independently reproduced during this static review.

Sources: [Screening report](reports/SCREENING_REPORT.md), Phase A empirical findings; [Comparative report](reports/COMPARATIVE_REPORT.md), section 3.3.

All three finalists restore terminal state on the normal scripted exit. Abnormal signal handling showed different results:

| Candidate | Reported signal behavior |
|---|---|
| XenoAtom | Restored alternate screen and cursor on SIGINT/SIGTERM but left mouse modes 1000, 1003, and 1006 enabled. |
| Hex1b | Restored cursor and mouse modes but left the alternate screen active on SIGINT/SIGTERM. |
| TUIKit | Clean SIGINT exit; leaked alternate-screen, cursor, and mouse state on SIGTERM. |

Phase A also reports a potentially interleaved ANSI startup sequence from XenoAtom: the beginning of `CSI ?1049h` was separated from its remaining bytes by capability queries. This is worth investigating as a possible terminal-output ordering defect, not merely a cosmetic anomaly. Inspect the original terminal recording and raw bytes before assigning responsibility; a capture/parser issue is also possible.

### Implementation guidance

- Reproduce failures with the smallest framework-native program, both within and outside the existing PTY harness.
- Inspect framework initialization/disposal and signal handling before adding manual terminal-reset sequences.
- Ensure signal handlers request orderly cancellation and allow the application to restore its own terminal state. Evaluate `PosixSignalRegistration` for Unix signals; do not assume it alone is a cross-platform solution.
- If an explicit fallback cleanup is necessary, make it idempotent and coordinate it with the framework so cleanup writes cannot race rendering. Restore only modes owned by the application where practical; do not indiscriminately reset the user's terminal.
- Test normal exit, Ctrl+C, SIGINT, SIGTERM, initialization failure, background faults, resize during shutdown, and EOF/disconnect. No application can guarantee cleanup after an uncatchable SIGKILL or equivalent abrupt termination.
- Prepare minimal upstream repros when actual upstream defects are established. Do not publish issues or maintain a fork without a concrete need and appropriate authorization.

**Acceptance:** The supported exit paths leave terminal echo, input mode, cursor, alternate screen, mouse tracking, paste, and keyboard modes usable. Document unrecoverable termination cases separately. Startup sequences remain valid under repeated execution.

## 11. TUI-09 — Benchmarks are too short to establish steady-state behavior

**Priority:** Medium; high if performance is being used to decide between finalists.  
**Evidence:** Confirmed script durations and reported scope.

Sources: [Phase B runner](https://github.com/g5becks/tui_bench/blob/main/scripts/run_phase_b_benchmarks.py#L30-L45), [Phase C soak runner](https://github.com/g5becks/tui_bench/blob/main/scripts/run_phase_c_soak.py#L27-L45), [soak data](https://github.com/g5becks/tui_bench/blob/main/results/processed/phase_c_soak.json).

Phase B scenarios typically run for four or five seconds. Initialization, JIT compilation, text highlighting setup, allocation, and shutdown can dominate such short samples. The Phase C soak lasts 60 seconds, which is a useful smoke test but cannot establish multi-hour stability or the absence of leaks.

Reported 60-second results:

| Metric | XenoAtom | Hex1b | TUIKit (default) |
|---|---:|---:|---:|
| Average process CPU | 4.65% | 8.99% | 9.94% |
| Total allocation (reported MB) | 93.31 | 348.49 | 1,177.88 |
| Final RSS (reported MB) | 113.23 | 80.91 | 78.64 |
| Peak RSS (reported MB) | 133.47 | 112.25 | 78.64 |
| Recorded GC counts (Gen0/1/2) | 13/6/2 | 44/7/1 | 148/12/1 |
| PTY output (bytes) | 64,000 | 45,400 | 52,443 |

XenoAtom allocates less but retains more process memory in this particular run. Total allocations are not retained heap size, and neither a high allocation rate nor an increase from initial RSS proves a memory leak. GC collection counts do not measure pause durations. The CPU metric is a process CPU-time/wall-time ratio rather than necessarily a percentage of total machine capacity. The scripts divide memory values by 1024², so label those measurements MiB in corrected reports.

TUIKit's `IdleFps=1` reduced the short idle test's allocation from about 79.2 to 22.0 reported MB, but the active soak's `IdleFps=2` still allocated 1,175.01 reported MB. This suggests that throttling idle frames alone does not solve the active update workload. Investigate rebinding, full-series calculations, and active rendering separately before attributing the entire difference to the framework.

### Suggested verification

- Correct TUI-01 through TUI-07 first; otherwise longer runs merely strengthen a confounded comparison.
- Measure startup separately. For steady-state benchmarks, warm up until initialization is complete, then start a defined measurement window (e.g., 60 seconds or longer).
- Run multiple repetitions on the same host, runtime, terminal dimensions, and deterministic workload; rotate candidate order and avoid concurrent heavy development loads where possible.
- Compare a true idle interface, typical quote flow, large watchlist, and one stress scenario. Report median, spread, and anomalous runs.
- Run a representative two-hour soak on the selected framework and, if necessary, its strongest remaining competitor. Include editor/dialog open-close cycles, symbol switches, resizing, chart navigation, and reconnect simulation. Longer overnight tests may be useful before production, but are not necessary to establish every architectural preference.
- Track post-warm-up RSS, managed heap, allocation rate, GC pause information where available, queue growth, responsiveness, and failures over time.
- Avoid unbounded measurement storage in long-running experiments. `LatencyRecorder` currently appends every sample to a list; use bounded/streaming summaries or periodic export when needed, and separate instrumentation growth from application growth.

Source: [Metrics.cs](https://github.com/g5becks/tui_bench/blob/main/src/Benchmarks.Instrumentation/Metrics.cs).

**Acceptance:** Repeated, comparable steady-state runs establish resource and latency behavior. Long-running stability claims are based on actual extended measurements, with startup and instrumentation overhead distinguished.

## 12. TUI-10 — Shared chart implementation versus framework-native extensibility

**Priority:** Medium.  
**Evidence:** Confirmed shared renderer usage; native capability limits require testing.

Both XenoAtom and TUIKit use `ChartViewportEngine.ComputeViewport` and `RenderColorMultiPanelChart`. The XenoAtom canvas translates the resulting character cells to `ctx.SetPixel(...)`; TUIKit translates the same cells to `surface.Set(...)`. This explains why the charts in the owner's two screenshots look nearly identical.

Sources: [XenoAtom chart callback](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L122-L153), [TUIKit chart callback](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L432-L456).

The successful 100,000-bar tests are useful evidence that the shared viewport approach integrates with the frameworks. They do not independently prove that one framework has superior financial charting support or that all chart-related operations are O(viewport). Initial history loading, indicator recomputation, auto-ranging, zooming, and allocation may have different complexity. The code also computes minimum render dimensions with `Math.Max` even if the actual canvas is smaller; verify clipping/bounds behavior on very small terminals.

### Implementation guidance

Preserve a framework-independent chart model and viewport logic where justified. A focused native XenoAtom canvas proof of concept should demonstrate true-color OHLC bodies/wicks, volume, SMA and other overlays, indicator panes, price/time axes, trade markers, crosshair inspection, keyboard/mouse navigation, pan/zoom, and live candle updates. Ensure all panes share consistent time coordinates and financial values.

Investigate half-block/Braille rendering if it improves legibility. Advanced protocols (Kitty graphics/Sixel) are optional enhancements, not prerequisites for a functional SSH interface. Do not build an entire general-purpose charting library or duplicate the indicator engine for this proof.

**Acceptance:** The chosen framework provides sufficient custom drawing and input capabilities without invasive framework modifications; chart correctness, clipping, and responsiveness are demonstrated on actual rendered output.

## 13. TUI-11 — Visual presentation is largely an implementation choice

**Priority:** Medium; relevant to usability and implementation ergonomics, not a standalone reason to reject a framework.  
**Evidence:** Confirmed code and owner preference; exact XenoAtom styling parity is not yet demonstrated.

The owner prefers the TUIKit prototype's neutral near-black background, cyan selection and focus treatment, compact flat tabs, wide tables, and structured keyboard hints over XenoAtom's blue background and desktop-like default styling.

The code shows why the prototypes look different:

- XenoAtom constructs `Border`, `VStack`, `DataGridControl`, `TabControl`, and `TabPage` without an application-specific theme or detailed control styles. Its footer is a single plain `TextBlock`.
- TUIKit uses `FramedStack`, `DataTable<T>` with `StretchLastColumn = true`, `TabView`, and a dedicated `StatusBar` with separate key/description entries. It uses framework defaults that happen to align better with the desired aesthetic.

Sources: [XenoAtom watchlist](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L111-L120), [XenoAtom tabs/footer](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.XenoAtom/Program.cs#L216-L242), [TUIKit layout](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L52-L108), [TUIKit status bar](https://github.com/g5becks/tui_bench/blob/main/candidates/PhaseC.TUIKit/Program.cs#L161-L169).

XenoAtom documents application themes and control-specific styles, including color and glyph customization: [Styling and themes documentation](https://xenoatom.github.io/terminal/docs/styling/). Confirm the APIs against the selected package version. The exact desired appearance may require layout changes or small custom components in addition to a theme; it is not established that every default TUIKit control can be reproduced through color overrides alone.

### Desired styling direction

- Neutral near-black background and subtle surface differentiation.
- Cyan or configurable accent color; high-contrast selected rows.
- Minimal borders; accent focus indicators; distinguish selected, focused, hovered, and inactive states.
- Flat, compact tabs rather than button-like chrome.
- Tables that distribute space intelligently, keep financial values right-aligned, and adapt to narrow terminals.
- Positive/negative financial coloring supplemented by signs or text, not color alone.
- Structured, accent-colored keyboard shortcuts.
- Minimal wasted space, while keeping chart scales and labels legible.
- Preserve terminal-native behavior and color fallbacks.

For a later styling proof, centralize the visual choices in reusable native theme/style definitions. Preserve the original theme for comparison. Capture actual screenshots at 80x24, 120x40, and 160x50; compare equivalent tabs and focus states. Distinguish theme changes from layout changes and custom controls. User-selectable themes could be valuable in the final terminal application, but building a full theme ecosystem is outside this validation task.

The original reports also use narrow-layout deficiencies to eliminate Terminal.Gui, SharpConsoleUI, and Jumbee. Those are real prototype observations, but distinguish adjustable padding, layout choices, and control composition from hard framework limitations. Do not revisit eliminated frameworks without a material reason.

**Acceptance:** Demonstrate that the preferred visual style can be obtained without rewriting substantial built-in control infrastructure. Confirm no correctness or responsiveness regression from styling changes.

## 14. TUI-12 — Automated test breadth and safety coverage

**Priority:** Medium; high for production-facing trading interactions.  
**Evidence:** Original reports document the executed tests, not comprehensive production coverage.

The initial evaluation reports 11/11 PTY checks for each of six Phase B candidates, four shared tests, and four candidate/headless tests. This establishes useful interaction smoke coverage. It does not prove all chart updates, editor functionality, concurrency behavior, or trading command safety.

Expand targeted tests rather than maximizing test count:

- Deterministic rendered-value assertions for quotes, positions, order status, account information, and chart overlays.
- Stable selection during sorting/filtering, mouse selection, focus traversal, and resize.
- Form decimal accuracy, locale handling, cancellation, frozen order parameters, and editing during background updates.
- Duplicate action protection, delayed/unknown outcomes, disconnected/stale state, and resynchronization.
- Script editing, paste, undo/redo, search, syntax highlighting, unsaved changes, and hotkey isolation.
- Correct shutdown and cancellation, terminal restoration, subscription lifecycle, and background task faults.

The proposed F# development environment is a future opportunity, not an already completed IDE. XenoAtom + TextMateSharp has demonstrated syntax highlighting; that is distinct from compiler diagnostics, completion, navigation, and language-aware validation. When those features become relevant, a minimal proof using FSharp.Compiler.Service (or an external compiler service where advantageous) should establish asynchronous diagnostics, completion, cancellation, and editor-state preservation. Do not implement a scripting runtime as part of choosing a TUI framework.

**Acceptance:** Critical UI semantics have repeatable automated tests and observed rendered output, not just assertions that the process starts and exits.

## 15. TUI-13 — NativeAOT and packaging claims require qualification

**Priority:** Medium.  
**Evidence:** Original comparative report, section 3.4; final recommendation, section 7.

| Candidate | macOS ARM64 NativeAOT binary | Published directory | Reported runtime verification |
|---|---:|---:|---|
| XenoAtom | 13.49 MB | 38.56 MB | Pass |
| Hex1b | 6.55 MB | 31.11 MB | Fail |
| TUIKit | 11.15 MB | 25.25 MB | Pass |

The entire distributed directory, including required assets and dependencies, matters more than the executable size alone. Cross-RID single-file publication succeeded for XenoAtom and TUIKit on Linux x64/ARM64 and Windows x64. This was not native execution verification on those systems, and these cross-RID outputs are not the same as verified cross-platform NativeAOT binaries.

The reported twelve IL2026/IL3050 warnings were attributed to shared reflection-based JSON serialization in `WorkspaceConfig.cs` and `Metrics.cs`, not framework warnings. The report also notes a one-second runtime snapshot window that caused some trimmed binaries to fail readiness checks due to slower startup. This does not establish why Hex1b's AOT check failed; examine its stderr, exit status, readiness, and behavior before treating the failure as intrinsic incompatibility.

Hex1b's Windows single-file publication reportedly fails with NETSDK1152 due to duplicate `OpenConsole.exe` files from native package assets. Investigate a supported packaging correction or upstream fix before treating it as a permanent framework limitation.

### Implementation guidance

- Use source-generated JSON metadata where it is appropriate to the actual serializer contracts, rather than suppressing trim/AOT warnings.
- Verify that the selected editor and TextMate grammar assets work from a clean published directory, including actual editing and highlighting rather than process launch alone.
- If considering FSharp.Compiler.Service, establish its own runtime and AOT constraints; the current editor proof does not prove compatibility of a full F# compiler-service integration.
- Test ordinary framework-dependent and self-contained deployment first. NativeAOT is desirable, not a requirement.
- An independent terminal client could potentially be NativeAOT while the trading backend remains JIT compiled, but do not redesign the engine or plugin architecture to force that outcome.
- Report publication and native execution as separate statuses. Use adequate readiness timeouts and distinguish first byte from actual usable screen.

**Acceptance:** Verified distribution behavior on required target systems, with complete artifact sizes, runtime assets, warning disposition, and clearly documented limitations.

## 16. TUI-14 — Correct weighted decision scores

**Priority:** Medium.  
**Evidence:** Independently recalculated from the published criterion scores and weight profiles in `reports/FINAL_RECOMMENDATION.md`, section 2.

The reported baseline and sensitivity totals do not consistently equal the weighted sums of the displayed category scores. The following values were recalculated using `sum(score * weight) / 100`; they preserve the original category judgments, which may themselves change after corrected benchmarks.

| Candidate | Published baseline | Corrected baseline |
|---|---:|---:|
| XenoAtom | 9.16 | 9.144 |
| Hex1b | 8.07 | 8.076 |
| TUIKit | 7.86 | 7.940 |
| SharpConsoleUI | 7.07 | 7.082 |
| Jumbee.Console | 6.37 | 6.408 |
| Terminal.Gui | 5.24 | 5.268 |

| Weight profile | XenoAtom | Hex1b | TUIKit |
|---|---:|---:|---:|
| Baseline | 9.144 | 8.076 | 7.940 |
| SSH-first | 8.880 | 8.140 | 8.190 |
| F# and AOT-first | 9.347 | 7.641 | 7.822 |

The winner is unchanged. With the published SSH-first weights, however, TUIKit moves slightly ahead of Hex1b, rather than remaining third. This is a property of the entire weighted model, not a claim that TUIKit has lower SSH bandwidth.

The reported weights also differ from the initial evaluation directive (which allocated a separate category for custom financial charting and greater weight to architecture/developer experience). Changing weights is reasonable when justified; document why the final model reflects product priorities and retain alternative profiles. Avoid letting uncertain performance measurements dominate the score.

### Implementation guidance

Store criteria, category scores, weights, and evidence references in machine-readable data. Compute totals programmatically, assert that weights sum to 100%, and generate the report tables from those inputs. Include a rubric and rationale for subjective scores. Mark unverified capabilities as unknown or conditional rather than silently treating them as failures or successes. Avoid implying that differences of a few hundredths represent meaningful experimental precision.

**Acceptance:** Reproducible arithmetic, transparent scoring assumptions, and a recommendation that remains defensible without false numerical precision.

## 17. TUI-15 — Framework health and source architecture

**Priority:** Medium.  
**Evidence:** The original reports provide license and maturity assessments, but the independent review did not inspect upstream source internals or verify the complete dependency licensing.

XenoAtom's reactive retained-mode programming model is attractive for a C# application that values composability and functional-core separation. The reported F# editor and data-grid support may save meaningful engineering effort. Validate these advantages through actual use rather than assuming the framework is architecturally equivalent to SolidJS or that its young ecosystem has no risk.

A focused upstream source review, if needed before adoption, should examine:

- `State<T>` dependency tracking and UI-thread affinity, especially in data-grid getters.
- Layout invalidation, rendering/differencing, and terminal capability/protocol handling.
- Data-grid virtualization, stable identity, and incremental row notification.
- Canvas extension mechanisms, editor document model, syntax tokenization, and disposal.
- Headless drivers and actual regression-test coverage.
- API stability, release and breaking-change history, maintainers, issue responsiveness, and dependency footprint.
- Actual license files and redistribution requirements for the selected framework and dependencies.

Do not use GitHub stars or number of controls as substitutes for source quality and maintainability. Do not start maintaining a fork simply because upstream improvements could be desirable. The reports identify permissive licenses for the finalists; verify the selected versions and extensions before distribution.

**Acceptance:** A short evidence-backed assessment of whether likely custom controls and future maintenance fit the product, with important known issues and reasonable mitigations. No need for a comprehensive audit of all eliminated frameworks.

## 18. TUI-16 — Benchmark runner failure visibility

**Priority:** Medium.  
**Evidence:** Confirmed script behavior; no assertion that the original runs actually reused stale files.

Sources: [Phase B runner](https://github.com/g5becks/tui_bench/blob/main/scripts/run_phase_b_benchmarks.py#L52-L105), [Phase C soak runner](https://github.com/g5becks/tui_bench/blob/main/scripts/run_phase_c_soak.py#L29-L70).

The scripts remove the expected metrics file but use `subprocess.run(..., check=False, stdout=DEVNULL, stderr=DEVNULL)`. They then load any existing PTY JSON and use fallbacks such as `(value or 0)` for missing measurements. A failed harness invocation, incomplete metrics, or leftover PTY output could therefore obscure failures or make unavailable values look like favorable zeros. The Phase B runner rotates candidate order, which is useful, but does not itself provide multiple independent repetitions of each workload.

### Implementation guidance

Use unique run directories or clear all expected outputs. Preserve process exit codes, stderr, timestamps, version/commit identifiers, and raw data. Validate expected schemas, workload completion, and process status before producing a valid benchmark row. Keep missing values null/unavailable. Fail explicitly or mark the run invalid if required evidence is absent. Treat intentional signal-termination tests according to their own expected outcomes. Preserve the original runs and do not silently replace them.

**Acceptance:** Deliberately fail a candidate/harness and verify that no stale data or invented zero measurements enter the comparison.

## 19. TUI-17 — Real SSH and platform verification remain outstanding

**Priority:** Medium before final deployment.  
**Evidence:** Original comparative report and final recommendation explicitly document limitations.

All direct runtime tests were on the reported macOS ARM64 host. Other runtime identifiers were publication-tested only. The PTY tests used `xterm-256color`, `xterm-ghostty`, and `screen-256color`, plus simulated latency. A `TERM` setting does not establish behavior in the named terminal emulator or actual tmux. Live tmux was blocked by an unconfigured mise shim. Mobile SSH clients were not exercised.

The soak's measured raw PTY output is modest for all three finalists. XenoAtom's 64,000 bytes/min versus Hex1b's 45,400 bytes/min differs by approximately 1.12 decimal MB/hour if that particular workload is extrapolated linearly. This is not measured SSH traffic; compression, transport overhead, content changes, terminal latency, and user interactions can change actual results. The bandwidth difference alone is unlikely to justify sacrificing a much better framework fit unless real remote usage reveals issues.

### Implementation guidance

Test actual Ghostty, SSH to Linux, tmux attach/detach/resize, and at least one representative mobile SSH client when accessible. Also validate Windows Terminal and other required deployment platforms. Check Unicode widths, keyboard/mouse input, paste and clipboard behavior, terminal mode cleanup, resizing, and connection loss/recovery. Measure observable responsiveness under realistic latency and limited bandwidth. Do not require advanced graphics protocols for essential features.

Use authorized environments only; do not modify unrelated development infrastructure, install global tools, or create external resources simply to close every validation item.

**Acceptance:** Clearly distinguish actual target-platform execution from simulation and cross-publication. Provide concise manual reproduction steps for any unavailable environment.

## 20. Suggested sequence when implementation work begins

The priorities below are intended to avoid repeating the entire original evaluation or creating an open-ended benchmark project. Adjust them to the then-current code and product requirements.

### Gate A — Resolve decision-changing uncertainty

1. Pin the reviewed benchmark revision and chosen framework versions; preserve all original evidence.
2. Fix measurement boundaries and runner failure handling (TUI-04, TUI-16).
3. Establish equivalent generated/consumed event workloads and deterministic screen correctness (TUI-01, TUI-02, TUI-03, TUI-05).
4. Make the minimal concurrency/lifecycle corrections needed for reliable tests (TUI-06, TUI-07).
5. Repeat a small representative set of benchmarks on the three finalists with warm-up and multiple repetitions.
6. Recalculate the decision matrix and confirm whether XenoAtom remains the preferred framework.

Do not reopen all 18 framework investigations unless new evidence materially challenges the shortlist. Do not force equal measured costs by introducing artificial UI abstractions. A missing native capability may legitimately increase a framework's implementation effort.

### Gate B — Validate the chosen framework's important capabilities

1. Demonstrate the TUIKit-inspired visual style through native theming and layout.
2. Prove the needed financial canvas and interaction extension points.
3. Reproduce and resolve relevant terminal lifecycle/protocol defects.
4. Perform targeted source/maintenance review and runtime packaging validation.
5. Run an extended realistic soak and actual remote terminal tests where feasible.

Defer compiler-service integration, advanced graphics, extensive theme systems, and other optional capabilities until they affect an actual product requirement. A compact proof is sufficient if the capability could change the framework decision.

### Gate C — Use the findings in the actual application

- Keep the terminal client independent of the trading engine's lifecycle and preserve existing API/domain contracts. The eventual transport and hosting arrangement remain decisions for the actual application architecture.
- Use framework-native UI state and controls at the boundary, with authoritative order handling, financial calculations, broker connections, and risk management remaining backend responsibilities.
- Reuse chart models and other domain-neutral logic where it meets the product's quality bar. Avoid copying prototype simulation, hotkeys, order submission logic, or lifecycle assumptions directly into a live application.
- Integrate with the existing .NET architecture and test/tooling conventions rather than introducing a second application architecture or project-wide migration.
- Keep personal trading readiness and safety above cosmetic polish. Avoid speculative infrastructure and owner administration.

## 21. Final assessment and limits

| Dimension | Current conclusion |
|---|---|
| Framework preference | XenoAtom, provisional |
| Default visual design preference | TUIKit |
| Reactive retained-mode programming | XenoAtom is promising |
| Declarative programming | Hex1b is promising |
| Integrated syntax-highlighted editor | XenoAtom has a demonstrated advantage in the initial prototypes |
| Dependency simplicity | TUIKit has the reported zero-third-party-dependency core |
| Allocation/CPU ranking | Observed prototype advantage for XenoAtom; correct workload and correctness discrepancies before attributing it to framework efficiency |
| Latency ranking | Not established by equivalent measurement boundaries |
| Remote efficiency | Hex1b had lowest raw output in the reported soak; actual SSH performance remains to be demonstrated |
| NativeAOT | Encouraging macOS evidence for XenoAtom/TUIKit; not proof of all feature/target combinations |
| Production readiness | Not established by the benchmark |

The initial investigation provided a credible shortlist and real prototypes. The important next step is not endless framework comparison: it is verifying equivalent functionality and resolving the specific issues above when doing so becomes useful to actual terminal-client implementation.

The static review establishes the cited code differences and reported data, not the magnitude of the effect each correction will have. Treat risks as hypotheses until tested. The provisional recommendation could change after fairer measurements; the visual preference is not evidence of a fundamental styling limitation. Preserve these distinctions in future decision records.
