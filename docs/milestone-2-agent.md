# Milestone 2 — sampler, protocol, server, token

## Status: passed

Gate: `websocat` streams snapshots; bad token and browser Origin rejected. Verified with
`tools/wscheck` instead of websocat, which reads the token from the DPAPI config rather than
taking it on a command line where it would land in shell history.

```
ok    no token             401 Unauthorized
ok    wrong token          401 Unauthorized
ok    browser Origin       403 Forbidden
ok    non-loopback Host    403 Forbidden
ok    valid token          connected
ALL CHECKS PASSED
```

Elevated, with PawnIO installed, every field is live:

```json
{"t":1795920624,
 "cpu":{"load":6.70,"perCore":[...20 values...],"tempC":72,"clockMHz":4830.46,"powerW":18.35},
 "gpu":{"state":"active","load":0,"tempC":56,"vramUsedMB":242,"powerW":3.35,"clockMHz":210},
 "ram":{"usedMB":13264},
 "disks":[{"name":"C:","readBps":223812.33,"writeBps":70134.74,"usedPct":66.87},
          {"name":"D:","readBps":0,"writeBps":0,"usedPct":66.94}],
 "net":{"downBps":530.10,"upBps":441.75},"type":"snap"}
```

The agent log shows a clean lifecycle — `Client connected`, `Client gone`, `101` — with no
stalled connection.

## What the gate caught

**The server never read from the socket.** It only ever wrote, so a client close frame was
never received and the closing handshake never completed; the connection sat open until the
socket broke. This surfaced as `wscheck` hanging on exit, not as a failing test, and it would
have appeared in milestone 5 as a stalled connection on every unplug. A drain loop now runs
alongside the sender, answers the close frame and cancels the send loop. Nothing it reads is
ever acted on — v1 has no client-to-agent messages.

**`clockMHz` was an arbitrary core.** The first version published `P-Core #1`, which reported
4830, 1408 and 4931 MHz on three consecutive idle ticks — not boost behaviour, just the
scheduler moving work off that particular core. The published figure is now the fastest core:
the mean is dragged down by parked E-cores and understates the chip, while the maximum answers
what a desk panel is actually asking.

## Design notes

**Disks need two sources.** The protocol reports drive letters because that is what the user
recognises, but throughput belongs to the physical disk. Letters and capacity come from
`DriveInfo`, which needs no elevation; read and write rates come from the LibreHardwareMonitor
storage device behind that letter, located through `MSFT_Partition`. The mapping was written
without ever seeing this machine's storage identifiers and was confirmed correct at the gate.
When either half is unavailable the rates are null and the usage figures still work.

**Back-pressure drops, never buffers.** Each subscriber holds a one-slot channel with
`BoundedChannelFullMode.DropOldest`, so a phone that cannot keep up loses intermediate
snapshots rather than making the agent accumulate them. Telemetry is only interesting while it
is current.

**The guard takes header values, not an `HttpContext`.** These are the rules standing between
the machine's telemetry and everything else on the PC and the phone, so they are tested
directly rather than through a web host. Origin is checked before the token, so a browser
cannot tell a missing token from a wrong one.

## Tests

64, including the agent's real serialized output validated against
`shared/snapshot.schema.json`, so a renamed or dropped field fails in the build rather than on
the phone. Also pinned: a parked GPU emits nulls and never zeroes; `cpu.powerW` of 0 is
rejected by the contract; a slow subscriber receives the newest snapshot rather than a backlog.
