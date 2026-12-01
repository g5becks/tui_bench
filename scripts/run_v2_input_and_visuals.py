#!/usr/bin/env python3
"""
Completes V2 PTY InputToScreenMs latency benchmark (TUI-04) and multi-resolution visual proofs (TUI-11).
"""
import json
import math
import os
import pty
import select
import signal
import statistics
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
sys.path.insert(0, str(ROOT / "scripts"))
from pty_harness import MinimalVtScreen, set_winsize

INPUT_LATENCY_PATH = ROOT / "results" / "v2" / "processed" / "v2_input_latency.json"
VISUAL_DIR = ROOT / "results" / "v2" / "visual_proof"
VISUAL_DIR.mkdir(parents=True, exist_ok=True)
INPUT_LATENCY_PATH.parent.mkdir(parents=True, exist_ok=True)

FRAMEWORKS = [
    ("V2.XenoAtom", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom"),
    ("V2.Hex1b", "./candidates/V2.Hex1b/bin/Release/net11.0/V2.Hex1b"),
    ("V2.TUIKit", "./candidates/V2.TUIKit/bin/Release/net11.0/V2.TUIKit"),
]


def measure_pty_input_to_byte_latency(fw_name: str, exe: str, keystrokes: int = 12) -> dict:
    master_fd, slave_fd = pty.openpty()
    set_winsize(master_fd, 120, 40)
    env = os.environ.copy()
    env["TERM"] = "xterm-256color"
    env["COLORTERM"] = "truecolor"

    proc = subprocess.Popen(
        [exe, "--scenario", "3", "--rate", "0", "--duration", "20", "--auto-exit"],
        stdin=slave_fd, stdout=slave_fd, stderr=slave_fd,
        env=env, cwd=ROOT, preexec_fn=os.setsid, close_fds=True,
    )
    os.close(slave_fd)

    screen = MinimalVtScreen(120, 40)
    samples_ms = []

    def pump_until(wait_s: float):
        deadline = time.perf_counter() + wait_s
        while time.perf_counter() < deadline:
            rem = max(0.002, min(0.02, deadline - time.perf_counter()))
            rl, _, _ = select.select([master_fd], [], [], rem)
            if master_fd in rl:
                try:
                    chunk = os.read(master_fd, 65536)
                except OSError:
                    break
                if chunk:
                    screen.feed(chunk)
                    if b"\x1b[c" in chunk or b"\x1b[0c" in chunk:
                        try: os.write(master_fd, b"\x1b[?62;22c")
                        except OSError: pass
                    if b"\x1b[?u" in chunk:
                        try: os.write(master_fd, b"\x1b[?0u")
                        except OSError: pass
                    if b"\x1b[6n" in chunk:
                        try: os.write(master_fd, f"\x1b[{screen.row+1};{screen.col+1}R".encode("ascii"))
                        except OSError: pass

    try:
        pump_until(2.5)
        for step in range(keystrokes):
            pump_until(0.06)
            t0 = time.perf_counter()
            os.write(master_fd, b"\x1b[B")  # DOWN arrow
            found = False
            deadline = t0 + 1.5
            acc = bytearray()
            while time.perf_counter() < deadline:
                rl, _, _ = select.select([master_fd], [], [], 0.005)
                if master_fd in rl:
                    chunk = os.read(master_fd, 65536)
                    if chunk:
                        screen.feed(chunk)
                        acc.extend(chunk)
                        if len(acc) >= 24:
                            samples_ms.append((time.perf_counter() - t0) * 1000.0)
                            found = True
                            break
            if not found:
                raise RuntimeError(f"Timeout waiting for PTY response to DOWN keystroke #{step} in {fw_name}")
            pump_until(0.18)

        # Quit cleanly via 'q' first, with graceful SIGINT fallback while draining PTY output
        os.write(master_fd, b"q")
        q_deadline = time.perf_counter() + 2.5
        sent_sigint = False
        while time.perf_counter() < q_deadline:
            pump_until(0.05)
            if proc.poll() is not None:
                break
            if not sent_sigint and time.perf_counter() > q_deadline - 1.5:
                os.killpg(os.getpgid(proc.pid), signal.SIGINT)
                sent_sigint = True
        if proc.poll() is None:
            proc.wait(timeout=1.5)
    finally:
        if proc.poll() is None:
            os.killpg(os.getpgid(proc.pid), signal.SIGKILL)
        try: os.close(master_fd)
        except OSError: pass

    if proc.returncode != 0:
        raise RuntimeError(f"Input latency test exited with rc={proc.returncode} for {fw_name}")

    samples_ms.sort()
    n = len(samples_ms)
    return {
        "framework": fw_name,
        "count": n,
        "min_ms": round(samples_ms[0], 2),
        "p50_ms": round(statistics.median(samples_ms), 2),
        "p95_ms": round(samples_ms[min(n - 1, int(math.ceil(0.95 * (n - 1))))], 2),
        "max_ms": round(samples_ms[-1], 2),
        "mean_ms": round(statistics.mean(samples_ms), 2),
    }


def capture_visual_proofs():
    for cols, rows, tag in [(80, 24, "80x24"), (120, 40, "120x40"), (160, 50, "160x50")]:
        for fw_name, exe in FRAMEWORKS:
            slug = fw_name.lower().replace(".", "_")
            out_json = VISUAL_DIR / f"{slug}_{tag}.json"
            proc = subprocess.run([
                sys.executable, str(HARNESS),
                "--cols", str(cols), "--rows", str(rows), "--timeout", "8",
                "--script", "2.0:snap:dashboard,2.2:sigint:0",
                "--json-out", str(out_json),
                "--", exe, "--scenario", "3", "--duration", "4"
            ], cwd=ROOT, capture_output=True, text=True)
            if proc.returncode != 0 or json.loads(out_json.read_text()).get("exit_code") != 0:
                raise RuntimeError(f"Visual capture failed for {fw_name} {tag}: rc={proc.returncode} {proc.stderr}")

    proc = subprocess.run([
        sys.executable, str(HARNESS),
        "--cols", "120", "--rows", "40", "--timeout", "8",
        "--script", "2.0:snap:fsharp,2.2:sigint:0",
        "--json-out", str(VISUAL_DIR / "v2_xenoatom_120x40_fsharp.json"),
        "--", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom",
        "--scenario", "3", "--initial-tab", "Script", "--duration", "4"
    ], cwd=ROOT, capture_output=True, text=True)
    if proc.returncode != 0 or json.loads((VISUAL_DIR / "v2_xenoatom_120x40_fsharp.json").read_text()).get("exit_code") != 0:
        raise RuntimeError(f"F# Script capture failed: {proc.stderr}")


def main():
    print("=== Measuring real PTY InputToScreenMs ===", flush=True)
    lat_rows = [measure_pty_input_to_byte_latency(name, exe) for name, exe in FRAMEWORKS]
    INPUT_LATENCY_PATH.write_text(json.dumps(lat_rows, indent=2))
    for lr in lat_rows:
        print(f"  {lr['framework']:12s}: min={lr['min_ms']}ms p50={lr['p50_ms']}ms p95={lr['p95_ms']}ms max={lr['max_ms']}ms", flush=True)

    print("=== Capturing Visual Proofs (80x24, 120x40, 160x50 + F#) ===", flush=True)
    capture_visual_proofs()
    print("Input latency + visual proofs completed cleanly.")


if __name__ == "__main__":
    main()
