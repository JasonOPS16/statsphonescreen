# DeskPanel protocol v1

The contract between the Windows agent and the Android app. Change this file and
`snapshot.schema.json` before changing either side.

## Transport

WebSocket over USB. `adb reverse tcp:8765 tcp:8765` makes the phone's `localhost:8765` reach the
agent's `127.0.0.1:8765`, so the app always dials a loopback address and never learns the PC's
real address. The transport is deliberately separable: a Wi-Fi listener can be added later
without touching anything in this document except the address the app dials.

- Endpoint: `ws://127.0.0.1:8765/ws`
- The agent binds `127.0.0.1` only. No `0.0.0.0`, no second listener, no proxy.
- `/ws` is the only route. Everything else returns 404.

## Authentication

Every connection carries a bearer token:

```
Authorization: Bearer <token>
```

The token is 256 bits of cryptographic randomness, generated on the agent's first run and
base64url-encoded. The agent hands it to the app when it launches it over adb, so the user never
types it. It is compared in constant time.

**Why a token when the transport is USB-only.** Browsers do not apply CORS to WebSocket
connections, so without a token any web page open on the PC could connect to
`ws://127.0.0.1:8765` and read the machine's telemetry. Any app on the phone can reach the
reverse tunnel too. The token closes both.

The agent rejects a connection before the WebSocket handshake when:

| Condition | Response |
|---|---|
| No `Authorization` header, or not `Bearer` | `401` |
| Token does not match | `401` |
| `Host` is not `127.0.0.1[:port]` or `localhost[:port]` | `403` |
| Any `Origin` header is present | `403` |
| Path is not `/ws` | `404` |

The `Origin` rule is deliberately absolute: a legitimate client is a native app and never sends
`Origin`, while every browser does. It is a second layer behind the token, not the primary one.

A rejected handshake gets an HTTP status, not a WebSocket close frame, so the app can tell
"wrong token" (`401`, fatal — stop retrying, show a message) from "connection refused"
(agent not running, keep retrying).

## Messages

Text frames, UTF-8 JSON, one message per frame. The agent only sends; the app sends nothing.
Unknown fields must be ignored by both sides so v1.x can add fields without breaking anyone.

### `hello` — once, immediately after the handshake

```json
{
  "type": "hello",
  "v": 1,
  "host": "JASONS-LAPTOP",
  "cpu": { "name": "13th Gen Intel Core i7-13800H", "cores": 14, "threads": 20 },
  "gpu": { "name": "NVIDIA GeForce RTX 4070 Laptop GPU", "vramTotalMB": 8188 },
  "ramTotalMB": 15641,
  "disks": ["C:"]
}
```

`v` is the protocol major version. The app refuses a `v` it does not implement and shows a
"update one side" state rather than guessing at the payload.

### `snap` — every second thereafter

```json
{
  "type": "snap",
  "t": 1764380000,
  "cpu":  { "load": 23.4, "perCore": [12.0, 48.1],
            "cores": [ { "name": "P-Core #1", "load": 62.5, "clockMHz": 4800, "tempC": 78 } ],
            "tempC": 61, "clockMHz": 3900, "powerW": 28 },
  "gpu":  { "state": "active", "load": 41, "tempC": 58, "vramUsedMB": 2100, "powerW": 45,
            "clockMHz": 1800, "powerLimitW": 95, "tempLimitC": 97,
            "hotSpotTempC": 71, "memoryJunctionTempC": 76,
            "engines": [ { "name": "3D", "group": "3d", "load": 64 },
                         { "name": "Copy #1", "group": "copy", "load": 9 } ] },
  "ram":  { "usedMB": 14200 },
  "disks": [ { "name": "C:", "readBps": 0, "writeBps": 120000, "usedPct": 71 } ],
  "net":  { "downBps": 840000, "upBps": 52000 }
}
```

`t` is Unix seconds, UTC.

`gpu.state` is `"active"` or `"asleep"`. An asleep GPU reports `null` for every other GPU field;
it must not report zeroes, which would be indistinguishable from a GPU that is awake and idle.

### GPU limits

`gpu.powerLimitW` and `gpu.tempLimitC` are *limits*, not measurements: the power ceiling the
driver is currently enforcing, and the temperature at which it says the card begins to
throttle. They exist so a client can scale a gauge against something the hardware actually
reported rather than against a plausible-looking constant.

Both are `null` unless the driver reports them, and there is deliberately no fallback value.
A client that wants a gauge anyway must derive its own scale from readings it has seen and
say so in the interface; it must not substitute a typical figure for the card, because a
ceiling nobody measured is indistinguishable on screen from one that was.

`powerLimitW` is sent per snapshot rather than in `hello` because it moves: a laptop shifts
power budget between CPU and GPU while running, so the enforced ceiling is live state.

`tempLimitC` is the throttling point, not the temperature the cooling system aims for. Those
differ widely — a card that targets 84 °C may not throttle until 97 °C — so a client must not
present this as the expected operating temperature.

### GPU engines

`gpu.engines` is per-engine utilisation: not how busy the card is, which `gpu.load` already
says, but what it is busy doing. A video call lights up the video encode engine while 3D sits
idle; a game pins 3D; a transfer into VRAM shows on the copy engines.

There is deliberately no per-core equivalent of `cpu.cores` here, and there never will be. A
GPU exposes nothing per core: an RTX 4070 Laptop has 4608 of them across 36 SMs, and reports
one graphics clock, one memory clock and three temperature sensors for the whole board.
Per-SM activity exists only in profiling tooling, which needs a CUDA context and adds
overhead. Engines are the real division of the hardware, so engines are what this reports.

Every engine the card reports is sent, in the card's own order and unfiltered. Which ones are
worth showing is a presentation decision: a card reports engines that are permanently idle on
a desktop machine, and a client is free to leave those out, but the agent does not decide
that on its behalf.

`group` is what a client collapses by. A card reports several engines of the same kind — six
copy engines on this one, two security engines — and `name` numbers them (`"Copy #1"`) while
`group` stays the same for all of them (`"copy"`). Grouping by this field rather than by
parsing names means a client does not break when a card numbers its engines differently.

`hotSpotTempC` and `memoryJunctionTempC` are the other two temperature sensors on the board.
Both normally read above `tempC`, and on a laptop the memory junction is usually the hottest.

### Cores

`cpu.perCore` is load per *logical processor* — twenty entries on a 14-core i7-13800H, because
the P-cores are hyper-threaded. `cpu.cores` is one entry per *physical core*, fourteen on the
same chip, carrying that core's load, clock and temperature.

`cores[].load` is the mean of the core's threads. A hyper-threaded core reports two logical
processors, and averaging them keeps the per-core figures summing to the package load the way
`cpu.load` does; taking the higher thread instead would make a half-busy core read as a full
one. A core with a single thread, like an E-core, reports that thread's figure unchanged.

**There is deliberately no per-core power.** This hardware exposes power only for the whole
package (`CPU Package`, `CPU Cores`, `CPU Memory`, `CPU Platform`); nothing reports what an
individual core is drawing. Dividing the package figure by core count would produce a number
that looks measured and is not, so the protocol omits it and the app shows package power
instead. `cpu.powerW` remains the only power reading.

`cores` may be empty: per-core clocks and temperatures come from the MSR driver, so a machine
without it reports an empty array rather than fabricated entries.

## Nullability

**Any measurement may be `null`,** and both sides must handle it. A field is `null` when the
sensor does not exist on this machine, when the driver needed to read it is unavailable, or when
a rate has no previous sample to difference against yet. The app renders `null` as `—`, never as
`0`.

This is not theoretical. On the development host, CPU temperature, clock and package power are
all unavailable unless the PawnIO driver is installed, and package power in particular reports a
plausible `0 W` rather than failing — the agent is responsible for turning that into `null`
rather than passing it on. See `docs/milestone-1-sensors.md`.

Structural fields are never null: `type`, `v`, `t`, `host`, `gpu.state`, and the `disks` array
(which may be empty).

## Rates

`readBps`, `writeBps`, `downBps` and `upBps` are bytes per second, computed from the difference
between consecutive byte counters divided by the real elapsed time between them, not by the
nominal 1 s interval. The first sample after connecting has nothing to difference against and
reports `null`. Counter wraparound yields `null` for that tick rather than a negative or absurd
rate.

Network counters come from `NetworkInterface`, not from LibreHardwareMonitor, whose list is
dominated by filter-driver pseudo-interfaces (36 of them on the development host). Only
interfaces that are up, non-loopback and non-tunnel are summed.

## Delivery

The agent samples on its own clock and fans the latest snapshot out to each client through a
bounded queue. **A client that cannot keep up loses snapshots rather than causing the agent to
buffer them.** Telemetry is only interesting while it is current; a slow phone should see a
recent value, not a backlog of stale ones.

## Lifecycle

1. Phone is plugged in; the agent's `adb track-devices` sees it.
2. Agent runs `adb -s <serial> reverse tcp:8765 tcp:8765`.
3. Agent launches the app with the token as an intent extra.
4. App connects, receives `hello`, then a `snap` every second.
5. Unplug tears down the tunnel; the app shows "Disconnected" and retries with backoff
   (0.5 s, doubling, capped at 3 s). Replug repeats from 1.

## Versioning

- Additive changes — a new optional field, a new nullable measurement — keep `v` at 1. Both
  sides ignore what they do not recognise.
- Removing or re-typing a field, or changing a unit, increments `v`. The app refuses a major
  version it does not implement.

Units are part of the contract and never change silently: `tempC` is Celsius, `powerW` watts,
`clockMHz` megahertz, `*MB` mebibytes, `*Bps` bytes per second, `load`/`usedPct` percent 0–100.

## Not in v1

No endpoint runs a command, launches a process or changes system state. v1 is read-only, and the
app sends no messages at all. Buttons and shortcuts are v2 and will need their own confirm step
and allowlist.
