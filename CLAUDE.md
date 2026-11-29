# DeskPanel — instructions for Claude Code

Read `PLAN.md` first. It is the source of truth for scope, architecture, protocol and milestones.

## Environment

- Host: Windows 11 on a Razer Blade 15 (2023), i7-13800H, RTX 4070 Laptop GPU (Optimus). Use PowerShell, not WSL:
  the agent needs Windows APIs and the Windows adb.
- Sensor work (CPU temps/power) needs an elevated terminal **and the PawnIO driver**
  (`winget install namazso.PawnIO`). LibreHardwareMonitor reads Intel MSRs through PawnIO, not WinRing0,
  which this host blocks via Memory Integrity. If a sensor reads null, check both before debugging code:
  `--dump` prints elevation and PawnIO status in its header.
- Phone connects over USB with USB debugging on. Check `adb devices` before any phone step.

## Stack

- Agent: C# / .NET 10, `net10.0-windows`, Kestrel minimal API, LibreHardwareMonitorLib, WinForms NotifyIcon for the tray.
  xUnit for tests.
- Android: Kotlin, Jetpack Compose, OkHttp, kotlinx.serialization, DataStore. minSdk 26, targetSdk 35. Gradle Kotlin DSL.
- Protocol contract lives in `shared/`. Change `shared/snapshot.schema.json` and `shared/protocol.md` first, then both sides.

## Rules

- Work milestone by milestone, in order. A milestone is done only when its "Done when" check in `PLAN.md` passes on
  real hardware (or the emulator for UI-only steps). Show the evidence (command output, screenshot) before moving on.
- Security invariants — never relax these:
  - The agent binds to `127.0.0.1` only. No `0.0.0.0`, no extra listeners, no proxies.
  - Every `/ws` connection needs the token (constant-time compare). Reject non-loopback Host headers and any browser `Origin`.
  - Never log, print or commit the token. `config.json` is DPAPI-protected and git-ignored.
  - v1 is read-only: no endpoint may run commands, launch processes or change system state.
- Don't wake the dGPU: check its power state before querying it, and report `"asleep"` instead of polling.
- Map sensors by type/role, never by hard-coded sensor names.
- Any snapshot field may be null; both sides must handle it.
- Keep the transport (USB/adb) isolated from sampling and UI so Wi-Fi can be added later.
- Small, focused commits per milestone step. Run agent tests (`dotnet test`) and `./gradlew assembleDebug` before committing.

## Useful commands

```powershell
dotnet run --project agent/DeskPanel.Agent -- --dump      # milestone 1 sensor dump (elevated terminal)
dotnet test agent/DeskPanel.Agent.Tests
adb devices
adb reverse tcp:8765 tcp:8765
adb reverse --list
cd android; ./gradlew installDebug
```
