# DeskPanel — Plan

Turn an Android phone into a USB-connected desk panel showing live PC stats from a Windows laptop
(Razer Blade 15 2023: i7-13800H, RTX 4070 Laptop GPU).

## Scope

**v1:** live CPU / GPU / RAM / disk / network / temperatures, shown full-screen on an Android phone over USB.

**Not v1:** buttons/commands, Wi-Fi, non-Windows hosts, Claude Code panel. Keep the design open for them.

## Architecture

```
Windows (Blade)                                         Android phone
┌───────────────────────────────────┐                  ┌────────────────────────────┐
│ DeskPanel.Agent (.NET 10, tray)   │                  │ DeskPanel app (Kotlin)     │
│  SensorSampler ──1 Hz──► Hub      │                  │  WsClient (OkHttp)         │
│  Hub ──► /ws (Kestrel, 127.0.0.1) │◄── adb reverse ──│  ws://127.0.0.1:8765/ws    │
│  AdbWatcher: track-devices,       │      (USB)       │  MetricsViewModel + history│
│   reverse, launch app + token     │                  │  Compose dashboard         │
│  Tray: status, autostart, quit    │                  │                            │
└───────────────────────────────────┘                  └────────────────────────────┘
```

WebSocket is the protocol; USB is the transport. `adb reverse` makes the phone's `localhost:8765` reach the
agent's `127.0.0.1:8765`. The transport is isolated so a Wi-Fi listener can be added later without touching the rest.

### Connect flow

1. Phone plugged in → agent's `adb track-devices` sees it.
2. Agent runs `adb -s <serial> reverse tcp:8765 tcp:8765`.
3. Agent runs `adb -s <serial> shell am start -n <pkg>/.MainActivity --es token <token>` (opens app, hands over token).
4. App connects to `ws://127.0.0.1:8765/ws` with `Authorization: Bearer <token>`; agent sends `hello`, then `snap` every 1 s.
5. Unplug → app shows "Disconnected" and retries; replug repeats 1–4.

## Protocol (`shared/protocol.md` + `shared/snapshot.schema.json`)

```jsonc
// first message after connect
{ "type": "hello", "v": 1, "host": "JASON-BLADE",
  "cpu": { "name": "i7-13800H", "cores": 14, "threads": 20 },
  "gpu": { "name": "RTX 4070 Laptop", "vramTotalMB": 8188 },
  "ramTotalMB": 32768, "disks": ["C:"] }

// every second
{ "type": "snap", "t": 1764380000,
  "cpu":  { "load": 23.4, "perCore": [], "tempC": 61, "clockMHz": 3900, "powerW": 28 },
  "gpu":  { "state": "active", "load": 41, "tempC": 58, "vramUsedMB": 2100, "powerW": 45, "clockMHz": 1800 },
  "ram":  { "usedMB": 14200 },
  "disks":[{ "name": "C:", "readBps": 0, "writeBps": 120000, "usedPct": 71 }],
  "net":  { "downBps": 840000, "upBps": 52000 } }
```

- Any field may be `null` when a sensor is unavailable; the app shows "—".
- `gpu.state`: `"active"` | `"asleep"`.
- `v` = protocol version; the app refuses a different major version.

## Agent (C#, `net10.0-windows`)

| Component | Responsibility |
|---|---|
| `SensorSampler` (BackgroundService) | LibreHardwareMonitorLib at 1 Hz: CPU, GPU, RAM, storage. Network rates from `NetworkInterface` byte-counter deltas. Map sensors by type/role, not hard-coded names (names vary by laptop). |
| `SnapshotHub` | Holds latest snapshot; fans out to clients via `Channel` (bounded, drop slow clients rather than buffer). |
| `WsServer` (Kestrel minimal API) | Binds `127.0.0.1:8765` only. Only `/ws`. Validates Host header (127.0.0.1/localhost), rejects any browser `Origin`, constant-time token compare (`CryptographicOperations.FixedTimeEquals`). |
| `AdbWatcher` | Locate adb (PATH first, else download Google platform-tools on first run). Long-running `adb track-devices`; reapply `reverse` when the adb server restarts (Android Studio / scrcpy may restart it with another version). |
| `TokenStore` | 256-bit random token on first run, stored in `%APPDATA%\DeskPanel\config.json`, DPAPI-protected. Tray → "Reset token". |
| `Tray` (WinForms NotifyIcon) | Status (No phone / Connected / Error), Start at login, Open log, Quit. |
| Autostart | Task Scheduler task at logon with "run with highest privileges" (admin for CPU temps, no UAC prompt each boot). |
| Logging | Rolling file in `%LOCALAPPDATA%\DeskPanel\logs`. Never log the token. |

**Why a token on USB-only:** browsers don't apply CORS to WebSockets, so any web page on the PC could otherwise
connect to `ws://127.0.0.1:8765`; and any app on the phone can reach the reverse tunnel. Token blocks both; the
Origin check is a second layer against the browser case.

## Android app (Kotlin, Jetpack Compose)

- minSdk 26, targetSdk 35. OkHttp WebSocket, kotlinx.serialization, DataStore for the token.
- `WsClient` → `StateFlow<ConnState>` (`Waiting`, `Connecting`, `Live`, `AuthFailed`); backoff 0.5 s → 3 s cap.
- `MetricsViewModel`: 120-sample ring buffer per metric; survives rotation.
- UI: adaptive grid (3×2 landscape, 2×3 portrait). Each tile: big value, secondary line (temp/clock/power),
  sparkline drawn with Compose Canvas. CPU tile expands to per-core bars. Dark theme, true-black backgrounds (OLED).
- Kiosk: immersive full-screen, `FLAG_KEEP_SCREEN_ON` while connected, dim after X minutes with no data,
  1–2 px layout shift every few minutes (OLED burn-in).
- Empty state: how to enable USB debugging + "Waiting for PC".

## Repo layout

```
deskpanel/
  agent/DeskPanel.Agent/        Program.cs, Sensors/, Server/, Adb/, Tray/, Config/
  agent/DeskPanel.Agent.Tests/  protocol serialization, token check, adb output parsing
  android/                      settings.gradle.kts, app/src/main/java/.../{net,model,ui}
  shared/                       protocol.md, snapshot.schema.json, sample-snapshots/
  tools/fake-agent/             small server replaying sample snapshots (UI work without the real agent)
  .github/workflows/            build agent exe + debug APK on push
  README.md
```

## Milestones

| # | Deliverable | Done when |
|---|---|---|
| 1 | `--dump` console mode listing every sensor LibreHardwareMonitor sees | Run on the Blade (admin terminal); CPU temp, 4070 load/temp/VRAM and power readings confirmed |
| 2 | Sampler + protocol + WS server + token + tests | `websocat -H "Authorization: Bearer …" ws://127.0.0.1:8765/ws` streams snapshots; bad token / browser Origin rejected |
| 3 | AdbWatcher: reverse + launch app with token | Plug in phone → app opens and connects within 3 s; unplug/replug recovers on its own |
| 4 | Android app: client, ViewModel, basic tiles | Live numbers on the phone match Task Manager |
| 5 | Graphs, adaptive layout, reconnect states, kiosk mode, burn-in shift | Runs 1 h without leaks or stalls; survives rotation and replugging |
| 6 | Tray, autostart task, single-file publish, CI, README | Fresh-machine install in under 5 minutes following the README |

`tools/fake-agent` lets milestones 4–5 proceed before 1–3 are done. The Android emulator supports `adb reverse` too.

## Risks

- **Optimus GPU sleep:** the 4070 powers down when idle; polling it via NVAPI can wake it and drain battery.
  Detect the power state first and report `"asleep"` without querying. Verify in milestone 1.
- **CPU temps need admin:** LibreHardwareMonitor loads a kernel driver; some antivirus tools flag it.
  Fallback: run without admin (no CPU temp/power, everything else works).
- **adb authorization:** first-time "Allow USB debugging" prompt; some phones revoke it after 7 days unless
  Developer options → "Disable adb authorization timeout" is on. Document in README.
- **Charging 24/7:** recommend the phone's charge limit (e.g. 80%).
- **adb version fights:** other tools restart the adb server; AdbWatcher reapplies `reverse` on restart.

## Later (v2+)

Shortcut/media buttons (confirm step + allowlist for anything that runs commands), Wi-Fi mode (TLS with
pinned self-signed cert + QR pairing with token and fingerprint, firewall rule for Private networks only,
mDNS discovery), Claude Code panel, layout editor.
