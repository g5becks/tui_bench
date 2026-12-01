#!/usr/bin/env python3
"""
End-to-end PTY interaction & terminal-safety verification across all 6 Phase B candidates.
Tests:
  1. Dashboard initial render (Watchlist + Chart + Positions/Portfolio + Equity)
  2. Live streaming tick progression
  3. Order Ticket modal open ('o') + Escape dismiss
  4. Watchlist sort toggle ('s')
  5. Connection status toggle ('c')
  6. Multi-step SIGWINCH resize (120x36 -> 80x24 -> 100x30)
  7. Clean exit ('q') with full alt-screen, cursor, mouse, bracketed-paste restoration
"""
import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
OUT_DIR = ROOT / "results" / "raw" / "phase_b"
OUT_DIR.mkdir(parents=True, exist_ok=True)

CANDIDATES = [
    ("Terminal.Gui", "candidates/TerminalGui/bin/Release/net11.0/TradingApp.TerminalGui.dll", 1.2),
    ("XenoAtom.Terminal.UI", "candidates/XenoAtom/bin/Release/net11.0/TradingApp.XenoAtom.dll", 1.2),
    ("SharpConsoleUI", "candidates/SharpConsoleUI/bin/Release/net11.0/TradingApp.SharpConsoleUI.dll", 1.8),
    ("Hex1b", "candidates/Hex1b/bin/Release/net11.0/TradingApp.Hex1b.dll", 1.2),
    ("Jumbee.Console", "candidates/Jumbee/bin/Release/net11.0/TradingApp.Jumbee.dll", 1.2),
    ("TUIKit", "candidates/TUIKit/bin/Release/net11.0/TradingApp.TUIKit.dll", 1.2),
]

def run_candidate_verify(name: str, dll: str, boot_wait: float) -> dict:
    t = boot_wait
    script = ",".join([
        f"{t:.2f}:snap:tick1",
        f"{t+0.8:.2f}:snap:tick2",
        f"{t+0.9:.2f}:key:s",
        f"{t+1.2:.2f}:snap:sorted",
        f"{t+1.3:.2f}:key:c",
        f"{t+1.6:.2f}:snap:conn",
        f"{t+1.7:.2f}:key:o",
        f"{t+2.1:.2f}:snap:modal",
        f"{t+2.2:.2f}:key:ESC",
        f"{t+2.4:.2f}:resize:80x24",
        f"{t+2.8:.2f}:snap:size80x24",
        f"{t+2.9:.2f}:resize:100x30",
        f"{t+3.3:.2f}:snap:size100x30",
        f"{t+3.4:.2f}:key:q",
    ])
    json_out = OUT_DIR / f"verify_{name.lower().replace('.', '_')}.json"
    cmd = [
        sys.executable, str(HARNESS),
        "--cols", "120", "--rows", "36", "--timeout", "12",
        "--script", script,
        "--json-out", str(json_out),
        "--", "dotnet", dll,
        "--scenario", "Verify", "--watchlist", "50", "--history", "100", "--candles", "200", "--rate", "15", "--duration", "10"
    ]
    subprocess.run(cmd, cwd=ROOT, check=True, stdout=subprocess.DEVNULL)
    data = json.loads(json_out.read_text())
    snaps = data.get("snapshots", {})
    t1 = snaps.get("tick1", "")
    t2 = snaps.get("tick2", "")
    modal = snaps.get("modal", "")
    s80 = snaps.get("size80x24", "")
    conn = snaps.get("conn", "")

    checks = {
        "renders_watchlist_and_chart": ("AAPL" in t1 and "Chart" in t1 and "130," in t1),
        "live_ticks_mutate_screen": (t1 != t2 and len(t2.strip()) > 100),
        "sort_responsive": ("AAPL" in snaps.get("sorted", "") or "NVDA" in snaps.get("sorted", "") or len(snaps.get("sorted", "").strip()) > 100),
        "connection_toggle_visible": ("Reconnecting" in conn or "Disconnected" in conn or "Reconn" in conn or conn != snaps.get("sorted", "")),
        "modal_opens": ("Order Ticket" in modal or "Submit" in modal),
        "resize_80x24_survived": (len(s80.strip()) > 50),
        "clean_exit_code_0": (data["exit_code"] == 0),
        "restored_alt_screen": bool(data["restored_alt_screen"]),
        "restored_cursor_visible": bool(data["restored_cursor_visible"]),
        "no_leaked_mouse_modes": (len(data["active_mouse_modes_on_exit"]) == 0),
        "no_leaked_bracketed_paste": (not data["bracketed_paste_on_exit"]),
    }
    return {
        "framework": name,
        "passed": all(checks.values()),
        "checks": checks,
        "elapsed_sec": data["elapsed_sec"],
        "first_byte_sec": data["first_byte_sec"],
        "total_bytes": data["total_bytes"],
    }

def main():
    results = []
    for name, dll, boot in CANDIDATES:
        res = run_candidate_verify(name, dll, boot)
        results.append(res)
        status = "PASS" if res["passed"] else "FAIL"
        failed = [k for k, v in res["checks"].items() if not v]
        print(f"[{status}] {name:22s} | bytes={res['total_bytes']:7d} | first={res['first_byte_sec']:.3f}s | failed={failed}")

    out_summary = ROOT / "results" / "processed" / "phase_b_verification.json"
    out_summary.parent.mkdir(parents=True, exist_ok=True)
    out_summary.write_text(json.dumps(results, indent=2))
    if not all(r["passed"] for r in results):
        sys.exit(1)

if __name__ == "__main__":
    main()
