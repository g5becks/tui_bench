# Environment Documentation

Captured on **2026-11-30** in `tui_bench` prior to candidate builds.

| Property | Observed Value |
|---|---|
| Operating System | macOS 27.2.1 (Build `26B131`) |
| Kernel | Darwin 27.2.0 (`RELEASE_ARM64_T8142 arm64`) |
| CPU Model | Apple M5 |
| Physical / Logical Cores | 10 / 10 |
| Installed RAM | 25,769,803,776 bytes (24 GiB) |
| .NET SDK | `11.0.100` (commit `297acf930f`, MSBuild `18.12.2-1.26529.118+297acf930f`) |
| .NET Runtimes | `Microsoft.NETCore.App 11.0.0`, `Microsoft.AspNetCore.App 11.0.0` (`osx-arm64`) |
| `DOTNET_ROOT` | `/Users/takinprofit/.local/share/mise/dotnet-root` |
| `DOTNET_MULTILEVEL_LOOKUP` | `0` |
| Terminal Emulators Installed | `/Applications/Ghostty.app`, `/System/Applications/Utilities/Terminal.app`, `/Applications/Termius.app` |
| Multiplexer | `tmux 3.8` (via mise `aqua:tmux/tmux-builds@3.8`) |
| Native / Scripting Tools | `git`, `python3 3.14.10`, `node 26.13.0`, `bun 1.4.4`, `rustc 1.99.1`, `cargo`, `/usr/bin/expect`, `/usr/bin/script` |
| Container / VM Tools | `docker` CLI `29.9.3` (daemon not running), `colima 0.10.3`, `lima 2.3.0` |
| Benchmark Tooling | Custom .NET harness + `BenchmarkDotNet` (available/NuGet) + Python PTY harness (`pty` / `termios` / `pyte` if installed or custom ANSI/VT parser) |
| Shell & Locale | `/bin/zsh`, `LANG=C.UTF-8` |
| Agent Subshell `TERM` | `dumb` (real PTY tests must explicitly set `TERM=xterm-256color` or `TERM=xterm-ghostty` and `COLORTERM=truecolor`) |

## Notes and Limitations

1. **CPU Difference from Prompt Baseline:** The prompt notes an M4 baseline; the actual host CPU reported by `sysctl -n machdep.cpu.brand_string` is **Apple M5** (10 cores, 24 GiB RAM).
2. **.NET 11 Availability:** `.NET SDK 11.0.100` and `.NET 11.0.0` runtime are installed and active. No global `global.json` existed; a workspace-local `global.json` pinning `11.0.100` is used.
3. **Thermal Considerations:** Fanless MacBook Air chassis; benchmarks will run sequentially with cooldown intervals and rotated execution order where practical.
4. **Target Platform Coverage:** Local execution validates `osx-arm64` directly. Cross-compilation and `publish` artifact sizes for `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64` can be measured locally; actual Linux execution can be checked if a container/VM is started (or explicitly marked as cross-compile only / unverified runtime if not). Windows and mobile SSH clients (iPad/iPhone Termius) cannot be directly executed from this macOS host and will be documented with reproducible manual test procedures.
