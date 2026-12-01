# .NET Terminal UI Framework — Architecture Validation & Comparative Benchmark (`tui_bench`)

Independent, evidence-driven evaluation of .NET terminal user interface (TUI) frameworks on `.NET 11` (`11.0.100`) to select the long-term foundation for a persistent, responsive, swing-trading terminal workstation.

## Key Reports

- **[V2 Re-Evaluation Comparative Report](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/V2_COMPARATIVE_REPORT.md)** — Parity-verified V2 finalist evaluation (`V2.XenoAtom`, `V2.Hex1b`, `V2.TUIKit`) addressing `TUI-01`..`TUI-17` with warmed 3-rep benchmarks, PTY input latency, 4-mode signal restoration, zero-warning NativeAOT packaging, and 180s active soak.
- **[V2 Final Recommendation](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/V2_FINAL_RECOMMENDATION.md)** — Updated programmatic scoring & guardrails (**Primary Recommendation: `XenoAtom.Terminal.UI 3.12.0`**).
- [Screening Report (Phase A)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/SCREENING_REPORT.md) — 18 frameworks researched, 15 probed in PTY, 6 advanced to Phase B.
- [Baseline Comparative Report (Phase B & C)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/COMPARATIVE_REPORT.md) — Original baseline results preserved untouched (`results/processed/`).
- [Baseline Final Recommendation (Phase D)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/FINAL_RECOMMENDATION.md) — Original baseline decision preserved untouched.

## Structure

- `docs/` — [environment.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/docs/environment.md) and [framework-inventory.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/docs/research/framework-inventory.md)
- `src/` — `Benchmarks.Common`, `Benchmarks.Instrumentation`, `Benchmarks.Workloads`
- `candidates/` — 15 Phase A probes (`probes/`), 6 Phase B dashboards (`TerminalGui`, `XenoAtom`, `SharpConsoleUI`, `Hex1b`, `Jumbee`, `TUIKit`), 3 Phase C finalists (`PhaseC.*`), and 3 parity-verified V2 finalists (`V2.XenoAtom`, `V2.Hex1b`, `V2.TUIKit`)
- `tests/` — `Common.Tests` and `CandidateTests` (xUnit + headless framework drivers)
- `scripts/` — `pty_harness.py`, `verify_phase_b_pty.py`, `run_phase_b_benchmarks.py`, `run_phase_c_eval.py`, `measure_packaging.py`, `run_phase_c_soak.py`
- `results/` — Raw JSONs, VT screen captures (`screenshots/phase_b/`, `screenshots/phase_c/`), and processed summaries (`processed/`)

## Quick Reproduction

```bash
export DOTNET_CLI_HOME="$PWD/.dotnet_home"
export NUGET_PACKAGES="$PWD/.nuget_pkgs"

# Unit & headless UI driver tests
dotnet test tests/Common.Tests/Common.Tests.csproj -c Release -m:1 --disable-build-servers
dotnet test tests/CandidateTests/CandidateTests.csproj -c Release -m:1 --disable-build-servers

# Phase B PTY verification & full benchmark matrix
python3 scripts/verify_phase_b_pty.py
python3 scripts/run_phase_b_benchmarks.py

# V2 parity-verified evaluation (warmed benchmarks, signals, packaging/AOT, 180s soak, reports)
python3 scripts/verify_v2_signals.py
python3 scripts/run_v2_benchmarks.py
python3 scripts/measure_v2_packaging.py
python3 scripts/run_v2_soak.py 180
python3 scripts/generate_v2_reports.py
```
