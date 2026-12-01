# .NET Terminal UI Framework — Architecture Validation & Comparative Benchmark (`tui_bench`)

Independent, evidence-driven evaluation of .NET terminal user interface (TUI) frameworks on `.NET 11` (`11.0.100`) to select the long-term foundation for a persistent, responsive, swing-trading terminal workstation.

## Key Reports

- [Screening Report (Phase A)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/SCREENING_REPORT.md) — 18 frameworks researched, 15 probed in PTY, 6 advanced to Phase B.
- [Comparative Report (Phase B & C)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/COMPARATIVE_REPORT.md) — Equivalent prototypes, automated tests, Scenarios S1–S10, chart/F#-editor scaling, SSH/signal behavior, packaging/NativeAOT, and 60s soak results.
- [Final Recommendation (Phase D)](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/reports/FINAL_RECOMMENDATION.md) — Weighted decision matrix, sensitivity analysis, architectural integration blueprint, and next steps (**Primary Recommendation: `XenoAtom.Terminal.UI 3.12.0`**).

## Structure

- `docs/` — [environment.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/docs/environment.md) and [framework-inventory.md](file:///Users/takinprofit/.gemini/antigravity/scratch/tui_bench/docs/research/framework-inventory.md)
- `src/` — `Benchmarks.Common`, `Benchmarks.Instrumentation`, `Benchmarks.Workloads`
- `candidates/` — 15 Phase A probes (`probes/`), 6 Phase B dashboards (`TerminalGui`, `XenoAtom`, `SharpConsoleUI`, `Hex1b`, `Jumbee`, `TUIKit`), and 3 Phase C finalists (`PhaseC.XenoAtom`, `PhaseC.Hex1b`, `PhaseC.TUIKit`)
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

# Phase C deep evaluation, packaging/NativeAOT, and 60s soak
python3 scripts/run_phase_c_eval.py
python3 scripts/measure_packaging.py
python3 scripts/run_phase_c_soak.py
```
