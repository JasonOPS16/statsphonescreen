# DeskPanel

Turns an Android phone into a USB-connected desk panel showing live stats from a Windows PC.

The phone sits on a stand next to the monitor and shows CPU, GPU, RAM, disk and network at a
glance. Tap a tile for detail: every CPU core as a rev counter, the GPU as four dials, and
what the GPU's engines are actually doing.

Everything stays on the USB cable. The agent listens on `127.0.0.1` only, the phone reaches
it through `adb reverse`, and **no Wi-Fi or network access is involved at any point**.

![The dashboard](docs/images/dashboard-gpu-tile.png)

---

## Install

About five minutes, most of it waiting for downloads.

### 1. PawnIO — 30 seconds

```powershell
winget install namazso.PawnIO
```

**Do not skip this.** LibreHardwareMonitor reads Intel CPU temperature, clock and package
power through PawnIO. Without it those three read null forever, the per-core screen is empty,
and nothing says why. (It used to use WinRing0, which Windows blocks via Memory Integrity on
any recent machine — PawnIO is the signed, HVCI-compatible replacement.)

### 2. Android platform-tools — 1 minute

```powershell
winget install Google.PlatformTools
```

The agent finds `adb` on `PATH`, under `%LOCALAPPDATA%\Android\Sdk\platform-tools`, or
alongside Android Studio. If you already have Android Studio, you already have this.

### 3. The agent — 1 minute

Download `DeskPanel.Agent.exe` from the latest [build
run](../../actions/workflows/build.yml) (artifact `DeskPanel.Agent`), or build it yourself:

```powershell
dotnet publish agent/DeskPanel.Agent -p:PublishProfile=SingleFile
```

One self-contained file, about 63 MB, no .NET runtime needed on the machine. Put it wherever
you keep tools — it is never moved for you, and the startup task remembers where it was.

**Run it as administrator.** Right-click → Run as administrator, or from an elevated
terminal. A small screen icon appears in the system tray; the menu shows what it can see.

Then click **Start at login**. That registers a Scheduled Task that runs it elevated at
logon with no UAC prompt, which is the only reason it is a task and not a startup shortcut.

### 4. The phone — 2 minutes

On the phone, in Settings:

1. **About phone → Software information → tap "Build number" seven times** to unlock
   Developer options.
2. **Developer options → USB debugging → on.**
3. **Developer options → "Disable adb authorization timeout" → on.** Without this some
   phones revoke the authorisation after 7 days and the panel silently stops reconnecting.
4. Plug the phone in and accept **"Allow USB debugging"**. Tick "Always allow from this
   computer".

Install the app, from the latest build run's `deskpanel-debug.apk` artifact or built here:

```powershell
adb install android/app/build/outputs/apk/debug/app-debug.apk
```

### 5. Done

Unplug and replug. The agent opens the app and hands it a token; the panel fills with live
numbers within a few seconds. Nothing to configure, and nothing to launch by hand again.

Worth doing while you are in the phone's settings: turn on **Protect battery** (or your
phone's equivalent charge limit) under Battery. A panel on a desk is plugged in permanently,
and holding a lithium cell at 100% is what wears it out.

---

## Using it

| | |
|---|---|
| **Tap the CPU tile** | Every physical core as a rev counter — the ring sweeps with that core's utilisation, the figure is its clock |
| **Tap the GPU tile** | Utilisation, VRAM, temperature and power as four dials |
| **→ "see engines"** | What the GPU is busy doing: 3D, copy, video decode and encode, and the rest |
| **Tap anywhere** | Back |

The tray menu says whether a phone is connected, whether the app is talking to the agent,
and whether the sensors that need elevation are actually readable.

---

## When something is wrong

**Everything CPU reads `—`.** Not running as administrator, or PawnIO is not installed. The
tray menu says which. `DeskPanel.Agent.exe --dump` prints both in its header along with every
sensor the machine exposes.

**The phone says "Waiting for PC".** The agent is not running, or adb cannot see the phone.
Check `adb devices`: `unauthorized` means the prompt on the phone was dismissed, and an empty
list means Windows cannot see it at all — usually the cable, or a USB mode set to charging
only.

**The phone says "Token refused".** Use **Reset token** in the tray menu, then replug.

**The panel stopped after about a week.** The phone revoked its adb authorisation. Turn on
"Disable adb authorization timeout" (step 4.3) and reaccept the prompt.

**The agent will not start.** Almost always another copy already running — the tray icon may
be hiding under the `^` in the notification area.

**The log** is at `%LOCALAPPDATA%\DeskPanel\logs\agent-YYYY-MM-DD.log`, seven days kept, and
**Open log** in the tray menu opens today's. It never contains the token.

---

## Building from source

```powershell
dotnet test agent/DeskPanel.Agent.Tests     # agent
cd android; ./gradlew assembleDebug          # app
```

Two things that will waste your afternoon otherwise:

- **`ANDROID_HOME` must be set**, or Gradle fails with "SDK location not found". Android
  Studio sets it in its own environment but not necessarily for your shell. Either set the
  variable or put `sdk.dir` in `android/local.properties` (gitignored).
- **The Compose BOM is pinned to `2026.09.00` on purpose.** Compose 1.13 requires
  compileSdk 37.1; this project builds against 37.0. Bumping the BOM without bumping the SDK
  fails with an unhelpful error.

`tools/wscheck` verifies a running agent end to end — that a valid token streams snapshots
and that a bad token, a browser `Origin` and a non-loopback `Host` are all rejected. It reads
the token itself so it never reaches your shell history.

---

## How it fits together

```
 Windows                                        Android
┌───────────────────────────────┐              ┌────────────────────┐
│ DeskPanel.Agent.exe (elevated)│              │ DeskPanel app      │
│                               │              │                    │
│  LibreHardwareMonitor ─┐      │   USB        │  OkHttp WebSocket  │
│  NVML (limits) ────────┼─► 1 Hz sampler      │        │           │
│  WMI / PDH (disks) ────┘      │              │        ▼           │
│                        │      │              │  Compose UI        │
│                        ▼      │              │                    │
│  ws://127.0.0.1:8765/ws ◄─────┼── adb reverse ◄───────┘           │
│                               │              │                    │
│  AdbWatcher ──────────────────┼── launches ──►                    │
└───────────────────────────────┘              └────────────────────┘
```

The wire format is defined in [`shared/protocol.md`](shared/protocol.md) and enforced by
[`shared/snapshot.schema.json`](shared/snapshot.schema.json), which the agent's tests
validate sample snapshots against. Change those first, then both sides.

[`PLAN.md`](PLAN.md) is the scope and milestone list. `docs/` holds the evidence for each
milestone — command output and screenshots from real hardware.

---

## Security

- **Loopback only.** One listener, `127.0.0.1:8765`. No `0.0.0.0`, no proxy, no second port.
- **Every connection needs the token**, compared in constant time. Non-loopback `Host`
  headers and any browser `Origin` are rejected before the token is even looked at.
- **The token is never logged, printed or committed.** It is stored DPAPI-encrypted under
  `%LOCALAPPDATA%\DeskPanel`, readable only by your Windows account on this machine.
- **v1 is read-only.** No endpoint runs a command, starts a process or changes system state.
  The one thing that touches the machine is "Start at login", which only ever happens because
  you clicked it in the tray; nothing reachable from the phone can get to it.
- **The app has no `INTERNET` permission** and permits cleartext to `127.0.0.1` only.

---

## What it does not do

- **No per-GPU-core anything.** A GPU does not expose it: this card has 4608 cores and
  reports one graphics clock and three temperature sensors for the whole board. Per-engine
  utilisation is the real equivalent and is what the engines screen shows.
- **Real power and temperature ceilings are NVIDIA-only**, read from NVML. On other hardware
  the GPU dials scale to the highest reading seen since launch instead, and say so.
- **No Wi-Fi mode.** USB only in v1 — see "Later" in `PLAN.md`.
- **One GPU.** The discrete card. The integrated one is not reported.
