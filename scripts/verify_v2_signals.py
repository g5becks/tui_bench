#!/usr/bin/env python3
"""
V2 Terminal Restoration & Signal Safety Verification (TUI-08).
Tests each finalist (V2.XenoAtom, V2.Hex1b, V2.TUIKit) across:
  1. Normal 'q' quit
  2. SIGINT (Ctrl+C / interrupt)
  3. SIGTERM
  4. True stdin EOF (closed stdin pipe while stdout/stderr attached to PTY)
Verifies exit_code, alt-screen exit, cursor visibility restoration, mouse mode cleanup,
bracketed paste cleanup, and inspects startup/teardown ANSI sequences.
"""
import json
import os
import pty
import select
import signal
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HARNESS = ROOT / "scripts" / "pty_harness.py"
OUT_JSON = ROOT / "results" / "v2" / "processed" / "v2_signals.json"
CAST_DIR = ROOT / "results" / "v2" / "raw" / "signals"
OUT_JSON.parent.mkdir(parents=True, exist_ok=True)
CAST_DIR.mkdir(parents=True, exist_ok=True)

CANDIDATES = [
    ("V2.XenoAtom", "./candidates/V2.XenoAtom/bin/Release/net11.0/V2.XenoAtom"),
    ("V2.Hex1b", "./candidates/V2.Hex1b/bin/Release/net11.0/V2.Hex1b"),
    ("V2.TUIKit", "./candidates/V2.TUIKit/bin/Release/net11.0/V2.TUIKit"),
]


def run_pty_mode(name: str, exe: str, mode: str) -> dict:
    script = {
        "quit_key": "1.6:snap:ready,1.8:key:q",
        "sigint": "1.6:snap:ready,1.8:sigint:0",
        "sigterm": "1.6:snap:ready,1.8:sigterm:0",
    }[mode]
    out_path = CAST_DIR / f"{name}_{mode}.json"
    cast_path = CAST_DIR / f"{name}_{mode}.cast"

    proc = subprocess.run(
        [
            sys.executable, str(HARNESS),
            "--cols", "100", "--rows", "30", "--timeout", "7",
            "--script", script,
            "--json-out", str(out_path),
            "--cast-out", str(cast_path),
            "--", exe, "--scenario", "3", "--duration", "12"
        ],
        cwd=ROOT, capture_output=True, text=True
    )
    if proc.returncode != 0 or not out_path.exists():
        raise RuntimeError(f"Signal test failed for {name}/{mode}: rc={proc.returncode}, stderr={proc.stderr}")
    data = json.loads(out_path.read_text())

    # Inspect startup first 6 chunks for interleaved CSI (TUI-08)
    startup_chunks = []
    teardown_chunks = []
    if cast_path.exists():
        lines = cast_path.read_text(errors="replace").splitlines()[1:]
        events = [json.loads(ln) for ln in lines if ln.strip()]
        startup_chunks = [e[2] for e in events[:6]]
        teardown_chunks = [e[2] for e in events[-4:]]

    return {
        "framework": name,
        "mode": mode,
        "exit_code": data["exit_code"],
        "elapsed_sec": data["elapsed_sec"],
        "entered_alt_screen": data["entered_alt_screen"],
        "exited_alt_screen": data["exited_alt_screen"],
        "restored_alt_screen": data["restored_alt_screen"],
        "restored_cursor_visible": data["restored_cursor_visible"],
        "active_mouse_modes_on_exit": data["active_mouse_modes_on_exit"],
        "bracketed_paste_on_exit": data["bracketed_paste_on_exit"],
        "ready_rendered_aapl": "AAPL" in data.get("snapshots", {}).get("ready", ""),
        "startup_sample_repr": [repr(c[:80]) for c in startup_chunks],
        "teardown_sample_repr": [repr(c[-80:]) for c in teardown_chunks],
    }


def run_eof_mode(name: str, exe: str) -> dict:
    """Tests true stdin EOF cleanly with stdout/stderr on PTY and stdin on a closed pipe."""
    import sys as _sys
    sys.path.insert(0, str(ROOT / "scripts"))
    from pty_harness import MinimalVtScreen, set_winsize

    master_fd, slave_fd = pty.openpty()
    set_winsize(master_fd, 100, 30)
    stdin_r, stdin_w = os.pipe()
    env = os.environ.copy()
    env.setdefault("TERM", "xterm-256color")
    env["COLORTERM"] = "truecolor"

    proc = subprocess.Popen(
        [exe, "--scenario", "3", "--duration", "4", "--auto-exit"],
        stdin=stdin_r,
        stdout=slave_fd,
        stderr=slave_fd,
        env=env,
        cwd=ROOT,
        preexec_fn=os.setsid,
        close_fds=True,
    )
    os.close(slave_fd)
    os.close(stdin_r)

    screen = MinimalVtScreen(100, 30)
    t0 = time.perf_counter()
    eof_sent = False
    try:
        while True:
            elapsed = time.perf_counter() - t0
            if not eof_sent and elapsed >= 1.2:
                os.close(stdin_w)
                eof_sent = True

            rlist, _, _ = select.select([master_fd], [], [], 0.03)
            if master_fd in rlist:
                try:
                    chunk = os.read(master_fd, 65536)
                    if chunk:
                        screen.feed(chunk)
                except OSError:
                    break

            if proc.poll() is not None:
                # drain remaining
                while True:
                    rlist, _, _ = select.select([master_fd], [], [], 0.03)
                    if master_fd not in rlist:
                        break
                    chunk = os.read(master_fd, 65536)
                    if not chunk:
                        break
                    screen.feed(chunk)
                break

            if elapsed >= 7.0:
                os.killpg(os.getpgid(proc.pid), signal.SIGKILL)
                proc.wait(timeout=1.0)
                break
    finally:
        if not eof_sent:
            try: os.close(stdin_w)
            except OSError: pass
        try: os.close(master_fd)
        except OSError: pass

    return {
        "framework": name,
        "mode": "stdin_eof",
        "exit_code": proc.returncode,
        "elapsed_sec": round(time.perf_counter() - t0, 3),
        "entered_alt_screen": screen.entered_alt_screen if hasattr(screen, "entered_alt_screen") else screen.entered_alt,
        "exited_alt_screen": screen.exited_alt,
        "restored_alt_screen": (not screen.alt_screen) if screen.entered_alt else True,
        "restored_cursor_visible": screen.cursor_visible,
        "active_mouse_modes_on_exit": sorted(screen.mouse_modes),
        "bracketed_paste_on_exit": screen.bracketed_paste,
    }


def main():
    results = []
    for name, exe in CANDIDATES:
        for mode in ["quit_key", "sigint", "sigterm"]:
            print(f"[signal] {name} :: {mode}...", flush=True)
            results.append(run_pty_mode(name, exe, mode))
        print(f"[signal] {name} :: stdin_eof...", flush=True)
        results.append(run_eof_mode(name, exe))

    OUT_JSON.write_text(json.dumps(results, indent=2))
    print(f"Saved {len(results)} signal verification records -> {OUT_JSON}")
    for r in results:
        ok = (
            r["exit_code"] == 0
            and r["restored_alt_screen"]
            and r["restored_cursor_visible"]
            and len(r["active_mouse_modes_on_exit"]) == 0
            and not r["bracketed_paste_on_exit"]
        )
        print(f"  {r['framework']:12s} {r['mode']:10s} rc={r['exit_code']:>3} alt={r['restored_alt_screen']} cur={r['restored_cursor_visible']} mouse={r['active_mouse_modes_on_exit']} paste={r['bracketed_paste_on_exit']} => {'CLEAN' if ok else 'DIRTY'}")


if __name__ == "__main__":
    main()
