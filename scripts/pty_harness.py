#!/usr/bin/env python3
"""
Reproducible PTY test & measurement harness for .NET TUI applications.
Executes a command in a real macOS/POSIX pseudoterminal, measures exact PTY bytes,
tracks ANSI terminal mode restoration (alt-screen, cursor, mouse, bracketed paste),
supports scripted keystrokes, SIGWINCH resizes, simulated SSH latency, and saves
raw ANSI streams + minimal VT screen dumps + JSON telemetry.
"""
import argparse
import fcntl
import json
import os
import pty
import re
import select
import signal
import struct
import subprocess
import sys
import termios
import time

CSI_RE = re.compile(rb"\x1b\[([0-9;:<>=?]*)([A-Za-z@`~])")
OSC_RE = re.compile(rb"\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)")

class MinimalVtScreen:
    """Lightweight ANSI/CSI screen buffer for verifying rendered text and restoration flags."""
    def __init__(self, cols: int, rows: int):
        self.cols = cols
        self.rows = rows
        self.grid = [[" "] * cols for _ in range(rows)]
        self.row = 0
        self.col = 0
        self.alt_screen = False
        self.cursor_visible = True
        self.mouse_modes = set()
        self.bracketed_paste = False
        self.entered_alt = False
        self.exited_alt = False
        self.saw_cursor_hide = False
        self.saw_cursor_show = False
        self.saw_mouse_enable = False
        self.saw_mouse_disable = False
        self.clear_screen_count = 0
        self.truecolor_sequences = 0
        self.csi_count = 0
        self._buf = bytearray()

    def resize(self, cols: int, rows: int):
        new_grid = [[" "] * cols for _ in range(rows)]
        for r in range(min(self.rows, rows)):
            for c in range(min(self.cols, cols)):
                new_grid[r][c] = self.grid[r][c]
        self.grid = new_grid
        self.cols = cols
        self.rows = rows
        self.row = min(self.row, rows - 1)
        self.col = min(self.col, cols - 1)

    def feed(self, data: bytes):
        self._buf.extend(data)
        text = self._buf.decode("utf-8", errors="replace")
        # Keep trailing incomplete escape if any
        last_esc = text.rfind("\x1b")
        if last_esc != -1 and len(text) - last_esc < 32 and not any(c.isalpha() or c in "~@\x07\\" for c in text[last_esc+1:]):
            rem = text[last_esc:]
            text = text[:last_esc]
            self._buf = bytearray(rem.encode("utf-8"))
        else:
            self._buf.clear()

        i = 0
        n = len(text)
        while i < n:
            ch = text[i]
            if ch == "\x1b" and i + 1 < n:
                nxt = text[i + 1]
                if nxt == "[":
                    j = i + 2
                    while j < n and not ("@" <= text[j] <= "~"):
                        j += 1
                    if j < n:
                        params = text[i + 2:j]
                        cmd = text[j]
                        self._handle_csi(params, cmd)
                        i = j + 1
                        continue
                elif nxt in ("]", "_", "P", "^", "X"):
                    j = i + 2
                    while j < n:
                        if text[j] == "\x07":
                            j += 1
                            break
                        if text[j] == "\x1b" and j + 1 < n and text[j + 1] == "\\":
                            j += 2
                            break
                        j += 1
                    i = j
                    continue
                elif nxt in ("(", ")", "*", "+"):
                    i += 3
                    continue
                else:
                    i += 2
                    continue
            elif ch == "\r":
                self.col = 0
            elif ch == "\n":
                if self.row < self.rows - 1:
                    self.row += 1
                else:
                    self.grid.pop(0)
                    self.grid.append([" "] * self.cols)
            elif ch == "\b":
                if self.col > 0:
                    self.col -= 1
            elif ch >= " ":
                if 0 <= self.row < self.rows and 0 <= self.col < self.cols:
                    self.grid[self.row][self.col] = ch
                if self.col < self.cols - 1:
                    self.col += 1
            i += 1

    def _handle_csi(self, params: str, cmd: str):
        self.csi_count += 1
        if params.startswith("?"):
            codes = [p for p in params[1:].split(";") if p]
            enable = (cmd == "h")
            disable = (cmd == "l")
            for code in codes:
                if code in ("1049", "47", "1047"):
                    if enable:
                        self.alt_screen = True
                        self.entered_alt = True
                    elif disable:
                        self.alt_screen = False
                        self.exited_alt = True
                elif code == "25":
                    if enable:
                        self.cursor_visible = True
                        self.saw_cursor_show = True
                    elif disable:
                        self.cursor_visible = False
                        self.saw_cursor_hide = True
                elif code in ("1000", "1002", "1003", "1006", "1015"):
                    if enable:
                        self.mouse_modes.add(code)
                        self.saw_mouse_enable = True
                    elif disable:
                        self.mouse_modes.discard(code)
                        self.saw_mouse_disable = True
                elif code == "2004":
                    if enable:
                        self.bracketed_paste = True
                    elif disable:
                        self.bracketed_paste = False
            return

        parts = [int(p) if p.isdigit() else 0 for p in params.split(";")] if params else []
        if cmd in ("H", "f"):
            r = (parts[0] if len(parts) >= 1 and parts[0] > 0 else 1) - 1
            c = (parts[1] if len(parts) >= 2 and parts[1] > 0 else 1) - 1
            self.row = max(0, min(self.rows - 1, r))
            self.col = max(0, min(self.cols - 1, c))
        elif cmd == "G":
            c = (parts[0] if len(parts) >= 1 and parts[0] > 0 else 1) - 1
            self.col = max(0, min(self.cols - 1, c))
        elif cmd == "A":
            self.row = max(0, self.row - (parts[0] if parts and parts[0] > 0 else 1))
        elif cmd == "B":
            self.row = min(self.rows - 1, self.row + (parts[0] if parts and parts[0] > 0 else 1))
        elif cmd == "C":
            self.col = min(self.cols - 1, self.col + (parts[0] if parts and parts[0] > 0 else 1))
        elif cmd == "D":
            self.col = max(0, self.col - (parts[0] if parts and parts[0] > 0 else 1))
        elif cmd == "J":
            mode = parts[0] if parts else 0
            if mode in (2, 3):
                self.clear_screen_count += 1
                self.grid = [[" "] * self.cols for _ in range(self.rows)]
                self.row = 0
                self.col = 0
            elif mode == 0:
                for c in range(self.col, self.cols):
                    self.grid[self.row][c] = " "
                for r in range(self.row + 1, self.rows):
                    self.grid[r] = [" "] * self.cols
        elif cmd == "K":
            mode = parts[0] if parts else 0
            if mode == 0:
                for c in range(self.col, self.cols):
                    self.grid[self.row][c] = " "
            elif mode == 2:
                self.grid[self.row] = [" "] * self.cols
        elif cmd == "m":
            if "38;2;" in params or "48;2;" in params:
                self.truecolor_sequences += 1

    def dump_text(self) -> str:
        return "\n".join("".join(row).rstrip() for row in self.grid)


def set_winsize(fd: int, cols: int, rows: int):
    winsize = struct.pack("HHHH", rows, cols, 0, 0)
    fcntl.ioctl(fd, termios.TIOCSWINSZ, winsize)


def decode_key_token(token: str) -> bytes:
    mapping = {
        "ENTER": b"\r",
        "RETURN": b"\r",
        "TAB": b"\t",
        "ESC": b"\x1b",
        "CTRL_C": b"\x03",
        "CTRL_P": b"\x10",
        "CTRL_Q": b"\x11",
        "UP": b"\x1b[A",
        "DOWN": b"\x1b[B",
        "RIGHT": b"\x1b[C",
        "LEFT": b"\x1b[D",
        "F1": b"\x1bOP",
        "F5": b"\x1b[15~",
    }
    if token in mapping:
        return mapping[token]
    return token.encode("utf-8")


def run_pty(args):
    cols, rows = args.cols, args.rows
    screen = MinimalVtScreen(cols, rows)
    env = os.environ.copy()
    env["TERM"] = args.term
    env["COLORTERM"] = "truecolor"
    env.setdefault("LANG", "C.UTF-8")

    master_fd, slave_fd = pty.openpty()
    set_winsize(slave_fd, cols, rows)

    start_ts = time.perf_counter()
    first_byte_ts = None
    total_bytes = 0
    raw_chunks = bytearray()
    cast_events = []

    proc = subprocess.Popen(
        args.cmd,
        stdin=slave_fd,
        stdout=slave_fd,
        stderr=slave_fd,
        env=env,
        cwd=args.cwd or os.getcwd(),
        preexec_fn=os.setsid,
        close_fds=True,
    )
    os.close(slave_fd)

    # Scripted timeline: list of (time_offset_sec, action, payload)
    # Actions encoded in --script as comma-separated items: "1.0:key:DOWN", "1.5:resize:100x30", "2.0:key:q"
    actions = []
    if args.script:
        for item in args.script.split(","):
            item = item.strip()
            if not item:
                continue
            parts = item.split(":", 2)
            actions.append((float(parts[0]), parts[1], parts[2]))
    actions.sort(key=lambda x: x[0])
    next_action = 0

    screen_snapshots = {}
    snap_at_first_idle = False

    def drain(max_wait=0.05):
        nonlocal first_byte_ts, total_bytes
        rlist, _, _ = select.select([master_fd], [], [], max_wait)
        if master_fd in rlist:
            try:
                chunk = os.read(master_fd, 65536)
                if chunk:
                    now = time.perf_counter() - start_ts
                    if first_byte_ts is None:
                        first_byte_ts = now
                    if args.ssh_rtt_ms > 0:
                        time.sleep(args.ssh_rtt_ms / 2000.0)
                    total_bytes += len(chunk)
                    raw_chunks.extend(chunk)
                    screen.feed(chunk)
                    # Respond to terminal capability/CPR queries like a real terminal emulator
                    if b"\x1b[6n" in chunk:
                        cpr = f"\x1b[{screen.row + 1};{screen.col + 1}R".encode("ascii")
                        try: os.write(master_fd, cpr)
                        except OSError: pass
                    if b"\x1b[c" in chunk or b"\x1b[0c" in chunk:
                        try: os.write(master_fd, b"\x1b[?62;22c")
                        except OSError: pass
                    if b"\x1b[?u" in chunk:
                        try: os.write(master_fd, b"\x1b[?0u")
                        except OSError: pass
                    cast_events.append([round(now, 6), "o", chunk.decode("utf-8", errors="replace")])
                    return True
            except OSError:
                return False
        return False

    try:
        while True:
            elapsed = time.perf_counter() - start_ts
            while next_action < len(actions) and elapsed >= actions[next_action][0]:
                _, act, payload = actions[next_action]
                if act == "key":
                    if args.ssh_rtt_ms > 0:
                        time.sleep(args.ssh_rtt_ms / 2000.0)
                    os.write(master_fd, decode_key_token(payload))
                elif act == "resize":
                    nc, nr = map(int, payload.lower().split("x"))
                    set_winsize(master_fd, nc, nr)
                    os.killpg(os.getpgid(proc.pid), signal.SIGWINCH)
                    screen.resize(nc, nr)
                elif act == "snap":
                    screen_snapshots[payload] = screen.dump_text()
                elif act == "sigint":
                    os.killpg(os.getpgid(proc.pid), signal.SIGINT)
                elif act == "sigterm":
                    os.killpg(os.getpgid(proc.pid), signal.SIGTERM)
                next_action += 1

            got = drain(0.02)
            if not snap_at_first_idle and first_byte_ts is not None and not got and elapsed > first_byte_ts + 0.35:
                screen_snapshots["initial"] = screen.dump_text()
                snap_at_first_idle = True

            rc = proc.poll()
            if rc is not None:
                while drain(0.02):
                    pass
                break

            if elapsed >= args.timeout:
                screen_snapshots["before_kill"] = screen.dump_text()
                try:
                    os.killpg(os.getpgid(proc.pid), signal.SIGTERM)
                    proc.wait(timeout=1.5)
                except Exception:
                    try:
                        os.killpg(os.getpgid(proc.pid), signal.SIGKILL)
                        proc.wait(timeout=1.0)
                    except Exception:
                        pass
                while drain(0.02):
                    pass
                break
    finally:
        try:
            os.close(master_fd)
        except OSError:
            pass

    total_elapsed = time.perf_counter() - start_ts
    exit_code = proc.returncode

    if args.dump_screen:
        os.makedirs(os.path.dirname(args.dump_screen) or ".", exist_ok=True)
        with open(args.dump_screen, "w") as f:
            f.write(screen_snapshots.get("before_quit") or screen_snapshots.get("initial") or screen.dump_text())

    if args.cast_out:
        os.makedirs(os.path.dirname(args.cast_out) or ".", exist_ok=True)
        header = {"version": 2, "width": cols, "height": rows, "timestamp": int(time.time()), "env": {"TERM": args.term}}
        with open(args.cast_out, "w") as f:
            f.write(json.dumps(header) + "\n")
            for ev in cast_events:
                f.write(json.dumps(ev) + "\n")

    summary = {
        "cmd": args.cmd,
        "cols": cols,
        "rows": rows,
        "term": args.term,
        "ssh_rtt_ms": args.ssh_rtt_ms,
        "exit_code": exit_code,
        "elapsed_sec": round(total_elapsed, 4),
        "first_byte_sec": round(first_byte_ts, 4) if first_byte_ts is not None else None,
        "total_bytes": total_bytes,
        "csi_sequences": screen.csi_count,
        "clear_screen_count": screen.clear_screen_count,
        "truecolor_sequences": screen.truecolor_sequences,
        "entered_alt_screen": screen.entered_alt,
        "exited_alt_screen": screen.exited_alt,
        "restored_alt_screen": (not screen.alt_screen) if screen.entered_alt else True,
        "saw_cursor_hide": screen.saw_cursor_hide,
        "saw_cursor_show": screen.saw_cursor_show,
        "restored_cursor_visible": screen.cursor_visible,
        "saw_mouse_enable": screen.saw_mouse_enable,
        "saw_mouse_disable": screen.saw_mouse_disable,
        "active_mouse_modes_on_exit": sorted(screen.mouse_modes),
        "bracketed_paste_on_exit": screen.bracketed_paste,
        "snapshots": screen_snapshots,
        "final_screen_preview": screen.dump_text()[:1500],
    }

    if args.json_out:
        os.makedirs(os.path.dirname(args.json_out) or ".", exist_ok=True)
        with open(args.json_out, "w") as f:
            json.dump(summary, f, indent=2)

    print(json.dumps({k: v for k, v in summary.items() if k not in ("snapshots", "final_screen_preview")}, indent=2))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--cols", type=int, default=120)
    p.add_argument("--rows", type=int, default=40)
    p.add_argument("--term", default="xterm-256color")
    p.add_argument("--cwd", default=None)
    p.add_argument("--timeout", type=float, default=6.0)
    p.add_argument("--ssh-rtt-ms", type=float, default=0.0)
    p.add_argument("--script", default="")
    p.add_argument("--json-out", default=None)
    p.add_argument("--dump-screen", default=None)
    p.add_argument("--cast-out", default=None)
    p.add_argument("cmd", nargs=argparse.REMAINDER)
    args = p.parse_args()
    if args.cmd and args.cmd[0] == "--":
        args.cmd = args.cmd[1:]
    if not args.cmd:
        p.error("Command required after --")
    run_pty(args)


if __name__ == "__main__":
    main()
