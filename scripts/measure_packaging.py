#!/usr/bin/env python3
"""
Phase C Packaging, Trimming & NativeAOT Evaluation across osx-arm64, linux-x64, linux-arm64, win-x64.
Measures framework-dependent, self-contained, single-file, trimmed, and NativeAOT sizes, warnings,
and executes the host osx-arm64 NativeAOT binary (if build succeeds) in PTY to verify runtime compatibility.
"""
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PUB_BASE = ROOT / ".publish_tmp"
HARNESS = ROOT / "scripts" / "pty_harness.py"
OUT_JSON = ROOT / "results" / "processed" / "phase_c_packaging.json"
OUT_JSON.parent.mkdir(parents=True, exist_ok=True)

PROJECTS = [
    ("XenoAtom.Terminal.UI", "candidates/PhaseC.XenoAtom/PhaseC.XenoAtom.csproj", "PhaseC.XenoAtom"),
    ("Hex1b", "candidates/PhaseC.Hex1b/PhaseC.Hex1b.csproj", "PhaseC.Hex1b"),
    ("TUIKit", "candidates/PhaseC.TUIKit/PhaseC.TUIKit.csproj", "PhaseC.TUIKit"),
]

ENV = os.environ.copy()
ENV["DOTNET_CLI_HOME"] = str(ROOT / ".dotnet_home")
ENV["NUGET_PACKAGES"] = str(ROOT / ".nuget_pkgs")

def dir_size_mb(path: Path) -> float:
    total = sum(f.stat().st_size for f in path.rglob("*") if f.is_file())
    return round(total / (1024 * 1024), 2)

def publish_case(name: str, csproj: str, asm: str, label: str, rid: str | None, args: list[str], is_aot: bool = False) -> dict:
    out_dir = PUB_BASE / name.lower().replace(".", "_") / label
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    # Restore strictly offline from local .nuget_pkgs global/cache
    r_cmd = ["dotnet", "restore", csproj, "--source", str(ROOT / ".nuget_pkgs"), "-m:1", "--disable-build-servers"]
    if rid:
        r_cmd += ["-r", rid]
    if is_aot:
        r_cmd += ["-p:PublishAot=true"]
    r_proc = subprocess.run(r_cmd, cwd=ROOT, env=ENV, capture_output=True, text=True)

    cmd = ["dotnet", "publish", csproj, "-c", "Release", "-o", str(out_dir), "--no-restore", "-m:1", "--disable-build-servers"] + args
    proc = subprocess.run(cmd, cwd=ROOT, env=ENV, capture_output=True, text=True)
    combined = r_proc.stdout + "\n" + r_proc.stderr + "\n" + proc.stdout + "\n" + proc.stderr
    trim_warnings = [ln.strip() for ln in combined.splitlines() if "IL2" in ln or "IL3" in ln or "PublishAot" in ln or "warning IL" in ln]
    errors = [ln.strip() for ln in combined.splitlines() if ": error " in ln]
    exe = out_dir / (asm + (".exe" if rid == "win-x64" else ""))
    exe_mb = round(exe.stat().st_size / (1024 * 1024), 2) if exe.exists() else None

    runtime_ok = None
    runtime_first_byte = None
    if proc.returncode == 0 and rid == "osx-arm64" and exe.exists() and (is_aot or label == "trimmed_osx_arm64"):
        pty_json = PUB_BASE / f"{name.lower().replace('.', '_')}_{label}_run.json"
        subprocess.run([
            sys.executable, str(HARNESS),
            "--cols", "100", "--rows", "30", "--timeout", "8",
            "--script", "1.0:snap:run,1.2:key:q",
            "--json-out", str(pty_json),
            "--", str(exe), "--watchlist", "50", "--history", "50", "--candles", "200", "--rate", "5", "--duration", "3", "--auto-exit"
        ], cwd=ROOT, check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        if pty_json.exists():
            pd = json.loads(pty_json.read_text())
            snap = pd.get("snapshots", {}).get("run", "")
            runtime_ok = (pd.get("exit_code") == 0 and "AAPL" in snap and bool(pd.get("restored_alt_screen")))
            runtime_first_byte = pd.get("first_byte_sec")

    return {
        "framework": name,
        "profile": label,
        "succeeded": proc.returncode == 0,
        "total_dir_mb": dir_size_mb(out_dir) if proc.returncode == 0 else None,
        "binary_mb": exe_mb,
        "trim_or_aot_warning_count": len(trim_warnings),
        "runtime_verified_ok": runtime_ok,
        "runtime_first_byte_sec": runtime_first_byte,
        "sample_warnings": trim_warnings[:5],
        "errors": errors[:5],
    }

def main():
    if PUB_BASE.exists():
        shutil.rmtree(PUB_BASE)
    PUB_BASE.mkdir(parents=True, exist_ok=True)

    rows = []
    for name, csproj, asm in PROJECTS:
        print(f"=== Packaging {name} ===", flush=True)
        cases = [
            ("fx_dep", None, [], False),
            ("self_contained_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true"], False),
            ("singlefile_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true", "-p:PublishSingleFile=true"], False),
            ("trimmed_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False),
            ("aot_osx_arm64", "osx-arm64", ["-r", "osx-arm64", "-p:PublishAot=true"], True),
            ("singlefile_linux_x64", "linux-x64", ["-r", "linux-x64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False),
            ("singlefile_linux_arm64", "linux-arm64", ["-r", "linux-arm64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False),
            ("singlefile_win_x64", "win-x64", ["-r", "win-x64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:PublishTrimmed=true"], False),
        ]
        for label, rid, extra, is_aot in cases:
            res = publish_case(name, csproj, asm, label, rid, extra, is_aot)
            rows.append(res)
            rt = f" rt_ok={res['runtime_verified_ok']}({res['runtime_first_byte_sec']}s)" if res["runtime_verified_ok"] is not None else ""
            print(f"  {label:24s} | ok={str(res['succeeded']):5s} | dir={str(res['total_dir_mb']):>6s}MB bin={str(res['binary_mb']):>6s}MB | warn={res['trim_or_aot_warning_count']}{rt}", flush=True)

    shutil.rmtree(PUB_BASE, ignore_errors=True)
    OUT_JSON.write_text(json.dumps(rows, indent=2))
    print(f"Saved packaging results to {OUT_JSON}")

if __name__ == "__main__":
    main()
