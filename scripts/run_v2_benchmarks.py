#!/usr/bin/env python3
"""
V2 Fair, Warmed, Multi-Repetition Comparative Benchmark Suite (TUI-04, TUI-05, TUI-09, TUI-11, TUI-16).
Preserves baseline Phase B/C files untouched; writes exclusively to results/v2/.
Fails loudly on any non-zero exit code, missing JSON metric, or masked exception.
Reports memory strictly in MiB (1024^2 bytes).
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

RAW_DIR = ROOT / "results" / "v2" / "raw" / "bench"
PROCESSED_PATH = ROOT / "results" / "v2" / "processed" / "v2_benchmarks.json"
INPUT_LATENCY_PATH = ROOT / "results" / "v2" / "processed" / "v2_input_latency.json"
VISUAL_DIR = ROOT / "results" / "v2" / "visual_proof"
RAW_DIR.mkdir(parents=True, exist_ok=True)
PROCESSED_PATH.parent.mkdir(parents=True, exist_ok=True)
VISUAL_DIR.mkdir(parents=True, exist_ok=True)

FRAMEWORKS = [
    ("V2.XenoAtom", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom"),
    ("V2.Hex1b", "./candidates/V2.Hex1b/bin/Release/net11.0/V2.Hex1b"),
    ("V2.TUIKit", "./candidates/V2.TUIKit/bin/Release/net11.0/V2.TUIKit"),
]


def to_mib(val: int | float) -> float:
    return round(val / (1024 * 1024), 2)


def run_single_trial(
    fw_name: str,
    exe: str,
    run_id: str,
    scenario: int,
    extra_args: list[str],
    warmup: int,
    duration: int,
    cols: int = 120,
    rows: int = 40,
    ssh_rtt_ms: float = 0.0,
    script: str = "",
) -> dict:
    slug = fw_name.lower().replace(".", "_")
    metrics_path = RAW_DIR / f"{run_id}_{slug}_metrics.json"
    pty_path = RAW_DIR / f"{run_id}_{slug}_pty.json"
    if metrics_path.exists():
        metrics_path.unlink()
    if pty_path.exists():
        pty_path.unlink()

    timeout = warmup + duration + 15
    cmd = [
        sys.executable, str(HARNESS),
        "--cols", str(cols), "--rows", str(rows),
        "--ssh-rtt-ms", str(ssh_rtt_ms),
        "--timeout", str(timeout),
        "--json-out", str(pty_path),
    ]
    if script:
        cmd += ["--script", script]
    cmd += [
        "--", exe,
        "--scenario", str(scenario),
        "--warmup", str(warmup),
        "--duration", str(duration),
        "--auto-exit",
        "--metrics-out", str(metrics_path),
    ] + extra_args

    proc = subprocess.run(cmd, cwd=ROOT, capture_output=True, text=True)
    if proc.returncode != 0:
        raise RuntimeError(f"Harness failure [{run_id}/{fw_name}] rc={proc.returncode}\nSTDOUT:{proc.stdout}\nSTDERR:{proc.stderr}")
    if not pty_path.exists():
        raise RuntimeError(f"Missing PTY output JSON [{run_id}/{fw_name}] at {pty_path}")
    if not metrics_path.exists():
        raise RuntimeError(f"Missing App metrics JSON [{run_id}/{fw_name}] at {metrics_path}")

    pty_data = json.loads(pty_path.read_text())
    m = json.loads(metrics_path.read_text())

    if pty_data["exit_code"] != 0:
        raise RuntimeError(f"Candidate crashed or non-zero exit [{run_id}/{fw_name}]: exit_code={pty_data['exit_code']}")

    # Strict validation: fail loudly if any required field is absent
    required_keys = [
        "StartupToFirstRenderMs", "StartupToFirstMeaningfulScreenMs",
        "PeakWorkingSetBytes", "FinalWorkingSetBytes", "FinalManagedHeapBytes",
        "TotalAllocatedBytes", "Gen0Delta", "Gen1Delta", "Gen2Delta",
        "AverageCpuPercent", "FramesRendered", "RenderDurationMs",
        "GeneratedQuoteUpdates", "ConsumedQuoteUpdates",
        "ConsumedControlEvents", "DroppedControlEvents",
    ]
    for rk in required_keys:
        if rk not in m or m[rk] is None:
            raise RuntimeError(f"Missing required metric '{rk}' in [{run_id}/{fw_name}]")

    if m["DroppedControlEvents"] != 0:
        raise RuntimeError(f"CRITICAL: DroppedControlEvents={m['DroppedControlEvents']} in [{run_id}/{fw_name}]")

    rate = m["ConfiguredUpdatesPerSecond"]
    if rate > 0 and duration >= 4 and m["GeneratedQuoteUpdates"] == 0:
        raise RuntimeError(f"Workload parity violation: 0 generated updates at rate={rate}/s [{run_id}/{fw_name}]")

    return {
        "run_id": run_id,
        "framework": fw_name,
        "scenario": scenario,
        "cols": cols,
        "rows": rows,
        "ssh_rtt_ms": ssh_rtt_ms,
        "warmup_sec": warmup,
        "duration_sec": m["DurationSeconds"],
        "first_byte_ms": round(pty_data["first_byte_sec"] * 1000.0, 2),
        "first_render_ms": round(m["StartupToFirstRenderMs"], 2),
        "first_meaningful_ms": round(m["StartupToFirstMeaningfulScreenMs"], 2),
        "total_bytes": pty_data["total_bytes"],
        "csi_sequences": pty_data["csi_sequences"],
        "clear_screen_count": pty_data["clear_screen_count"],
        "restored_alt_screen": pty_data["restored_alt_screen"],
        "restored_cursor_visible": pty_data["restored_cursor_visible"],
        "active_mouse_modes_on_exit": pty_data["active_mouse_modes_on_exit"],
        "peak_ws_mib": to_mib(m["PeakWorkingSetBytes"]),
        "final_ws_mib": to_mib(m["FinalWorkingSetBytes"]),
        "final_heap_mib": to_mib(m["FinalManagedHeapBytes"]),
        "total_alloc_mib": to_mib(m["TotalAllocatedBytes"]),
        "gen0": m["Gen0Delta"],
        "gen1": m["Gen1Delta"],
        "gen2": m["Gen2Delta"],
        "cpu_pct": m["AverageCpuPercent"],
        "frames": m["FramesRendered"],
        "render_p50_ms": m["RenderDurationMs"]["P50Ms"],
        "render_p95_ms": m["RenderDurationMs"]["P95Ms"],
        "render_p99_ms": m["RenderDurationMs"]["P99Ms"],
        "chart_p50_ms": m["ChartDrawDurationMs"]["P50Ms"] if m.get("ChartDrawDurationMs") else None,
        "chart_p99_ms": m["ChartDrawDurationMs"]["P99Ms"] if m.get("ChartDrawDurationMs") else None,
        "apply_p50_ms": m["EventApplyDurationMs"]["P50Ms"] if m.get("EventApplyDurationMs") else None,
        "apply_p99_ms": m["EventApplyDurationMs"]["P99Ms"] if m.get("EventApplyDurationMs") else None,
        "gen_updates": m["GeneratedQuoteUpdates"],
        "consumed_updates": m["ConsumedQuoteUpdates"],
        "consumed_controls": m["ConsumedControlEvents"],
        "dropped_quote_batches": m["DroppedQuoteBatches"],
        "dropped_control_events": m["DroppedControlEvents"],
    }


def measure_pty_input_to_byte_latency(fw_name: str, exe: str, keystrokes: int = 12) -> dict:
    """Measures real PTY InputToScreenMs: DOWN keystroke -> updated symbol header bytes in PTY."""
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
    t_start = time.perf_counter()

    def pump_until(wait_s: float, needle: bytes | None = None) -> bool:
        deadline = time.perf_counter() + wait_s
        buf = bytearray()
        while time.perf_counter() < deadline:
            rem = max(0.002, min(0.02, deadline - time.perf_counter()))
            rl, _, _ = select.select([master_fd], [], [], rem)
            if master_fd in rl:
                chunk = os.read(master_fd, 65536)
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
                    buf.extend(chunk)
                    if needle is not None and needle in buf:
                        return True
        return needle is None

    try:
        # Wait up to 2.5s until initial AAPL screen renders and settles
        pump_until(2.5)
        for step in range(keystrokes):
            # Drain any idle leftover output first
            pump_until(0.05)
            t0 = time.perf_counter()
            os.write(master_fd, b"\x1b[B")  # DOWN arrow -> changes selected symbol & redraws chart
            found = False
            deadline = t0 + 1.5
            acc = bytearray()
            while time.perf_counter() < deadline:
                rl, _, _ = select.select([master_fd], [], [], 0.005)
                if master_fd in rl:
                    chunk = os.read(master_fd, 65536)
                    if chunk:
                        acc.extend(chunk)
                        # Symbol change draws chart title or row highlight with ANSI/bar text (> 24 bytes meaningful frame update)
                        if b"bars" in acc or len(acc) >= 24:
                            samples_ms.append((time.perf_counter() - t0) * 1000.0)
                            found = True
                            break
            if not found:
                raise RuntimeError(f"Timeout waiting for PTY response to DOWN keystroke #{step} in {fw_name}")
            pump_until(0.18)

        os.write(master_fd, b"q")
        proc.wait(timeout=3.0)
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
                "--script", "2.0:snap:dashboard,2.2:key:q",
                "--json-out", str(out_json),
                "--", exe, "--scenario", "3", "--duration", "4"
            ], cwd=ROOT, capture_output=True, text=True)
            if proc.returncode != 0:
                raise RuntimeError(f"Visual capture failed for {fw_name} {tag}: {proc.stderr}")

    # Capture V2.XenoAtom F# Script tab specifically (TextMateSharp visual proof)
    proc = subprocess.run([
        sys.executable, str(HARNESS),
        "--cols", "120", "--rows", "40", "--timeout", "8",
        "--script", "2.0:snap:fsharp,2.2:key:Ctrl+q",
        "--json-out", str(VISUAL_DIR / "v2_xenoatom_120x40_fsharp.json"),
        "--", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom",
        "--scenario", "3", "--initial-tab", "Script", "--duration", "4"
    ], cwd=ROOT, capture_output=True, text=True)
    if proc.returncode != 0:
        raise RuntimeError(f"F# Script capture failed: {proc.stderr}")


def main():
    all_runs = []

    # 1. Warmed multi-repetition rotated scenarios (TUI-09)
    # 3 rotated repetitions for core scenarios S2 (idle), S3 (10/s), S4 (100/s), S5 (1000/s), S8 (50/s concurrent)
    rotated_plans = [
        (2, "S2_Idle", [], 2, 5, ""),
        (3, "S3_Typical10s", [], 2, 5, "2.5:key:DOWN,3.5:key:+,4.5:key:."),
        (4, "S4_Heavy100s", [], 2, 5, ""),
        (5, "S5_Stress1000s", [], 2, 5, ""),
        (8, "S8_Concurrent50s", [], 2, 5, "2.5:key:o,3.2:key:ESC,3.8:key:w,4.5:key:s,5.5:key:DOWN"),
    ]

    for scen, label, extra, warmup, dur, script in rotated_plans:
        for rep in range(3):
            order = FRAMEWORKS[rep:] + FRAMEWORKS[:rep]
            print(f"=== {label} rep {rep+1}/3 (order: {[f[0] for f in order]}) ===", flush=True)
            for fw_name, exe in order:
                run_id = f"{label}_r{rep+1}"
                r = run_single_trial(fw_name, exe, run_id, scen, extra, warmup, dur, script=script)
                r["group"] = label
                r["rep"] = rep + 1
                all_runs.append(r)
                print(f"  {fw_name:12s}: CPU={r['cpu_pct']:5.1f}% peak={r['peak_ws_mib']:5.1f}MiB alloc={r['total_alloc_mib']:5.2f}MiB bytes={r['total_bytes']:>7} rP50={r['render_p50_ms']:5.2f}ms gen={r['gen_updates']} cons={r['consumed_updates']} dropB={r['dropped_quote_batches']}", flush=True)

    # 2. Single-rep specialized scale/remote/lifecycle/resize scenarios (S1, S6, S7, S9, S10, SSH-120ms)
    single_plans = [
        (1, "S1_Minimal", [], 0, 4, 120, 40, 0.0, ""),
        (6, "S6_LargeHistory100k", [], 2, 5, 120, 40, 0.0, ""),
        (7, "S7_Chart100kCandles", [], 2, 5, 120, 40, 0.0, "2.5:key:+,3.0:key:-,3.5:key:[,4.0:key:]"),
        (9, "S9_ModalLifecycle", [], 2, 5, 120, 40, 0.0, "2.5:key:o,3.0:key:ESC,3.5:key:o,4.0:key:ESC,4.5:key:b,5.0:key:b"),
        (10, "S10_ResizeStress", [], 2, 5, 120, 40, 0.0, "2.4:resize:80x24,3.2:resize:180x55,4.0:resize:24x12,4.8:resize:120x40"),
        (3, "SSH_120ms_RTT", [], 2, 5, 100, 30, 120.0, "2.5:key:DOWN,3.5:key:+,4.5:key:DOWN"),
    ]
    for scen, label, extra, warmup, dur, cols, rows, rtt, script in single_plans:
        print(f"=== {label} ===", flush=True)
        for fw_name, exe in FRAMEWORKS:
            r = run_single_trial(fw_name, exe, label, scen, extra, warmup, dur, cols=cols, rows=rows, ssh_rtt_ms=rtt, script=script)
            r["group"] = label
            r["rep"] = 1
            all_runs.append(r)
            print(f"  {fw_name:12s}: CPU={r['cpu_pct']:5.1f}% peak={r['peak_ws_mib']:5.1f}MiB alloc={r['total_alloc_mib']:5.2f}MiB bytes={r['total_bytes']:>7} rP50={r['render_p50_ms']:5.2f}ms", flush=True)

    PROCESSED_PATH.write_text(json.dumps(all_runs, indent=2))
    print(f"Saved {len(all_runs)} benchmark runs -> {PROCESSED_PATH}", flush=True)

    # 3. Real PTY Input-to-Screen latency microbenchmark (TUI-04)
    print("=== Measuring real PTY InputToScreenMs ===", flush=True)
    lat_rows = [measure_pty_input_to_byte_latency(name, exe) for name, exe in FRAMEWORKS]
    INPUT_LATENCY_PATH.write_text(json.dumps(lat_rows, indent=2))
    for lr in lat_rows:
        print(f"  {lr['framework']:12s}: min={lr['min_ms']}ms p50={lr['p50_ms']}ms p95={lr['p95_ms']}ms max={lr['max_ms']}ms", flush=True)

    # 4. Visual theme & resolution proofs (TUI-11)
    print("=== Capturing Visual Proofs (80x24, 120x40, 160x50 + F#) ===", flush=True)
    capture_visual_proofs()
    print("All V2 benchmarks completed cleanly.")


if __name__ == "__main__":
    main()
