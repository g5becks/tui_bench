#!/usr/bin/env python3
"""
Phase C Preliminary Soak Test (60s continuous operation per finalist @ 20 updates/s, 5,000 candles).
Measures start/peak/final RSS, final managed heap, total allocation, GC collections,
CPU utilization, frame render latency percentiles, and PTY byte output.
Note: 60s validates initial leak-free steady-state dynamics but is NOT a substitute for a 2+ hour production soak.
"""
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
RAW_DIR = ROOT / "results" / "raw" / "phase_c"
OUT_JSON = ROOT / "results" / "processed" / "phase_c_soak.json"
RAW_DIR.mkdir(parents=True, exist_ok=True)
OUT_JSON.parent.mkdir(parents=True, exist_ok=True)

FINALISTS = [
    ("XenoAtom.Terminal.UI", "candidates/PhaseC.XenoAtom/bin/Release/net11.0/PhaseC.XenoAtom.dll", []),
    ("Hex1b", "candidates/PhaseC.Hex1b/bin/Release/net11.0/PhaseC.Hex1b.dll", []),
    ("TUIKit (default)", "candidates/PhaseC.TUIKit/bin/Release/net11.0/PhaseC.TUIKit.dll", []),
    ("TUIKit (IdleFps=2)", "candidates/PhaseC.TUIKit/bin/Release/net11.0/PhaseC.TUIKit.dll", ["--idle-fps", "2"]),
]

def main():
    rows = []
    for name, dll, extra in FINALISTS:
        slug = name.lower().replace(" ", "_").replace(".", "_").replace("(", "").replace(")", "").replace("=", "")
        pty_path = RAW_DIR / f"soak_{slug}_pty.json"
        metrics_path = RAW_DIR / f"soak_{slug}_metrics.json"
        if metrics_path.exists():
            metrics_path.unlink()
        print(f"=== Running 60s soak for {name} ===", flush=True)
        cmd = [
            sys.executable, str(HARNESS),
            "--cols", "120", "--rows", "36", "--timeout", "75",
            "--script", "2.0:key:-,15.0:key:s,30.0:key:o,31.0:key:ESC,45.0:resize:100x30,50.0:resize:120x36,58.0:snap:end",
            "--json-out", str(pty_path),
            "--", "dotnet", dll,
            "--scenario", "S2", "--watchlist", "500", "--history", "500", "--candles", "5000",
            "--rate", "20", "--duration", "60", "--auto-exit",
            "--metrics-out", str(metrics_path),
        ] + extra
        subprocess.run(cmd, cwd=ROOT, check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        p = json.loads(pty_path.read_text()) if pty_path.exists() else {}
        m = json.loads(metrics_path.read_text()) if metrics_path.exists() else {}
        rm = m.get("RenderDurationMs") or {}
        row = {
            "framework": name,
            "duration_sec": m.get("DurationSeconds"),
            "exit_code": p.get("exit_code"),
            "init_rss_mb": round((m.get("InitialWorkingSetBytes") or 0) / (1024 * 1024), 2),
            "peak_rss_mb": round((m.get("PeakWorkingSetBytes") or 0) / (1024 * 1024), 2),
            "final_rss_mb": round((m.get("FinalWorkingSetBytes") or 0) / (1024 * 1024), 2),
            "final_heap_mb": round((m.get("FinalManagedHeapBytes") or 0) / (1024 * 1024), 2),
            "total_alloc_mb": round((m.get("TotalAllocatedBytes") or 0) / (1024 * 1024), 2),
            "gen0": m.get("Gen0Delta"),
            "gen1": m.get("Gen1Delta"),
            "gen2": m.get("Gen2Delta"),
            "avg_cpu_pct": m.get("AverageCpuPercent"),
            "events": m.get("EventsReceived"),
            "frames": m.get("FramesRendered"),
            "p50_ms": rm.get("P50Ms"),
            "p95_ms": rm.get("P95Ms"),
            "p99_ms": rm.get("P99Ms"),
            "pty_total_bytes": p.get("total_bytes"),
            "restored_ok": bool(p.get("restored_alt_screen")) and bool(p.get("restored_cursor_visible")) and len(p.get("active_mouse_modes_on_exit", [])) == 0,
        }
        rows.append(row)
        print(
            f"  {name:20s} | rss={row['init_rss_mb']}->{row['final_rss_mb']}(pk {row['peak_rss_mb']})MB "
            f"heap={row['final_heap_mb']}MB alloc={row['total_alloc_mb']}MB gc={row['gen0']}/{row['gen1']}/{row['gen2']} "
            f"cpu={row['avg_cpu_pct']}% bytes={row['pty_total_bytes']} p95={row['p95_ms']}ms restored={row['restored_ok']}",
            flush=True
        )
    OUT_JSON.write_text(json.dumps(rows, indent=2))
    print(f"Saved soak results to {OUT_JSON}")

if __name__ == "__main__":
    main()
