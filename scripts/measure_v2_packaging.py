#!/usr/bin/env python3
"""
V2 Packaging, Trimming & NativeAOT Evaluation (TUI-09, TUI-13, TUI-16).
Separates verified osx-arm64 runtime execution from cross-RID publish artifact checks,
diagnoses any AOT runtime failure with captured stdout/stderr, tests XenoAtom TextMateSharp
F# editor inside NativeAOT, and verifies zero IL2026/IL3050 warnings in shared libraries.
"""
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PUB_BASE = ROOT / ".publish_v2_tmp"
HARNESS = ROOT / "scripts" / "pty_harness.py"
OUT_JSON = ROOT / "results" / "v2" / "processed" / "v2_packaging.json"
OUT_JSON.parent.mkdir(parents=True, exist_ok=True)

PROJECTS = [
    ("V2.XenoAtom", "candidates/V2.XenoAtom/V2.XenoAtom.csproj", "V2.XenoAtom"),
    ("V2.Hex1b", "candidates/V2.Hex1b/V2.Hex1b.csproj", "V2.Hex1b"),
    ("V2.TUIKit", "candidates/V2.TUIKit/V2.TUIKit.csproj", "V2.TUIKit"),
]

ENV = os.environ.copy()
ENV["DOTNET_CLI_HOME"] = str(ROOT / ".dotnet_home")
ENV["NUGET_PACKAGES"] = str(ROOT / ".nuget_pkgs")


def dir_size_mib(path: Path) -> float:
    total = sum(f.stat().st_size for f in path.rglob("*") if f.is_file())
    return round(total / (1024 * 1024), 2)


def run_pty_check(exe: Path, label: str, initial_tab: str = "Positions") -> dict:
    pty_json = PUB_BASE / f"{exe.name}_{label}_{initial_tab}.json"
    cast_file = PUB_BASE / f"{exe.name}_{label}_{initial_tab}.cast"
    quit_seq = "2.6:snap:ready,3.0:sigint:0" if initial_tab == "Script" else "2.6:snap:ready,3.0:key:q"
    proc = subprocess.run([
        sys.executable, str(HARNESS),
        "--cols", "110", "--rows", "34", "--timeout", "10",
        "--script", quit_seq,
        "--json-out", str(pty_json),
        "--cast-out", str(cast_file),
        "--", str(exe), "--watchlist", "50", "--history", "50", "--candles", "200",
        "--rate", "5", "--duration", "4", "--initial-tab", initial_tab
    ], cwd=ROOT, capture_output=True, text=True)

    if not pty_json.exists():
        return {
            "verified": False,
            "reason": f"Harness failed rc={proc.returncode}: {proc.stderr[:400]}",
        }
    pd = json.loads(pty_json.read_text())
    snap = pd.get("snapshots", {}).get("ready", "")
    tail = ""
    if cast_file.exists():
        tail = cast_file.read_text(errors="replace")[-600:]
    ok = (
        pd.get("exit_code") == 0
        and "AAPL" in snap
        and bool(pd.get("restored_alt_screen"))
        and len(pd.get("active_mouse_modes_on_exit", [])) == 0
    )
    if initial_tab == "Script":
        ok = ok and ("SwingTrading" in snap or "evaluateRule" in snap)
    return {
        "verified": ok,
        "exit_code": pd.get("exit_code"),
        "first_byte_sec": pd.get("first_byte_sec"),
        "rendered_aapl": "AAPL" in snap,
        "rendered_fsharp": ("SwingTrading" in snap or "evaluateRule" in snap),
        "restored_alt_screen": pd.get("restored_alt_screen"),
        "raw_tail_repr": repr(tail[-250:]) if not ok else None,
    }


def publish_case(name: str, csproj: str, asm: str, label: str, rid: str | None, args: list[str], is_aot: bool = False, is_host_runtime: bool = False) -> dict:
    out_dir = PUB_BASE / name.lower().replace(".", "_") / label
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    r_cmd = ["dotnet", "restore", csproj, "--source", str(ROOT / ".nuget_pkgs"), "-m:1", "--disable-build-servers"]
    if rid:
        r_cmd += ["-r", rid]
    if is_aot:
        r_cmd += ["-p:PublishAot=true"]
    r_proc = subprocess.run(r_cmd, cwd=ROOT, env=ENV, capture_output=True, text=True)

    cmd = ["dotnet", "publish", csproj, "-c", "Release", "-o", str(out_dir), "--no-restore", "-m:1", "--disable-build-servers"] + args
    proc = subprocess.run(cmd, cwd=ROOT, env=ENV, capture_output=True, text=True)
    combined = r_proc.stdout + "\n" + r_proc.stderr + "\n" + proc.stdout + "\n" + proc.stderr
    trim_warnings = [ln.strip() for ln in combined.splitlines() if "IL2" in ln or "IL3" in ln or "warning IL" in ln]
    errors = [ln.strip() for ln in combined.splitlines() if ": error " in ln]
    exe = out_dir / (asm + (".exe" if rid == "win-x64" else ""))
    exe_mib = round(exe.stat().st_size / (1024 * 1024), 2) if exe.exists() else None

    runtime_check = None
    fsharp_aot_check = None
    if proc.returncode == 0 and is_host_runtime and exe.exists():
        runtime_check = run_pty_check(exe, label, "Positions")
        if name == "V2.XenoAtom" and is_aot:
            fsharp_aot_check = run_pty_check(exe, label, "Script")

    return {
        "framework": name,
        "profile": label,
        "verification_scope": "host_osx_arm64_runtime" if is_host_runtime else "publish_artifact_only",
        "succeeded": proc.returncode == 0,
        "total_dir_mib": dir_size_mib(out_dir) if proc.returncode == 0 else None,
        "binary_mib": exe_mib,
        "trim_or_aot_warning_count": len(trim_warnings),
        "sample_warnings": trim_warnings[:6],
        "errors": errors[:5],
        "runtime_check": runtime_check,
        "fsharp_editor_aot_check": fsharp_aot_check,
    }


def main():
    if PUB_BASE.exists():
        shutil.rmtree(PUB_BASE)
    PUB_BASE.mkdir(parents=True, exist_ok=True)

    rows = []
    for name, csproj, asm in PROJECTS:
        print(f"=== V2 Packaging {name} ===", flush=True)
        cases = [
            ("fx_dep", None, [], False, False),
            ("self_contained_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true"], False, True),
            ("singlefile_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true", "-p:PublishSingleFile=true"], False, True),
            ("trimmed_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False, True),
            ("aot_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "-p:PublishAot=true"], True, True),
            ("singlefile_linux_x64", "linux-x64", ["-r", "linux-x64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False, False),
            ("singlefile_linux_arm64", "linux-arm64", ["-r", "linux-arm64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False, False),
            ("singlefile_win_x64", "win-x64", ["-r", "win-x64", "--self-contained", "true", "-p:PublishSingleFile=true"], False, False),
        ]
        for label, rid, args, is_aot, is_host in cases:
            print(f"  -> {label}...", flush=True)
            res = publish_case(name, csproj, asm, label, rid, args, is_aot, is_host)
            rows.append(res)
            rt = res["runtime_check"]
            rt_str = f"rt_ok={rt['verified']}" if rt else "publish-only"
            print(f"     ok={res['succeeded']} bin={res['binary_mib']}MiB dir={res['total_dir_mib']}MiB warn={res['trim_or_aot_warning_count']} {rt_str}", flush=True)

    OUT_JSON.write_text(json.dumps(rows, indent=2))
    print(f"\nSaved {len(rows)} rows -> {OUT_JSON}")


if __name__ == "__main__":
    main()
