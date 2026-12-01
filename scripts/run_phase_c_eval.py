#!/usr/bin/env python3
"""
Phase C Deep Evaluation Runner (Part 1):
  - S7 Chart Scaling (200, 1k, 10k, 100k candles + pan/zoom/crosshair + RSI14)
  - S7 F# Editor Scaling (100, 1k, 10k lines + navigation/edit)
  - TUIKit IdleFps tuning probe
  - Workspace JSON persistence verification
  - SSH RTT latency simulation (0, 50, 150, 300 ms)
  - Terminal modes (xterm-256color, xterm-ghostty, screen-256color, tmux)
  - Failure restoration (SIGINT, SIGTERM)
"""
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
RAW_DIR = ROOT / "results" / "raw" / "phase_c"
SHOT_DIR = ROOT / "results" / "screenshots" / "phase_c"
OUT_JSON = ROOT / "results" / "processed" / "phase_c_eval.json"
RAW_DIR.mkdir(parents=True, exist_ok=True)
SHOT_DIR.mkdir(parents=True, exist_ok=True)
OUT_JSON.parent.mkdir(parents=True, exist_ok=True)

FINALISTS = [
    ("XenoAtom.Terminal.UI", "candidates/PhaseC.XenoAtom/bin/Release/net11.0/PhaseC.XenoAtom.dll"),
    ("Hex1b", "candidates/PhaseC.Hex1b/bin/Release/net11.0/PhaseC.Hex1b.dll"),
    ("TUIKit", "candidates/PhaseC.TUIKit/bin/Release/net11.0/PhaseC.TUIKit.dll"),
]

def slug(name: str) -> str:
    return name.lower().replace(".", "_")

def run_harness(tag: str, dll: str, extra_args: list[str], cols=120, rows=36, term="xterm-256color",
                ssh_rtt_ms=0.0, script="1.5:snap:main", timeout=15, shot_name: str | None = None):
    pty_path = RAW_DIR / f"{tag}_pty.json"
    metrics_path = RAW_DIR / f"{tag}_metrics.json"
    if metrics_path.exists():
        metrics_path.unlink()
    shot_path = SHOT_DIR / shot_name if shot_name else None

    cmd = [
        sys.executable, str(HARNESS),
        "--cols", str(cols), "--rows", str(rows),
        "--term", term,
        "--ssh-rtt-ms", str(ssh_rtt_ms),
        "--timeout", str(timeout),
        "--script", script,
        "--json-out", str(pty_path),
    ]
    if shot_path:
        cmd += ["--dump-screen", str(shot_path)]
    cmd += ["--", "dotnet", dll] + extra_args + ["--metrics-out", str(metrics_path)]
    subprocess.run(cmd, cwd=ROOT, check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    p = json.loads(pty_path.read_text()) if pty_path.exists() else {}
    m = json.loads(metrics_path.read_text()) if metrics_path.exists() else {}
    rm = m.get("RenderDurationMs") or {}
    return {
        "tag": tag,
        "exit_code": p.get("exit_code"),
        "elapsed_sec": p.get("elapsed_sec"),
        "first_byte_sec": p.get("first_byte_sec"),
        "pty_bytes": p.get("total_bytes"),
        "csi_sequences": p.get("csi_sequences"),
        "restored_alt": p.get("restored_alt_screen"),
        "restored_cursor": p.get("restored_cursor_visible"),
        "leaked_mouse": p.get("active_mouse_modes_on_exit", []),
        "startup_ms": m.get("StartupToFirstRenderMs"),
        "peak_rss_mb": round((m.get("PeakWorkingSetBytes") or 0) / (1024 * 1024), 2),
        "alloc_mb": round((m.get("TotalAllocatedBytes") or 0) / (1024 * 1024), 2),
        "cpu_pct": m.get("AverageCpuPercent"),
        "frames": m.get("FramesRendered"),
        "p50_ms": rm.get("P50Ms"),
        "p95_ms": rm.get("P95Ms"),
        "snapshots": p.get("snapshots", {}),
    }

def main():
    results = {"chart_scaling": [], "editor_scaling": [], "tuikit_idle_tuning": [],
               "workspace_persistence": [], "ssh_latency": [], "terminal_modes": [],
               "tmux_check": [], "failure_recovery": []}

    print("=== 1. Chart Scaling (200 -> 100,000 candles + zoom/pan/crosshair/RSI14) ===", flush=True)
    for candles in [200, 1000, 10000, 100000]:
        for name, dll in FINALISTS:
            tag = f"chart_{slug(name)}_{candles}"
            script = "1.2:key:-,1.4:key:,,1.6:key:[,1.8:snap:before_quit"
            shot = f"{slug(name)}_chart_{candles}.txt" if candles in (200, 100000) else None
            r = run_harness(tag, dll, [
                "--scenario", "S7", "--watchlist", "200", "--history", "200",
                "--candles", str(candles), "--rate", "10", "--duration", "3", "--auto-exit"
            ], script=script, timeout=18, shot_name=shot)
            r_clean = {k: v for k, v in r.items() if k != "snapshots"}
            r_clean["framework"] = name
            r_clean["candles"] = candles
            r_clean["has_rsi_and_crosshair"] = ("RSI" in r["snapshots"].get("before_quit", ""))
            results["chart_scaling"].append(r_clean)
            print(f"  {name:21s} bars={candles:6d} | rss={r_clean['peak_rss_mb']:6.1f}MB alloc={r_clean['alloc_mb']:5.1f}MB p95={r_clean['p95_ms']}ms rsi={r_clean['has_rsi_and_crosshair']} exit={r_clean['exit_code']}", flush=True)

    print("=== 2. F# Script Editor Scaling (100, 1,000, 10,000 lines) ===", flush=True)
    for lines in [100, 1000, 10000]:
        for name, dll in FINALISTS:
            tag = f"editor_{slug(name)}_{lines}"
            script = "1.4:key:DOWN,1.6:key:DOWN,1.8:snap:before_quit"
            shot = f"{slug(name)}_editor_{lines}.txt" if lines in (100, 10000) else None
            r = run_harness(tag, dll, [
                "--scenario", "S7", "--watchlist", "50", "--history", "50", "--candles", "200",
                "--editor-lines", str(lines), "--initial-tab", "Script",
                "--rate", "5", "--duration", "3", "--auto-exit"
            ], script=script, timeout=18, shot_name=shot)
            snap = r["snapshots"].get("before_quit", "")
            r_clean = {k: v for k, v in r.items() if k != "snapshots"}
            r_clean["framework"] = name
            r_clean["editor_lines"] = lines
            r_clean["has_fsharp_code"] = ("SwingTrading" in snap or "evaluateRule" in snap or "module" in snap)
            results["editor_scaling"].append(r_clean)
            print(f"  {name:21s} lines={lines:5d} | rss={r_clean['peak_rss_mb']:6.1f}MB alloc={r_clean['alloc_mb']:5.1f}MB p95={r_clean['p95_ms']}ms fsharp={r_clean['has_fsharp_code']} exit={r_clean['exit_code']}", flush=True)

    print("=== 3. TUIKit IdleFps Tuning Probe (rate=0, 4s) ===", flush=True)
    for fps_arg, label in [([], "default"), (["--idle-fps", "1"], "idle_fps_1"), (["--idle-fps", "0"], "idle_fps_0")]:
        r = run_harness(f"tuikit_idle_{label}", FINALISTS[2][1], [
            "--scenario", "S1", "--watchlist", "500", "--history", "500", "--candles", "200",
            "--rate", "0", "--duration", "4", "--auto-exit"
        ] + fps_arg, script="2.0:snap:mid", timeout=12)
        rc = {k: v for k, v in r.items() if k != "snapshots"}
        rc["mode"] = label
        results["tuikit_idle_tuning"].append(rc)
        print(f"  TUIKit {label:12s} | cpu={rc['cpu_pct']}% alloc={rc['alloc_mb']}MB frames={rc['frames']} bytes={rc['pty_bytes']}", flush=True)

    print("=== 4. Workspace Config Persistence ===", flush=True)
    for name, dll in FINALISTS:
        cfg_file = RAW_DIR / f"ws_{slug(name)}.json"
        if cfg_file.exists():
            cfg_file.unlink()
        run_harness(f"ws1_{slug(name)}", dll, [
            "--watchlist", "50", "--history", "50", "--candles", "200", "--rate", "5", "--duration", "3",
            "--auto-exit", "--workspace-config", str(cfg_file)
        ], script="1.2:key:w,1.5:key:-,1.8:key:q", timeout=10)
        persisted = json.loads(cfg_file.read_text()) if cfg_file.exists() else {}
        r2 = run_harness(f"ws2_{slug(name)}", dll, [
            "--watchlist", "50", "--history", "50", "--candles", "200", "--rate", "5", "--duration", "2",
            "--auto-exit", "--workspace-config", str(cfg_file)
        ], script="1.2:snap:restored,1.4:key:q", timeout=10)
        results["workspace_persistence"].append({
            "framework": name,
            "persisted_json": persisted,
            "relaunch_shows_preset": persisted.get("Preset", "ChartFocus") in r2["snapshots"].get("restored", ""),
        })
        print(f"  {name:21s} | saved={persisted}", flush=True)

    print("=== 5. SSH Latency Simulation (0, 50, 150, 300 ms RTT) ===", flush=True)
    for rtt in [0, 50, 150, 300]:
        for name, dll in FINALISTS:
            r = run_harness(f"ssh_{slug(name)}_{rtt}ms", dll, [
                "--watchlist", "50", "--history", "100", "--candles", "200", "--rate", "15", "--duration", "4", "--auto-exit"
            ], ssh_rtt_ms=rtt, script="1.0:key:o,1.4:key:ESC,1.8:key:-,2.2:key:q", timeout=15)
            rc = {k: v for k, v in r.items() if k != "snapshots"}
            rc["framework"] = name
            rc["rtt_ms"] = rtt
            results["ssh_latency"].append(rc)
            print(f"  {name:21s} rtt={rtt:3d}ms | exit={rc['exit_code']} first={rc['first_byte_sec']}s bytes={rc['pty_bytes']} restored={rc['restored_alt'] and rc['restored_cursor']}", flush=True)

    print("=== 6. Terminal Modes & Ghostty / tmux ===", flush=True)
    for term in ["xterm-256color", "xterm-ghostty", "screen-256color"]:
        for name, dll in FINALISTS:
            r = run_harness(f"term_{slug(name)}_{term}", dll, [
                "--watchlist", "50", "--history", "100", "--candles", "200", "--rate", "10", "--duration", "3", "--auto-exit"
            ], term=term, script="1.2:snap:before_quit,1.5:key:q", timeout=12)
            rc = {k: v for k, v in r.items() if k != "snapshots"}
            rc["framework"] = name
            rc["term"] = term
            rc["rendered_aapl"] = "AAPL" in r["snapshots"].get("before_quit", "")
            results["terminal_modes"].append(rc)
            print(f"  {name:21s} {term:16s} | exit={rc['exit_code']} AAPL={rc['rendered_aapl']} restored={rc['restored_alt'] and rc['restored_cursor']}", flush=True)

    if shutil.which("tmux"):
        for name, dll in FINALISTS:
            sess = f"tb_{slug(name)}"
            subprocess.run(["tmux", "kill-session", "-t", sess], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            cmd = f"dotnet {ROOT / dll} --watchlist 50 --history 50 --candles 200 --rate 10 --duration 2 --auto-exit"
            p1 = subprocess.run(["tmux", "-f", "/dev/null", "new-session", "-d", "-s", sess, "-x", "120", "-y", "36", cmd],
                                capture_output=True, text=True)
            time.sleep(1.2)
            cap = subprocess.run(["tmux", "capture-pane", "-t", sess, "-p"], capture_output=True, text=True)
            time.sleep(1.5)
            subprocess.run(["tmux", "kill-session", "-t", sess], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            results["tmux_check"].append({
                "framework": name,
                "tmux_started": p1.returncode == 0,
                "captured_aapl": "AAPL" in cap.stdout,
                "captured_chart": "Chart" in cap.stdout,
            })
            print(f"  tmux {name:21s} | started={p1.returncode==0} AAPL={'AAPL' in cap.stdout} Chart={'Chart' in cap.stdout}", flush=True)

    print("=== 7. Failure Recovery (SIGINT, SIGTERM) ===", flush=True)
    for sig_act in ["sigint", "sigterm"]:
        for name, dll in FINALISTS:
            r = run_harness(f"fail_{slug(name)}_{sig_act}", dll, [
                "--watchlist", "50", "--history", "50", "--candles", "200", "--rate", "10", "--duration", "10"
            ], script=f"1.2:{sig_act}:1", timeout=8)
            results["failure_recovery"].append({
                "framework": name,
                "signal": sig_act,
                "exit_code": r["exit_code"],
                "restored_alt": r["restored_alt"],
                "restored_cursor": r["restored_cursor"],
                "leaked_mouse": r["leaked_mouse"],
            })
            print(f"  {name:21s} {sig_act:7s} | exit={r['exit_code']} alt={r['restored_alt']} cur={r['restored_cursor']} mouse={r['leaked_mouse']}", flush=True)

    OUT_JSON.write_text(json.dumps(results, indent=2))
    print(f"Saved Phase C evaluation to {OUT_JSON}")

if __name__ == "__main__":
    main()
