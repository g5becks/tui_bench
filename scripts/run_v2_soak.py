#!/usr/bin/env python3
"""
V2 Extended Multi-Minute Active Soak Test (TUI-09, TUI-16).
Runs each V2 finalist under a real interactive PTY with active workspace interactions
(F# script tab, Order modal, Chart zoom/pan/crosshair, repeated resize) for 180 seconds
at 20 updates/s after a 5s warm-up, checking final steady-state resource consumption & GC deltas.
"""
import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
OUT_DIR = ROOT / "results" / "v2" / "raw" / "soak"
PROCESSED_PATH = ROOT / "results" / "v2" / "processed" / "v2_soak.json"
OUT_DIR.mkdir(parents=True, exist_ok=True)
PROCESSED_PATH.parent.mkdir(parents=True, exist_ok=True)

CANDIDATES = [
    ("V2.XenoAtom", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom"),
    ("V2.Hex1b", "./candidates/V2.Hex1b/bin/Release/net11.0/V2.Hex1b"),
    ("V2.TUIKit", "./candidates/V2.TUIKit/bin/Release/net11.0/V2.TUIKit"),
]


def run_soak(name: str, exe: str, soak_seconds: int = 180, warmup_seconds: int = 5) -> dict:
    slug = name.lower().replace(".", "_")
    metrics_path = OUT_DIR / f"{slug}_soak_metrics.json"
    pty_path = OUT_DIR / f"{slug}_soak_pty.json"
    if metrics_path.exists():
        metrics_path.unlink()
    if pty_path.exists():
        pty_path.unlink()

    actions = []
    # Active periodic interactions throughout the 180s soak
    for t in range(10, warmup_seconds + soak_seconds - 5, 15):
        actions.append(f"{t}.0:key:DOWN")
        actions.append(f"{t+1}.5:key:+")
        actions.append(f"{t+2}.5:key:,")
        if t % 30 == 10:
            actions.append(f"{t+4}.0:key:w")
        if t % 45 == 25:
            actions.append(f"{t+5}.0:resize:100x32")
            actions.append(f"{t+7}.0:resize:130x40")
        if t == warmup_seconds + 30 or t == warmup_seconds + 100:
            actions.append(f"{t+9}.0:snap:mid_{t}")
    actions.append(f"{warmup_seconds + soak_seconds - 8}.0:snap:final")

    print(f"[v2-soak] {name}: running {warmup_seconds}s warmup + {soak_seconds}s steady-state soak...", flush=True)
    proc = subprocess.run([
        sys.executable, str(HARNESS),
        "--cols", "130", "--rows", "40",
        "--timeout", str(warmup_seconds + soak_seconds + 15),
        "--script", ",".join(actions),
        "--json-out", str(pty_path),
        "--", exe, "--scenario", "11", "--rate", "20", "--candles", "2000",
        "--warmup", str(warmup_seconds), "--duration", str(soak_seconds), "--auto-exit",
        "--metrics-out", str(metrics_path)
    ], cwd=ROOT, capture_output=True, text=True)

    if proc.returncode != 0:
        raise RuntimeError(f"Soak harness failed for {name}: rc={proc.returncode}\n{proc.stderr}")
    if not metrics_path.exists() or not pty_path.exists():
        raise RuntimeError(f"Missing soak outputs for {name}")

    pty = json.loads(pty_path.read_text())
    metrics = json.loads(metrics_path.read_text())
    if pty["exit_code"] != 0:
        raise RuntimeError(f"Non-zero exit for {name} soak: exit_code={pty['exit_code']}")

    init_mib = metrics["InitialWorkingSetBytes"] / (1024 * 1024)
    final_mib = metrics["FinalWorkingSetBytes"] / (1024 * 1024)
    peak_mib = metrics["PeakWorkingSetBytes"] / (1024 * 1024)
    heap_mib = metrics["FinalManagedHeapBytes"] / (1024 * 1024)
    alloc_mib = metrics["TotalAllocatedBytes"] / (1024 * 1024)
    dur = metrics["DurationSeconds"]
    rss_slope_mib_per_hr = ((final_mib - init_mib) / dur) * 3600.0

    rec = {
        "framework": name,
        "warmup_sec": warmup_seconds,
        "steady_duration_sec": dur,
        "pty_elapsed_sec": pty["elapsed_sec"],
        "exit_code": pty["exit_code"],
        "restored_alt_screen": pty["restored_alt_screen"],
        "active_mouse_modes_on_exit": pty["active_mouse_modes_on_exit"],
        "total_bytes_kb": round(pty["total_bytes"] / 1024, 1),
        "initial_ws_mib": round(init_mib, 2),
        "peak_ws_mib": round(peak_mib, 2),
        "final_ws_mib": round(final_mib, 2),
        "rss_slope_mib_per_hr": round(rss_slope_mib_per_hr, 2),
        "final_heap_mib": round(heap_mib, 2),
        "total_allocated_mib": round(alloc_mib, 2),
        "alloc_mib_per_sec": round(alloc_mib / dur, 4),
        "gen0_delta": metrics["Gen0Delta"],
        "gen1_delta": metrics["Gen1Delta"],
        "gen2_delta": metrics["Gen2Delta"],
        "avg_cpu_pct": metrics["AverageCpuPercent"],
        "frames_rendered": metrics["FramesRendered"],
        "generated_quote_updates": metrics["GeneratedQuoteUpdates"],
        "consumed_quote_updates": metrics["ConsumedQuoteUpdates"],
        "dropped_quote_batches": metrics["DroppedQuoteBatches"],
        "dropped_control_events": metrics["DroppedControlEvents"],
        "render_p50_ms": metrics["RenderDurationMs"]["P50Ms"],
        "render_p99_ms": metrics["RenderDurationMs"]["P99Ms"],
        "chart_draw_p50_ms": metrics["ChartDrawDurationMs"]["P50Ms"],
        "event_apply_p99_ms": metrics["EventApplyDurationMs"]["P99Ms"],
    }
    print(f"  => {name}: finalWS={rec['final_ws_mib']}MiB slope={rec['rss_slope_mib_per_hr']}MiB/hr heap={rec['final_heap_mib']}MiB gen2={rec['gen2_delta']} cpu={rec['avg_cpu_pct']}% alloc/s={rec['alloc_mib_per_sec']}MiB", flush=True)
    return rec


def main():
    soak_sec = int(sys.argv[1]) if len(sys.argv) > 1 else 180
    rows = [run_soak(name, exe, soak_seconds=soak_sec) for name, exe in CANDIDATES]
    PROCESSED_PATH.write_text(json.dumps(rows, indent=2))
    print(f"Saved soak report -> {PROCESSED_PATH}")


if __name__ == "__main__":
    main()
