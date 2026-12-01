#!/usr/bin/env python3
"""
Phase B comparative benchmark runner across all 6 advancing candidates and Scenarios S1-S6, S8-S10.
Runs each candidate in rotated order inside pty_harness.py, collecting both in-process
BenchmarkRunResult JSON metrics and external PTY ANSI/CSI/restoration metrics.
"""
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
RAW_DIR = ROOT / "results" / "raw" / "phase_b"
SHOT_DIR = ROOT / "results" / "screenshots" / "phase_b"
OUT_SUMMARY = ROOT / "results" / "processed" / "phase_b_summary.json"
RAW_DIR.mkdir(parents=True, exist_ok=True)
SHOT_DIR.mkdir(parents=True, exist_ok=True)
OUT_SUMMARY.parent.mkdir(parents=True, exist_ok=True)

CANDIDATES = [
    ("Terminal.Gui", "candidates/TerminalGui/bin/Release/net11.0/TradingApp.TerminalGui.dll"),
    ("XenoAtom.Terminal.UI", "candidates/XenoAtom/bin/Release/net11.0/TradingApp.XenoAtom.dll"),
    ("SharpConsoleUI", "candidates/SharpConsoleUI/bin/Release/net11.0/TradingApp.SharpConsoleUI.dll"),
    ("Hex1b", "candidates/Hex1b/bin/Release/net11.0/TradingApp.Hex1b.dll"),
    ("Jumbee.Console", "candidates/Jumbee/bin/Release/net11.0/TradingApp.Jumbee.dll"),
    ("TUIKit", "candidates/TUIKit/bin/Release/net11.0/TradingApp.TUIKit.dll"),
]

SCENARIOS = [
    {"id": "S1", "wl": 500, "hist": 500, "candles": 200, "rate": 0, "dur": 4, "cols": 120, "rows": 36, "script": "2.0:snap:mid"},
    {"id": "S2", "wl": 500, "hist": 500, "candles": 200, "rate": 10, "dur": 5, "cols": 120, "rows": 36, "script": "2.5:snap:mid"},
    {"id": "S3", "wl": 500, "hist": 500, "candles": 200, "rate": 200, "dur": 5, "cols": 120, "rows": 36, "script": "2.5:snap:mid"},
    {"id": "S4", "wl": 5000, "hist": 500, "candles": 200, "rate": 100, "dur": 5, "cols": 120, "rows": 36, "script": "2.5:snap:mid"},
    {"id": "S5", "wl": 500, "hist": 500, "candles": 200, "rate": 1000, "dur": 5, "cols": 120, "rows": 36, "script": "2.5:snap:mid"},
    {"id": "S6", "wl": 500, "hist": 100000, "candles": 200, "rate": 5, "dur": 4, "cols": 120, "rows": 36, "script": "2.5:snap:mid"},
    {
        "id": "S8", "wl": 500, "hist": 500, "candles": 200, "rate": 20, "dur": 5, "cols": 120, "rows": 36,
        "script": "1.2:resize:80x24,1.6:resize:160x50,2.0:resize:100x30,2.4:resize:200x60,2.8:resize:120x36,3.2:snap:mid"
    },
    {
        "id": "S9", "wl": 500, "hist": 500, "candles": 200, "rate": 20, "dur": 5, "cols": 120, "rows": 36,
        "script": "1.2:key:DOWN,1.4:key:DOWN,1.6:key:s,1.9:key:o,2.3:key:ESC,2.6:key:c,2.9:key:TAB,3.2:snap:mid"
    },
]

SIZES = [(80, 24), (100, 30), (120, 40), (160, 50), (200, 60)]

def slug(name: str) -> str:
    return name.lower().replace(".", "_")

def run_one(cand_name: str, dll: str, scen: dict) -> dict:
    s_slug = f"{slug(cand_name)}_{scen['id']}"
    metrics_path = RAW_DIR / f"{s_slug}_metrics.json"
    pty_path = RAW_DIR / f"{s_slug}_pty.json"
    if metrics_path.exists():
        metrics_path.unlink()

    timeout = scen["dur"] + 15
    cmd = [
        sys.executable, str(HARNESS),
        "--cols", str(scen["cols"]),
        "--rows", str(scen["rows"]),
        "--timeout", str(timeout),
        "--script", scen["script"],
        "--json-out", str(pty_path),
        "--", "dotnet", dll,
        "--scenario", scen["id"],
        "--watchlist", str(scen["wl"]),
        "--history", str(scen["hist"]),
        "--candles", str(scen["candles"]),
        "--rate", str(scen["rate"]),
        "--duration", str(scen["dur"]),
        "--auto-exit",
        "--metrics-out", str(metrics_path),
    ]
    subprocess.run(cmd, cwd=ROOT, check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    pty_data = json.loads(pty_path.read_text()) if pty_path.exists() else {}
    app_data = json.loads(metrics_path.read_text()) if metrics_path.exists() else {}
    return {
        "framework": cand_name,
        "scenario": scen["id"],
        "exit_code": pty_data.get("exit_code"),
        "elapsed_sec": pty_data.get("elapsed_sec"),
        "first_byte_sec": pty_data.get("first_byte_sec"),
        "pty_total_bytes": pty_data.get("total_bytes"),
        "csi_sequences": pty_data.get("csi_sequences"),
        "clear_screen_count": pty_data.get("clear_screen_count"),
        "truecolor_sequences": pty_data.get("truecolor_sequences"),
        "restored_alt_screen": pty_data.get("restored_alt_screen"),
        "restored_cursor_visible": pty_data.get("restored_cursor_visible"),
        "active_mouse_modes_on_exit": pty_data.get("active_mouse_modes_on_exit", []),
        "startup_to_first_render_ms": app_data.get("StartupToFirstRenderMs"),
        "peak_rss_mb": round((app_data.get("PeakWorkingSetBytes") or 0) / (1024 * 1024), 2),
        "final_heap_mb": round((app_data.get("FinalManagedHeapBytes") or 0) / (1024 * 1024), 2),
        "total_allocated_mb": round((app_data.get("TotalAllocatedBytes") or 0) / (1024 * 1024), 2),
        "gen0": app_data.get("Gen0Delta"),
        "gen1": app_data.get("Gen1Delta"),
        "gen2": app_data.get("Gen2Delta"),
        "cpu_sec": app_data.get("TotalCpuSeconds"),
        "avg_cpu_pct": app_data.get("AverageCpuPercent"),
        "events_received": app_data.get("EventsReceived"),
        "frames_rendered": app_data.get("FramesRendered"),
        "render_ms": app_data.get("RenderDurationMs"),
    }

def run_s10_matrix():
    s10 = []
    for name, dll in CANDIDATES:
        for cols, rows in SIZES:
            shot_file = SHOT_DIR / f"{slug(name)}_{cols}x{rows}.txt"
            pty_path = RAW_DIR / f"{slug(name)}_S10_{cols}x{rows}_pty.json"
            cmd = [
                sys.executable, str(HARNESS),
                "--cols", str(cols), "--rows", str(rows), "--timeout", "10",
                "--script", "1.6:snap:before_quit,1.8:key:q",
                "--json-out", str(pty_path),
                "--dump-screen", str(shot_file),
                "--", "dotnet", dll,
                "--scenario", "S10", "--watchlist", "50", "--history", "100", "--candles", "200", "--rate", "10", "--duration", "4", "--auto-exit",
            ]
            subprocess.run(cmd, cwd=ROOT, check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            d = json.loads(pty_path.read_text()) if pty_path.exists() else {}
            text = d.get("snapshots", {}).get("before_quit", "")
            lines = text.splitlines()
            s10.append({
                "framework": name,
                "size": f"{cols}x{rows}",
                "exit_code": d.get("exit_code"),
                "non_empty_lines": sum(1 for ln in lines if ln.strip()),
                "has_aapl": "AAPL" in text,
                "has_chart": "Chart" in text,
                "restored_ok": bool(d.get("restored_alt_screen")) and bool(d.get("restored_cursor_visible")),
            })
    return s10

def main():
    records = []
    for s_idx, scen in enumerate(SCENARIOS):
        rotated = CANDIDATES[s_idx % len(CANDIDATES):] + CANDIDATES[:s_idx % len(CANDIDATES)]
        print(f"=== Running Scenario {scen['id']} (wl={scen['wl']}, hist={scen['hist']}, rate={scen['rate']}/s) ===", flush=True)
        for name, dll in rotated:
            row = run_one(name, dll, scen)
            records.append(row)
            r_p95 = (row.get("render_ms") or {}).get("P95", 0)
            print(
                f"  {name:21s} | exit={str(row['exit_code']):3s} | cpu={row['avg_cpu_pct']}% | "
                f"rss={row['peak_rss_mb']:6.1f}MB | alloc={row['total_allocated_mb']:6.1f}MB | "
                f"bytes={str(row['pty_total_bytes']):>7s} | frames={row['frames_rendered']} | p95={r_p95:.2f}ms",
                flush=True
            )

    print("=== Running S10 Size Matrix (80x24 .. 200x60) ===", flush=True)
    s10_rows = run_s10_matrix()
    for r in s10_rows:
        print(f"  {r['framework']:21s} {r['size']:8s} | exit={r['exit_code']} lines={r['non_empty_lines']} AAPL={r['has_aapl']} Chart={r['has_chart']} restored={r['restored_ok']}", flush=True)

    payload = {"benchmarks": records, "size_matrix": s10_rows}
    OUT_SUMMARY.write_text(json.dumps(payload, indent=2))
    print(f"Saved summary to {OUT_SUMMARY}")

if __name__ == "__main__":
    main()
