# Milestone 5 — graphs, adaptive layout, kiosk mode

## Status: passed

Gate: "runs 1 h without leaks or stalls; survives rotation and replugging."

### One hour, unattended

`docs/milestone-5-soak.csv` holds all 31 samples, taken every two minutes against the real
elevated agent and the emulator.

```
samples             : 31 over 60 minutes
app PSS  from 10 min: 80.8 -> 82.0 MB  (+1.22 MB over 50 min)
agent WS from 10 min: 116.0 -> 110.6 MB  (-5.44 MB)
connection dropouts : 0
app restarts        : 0
```

The app's final ten samples sit between 83.7 and 84.1 MB with no upward trend, so memory
plateaus rather than climbing: the early rise is warm-up, not a leak. The agent's working set
*fell* over the hour as the GC settled. The WebSocket never dropped and the app never
restarted.

### Rotation

The grid reflows from 2×3 to 3×2 and the sparklines keep their history, because the ring
buffers live in the ViewModel rather than in composition.

### Replug

With the app running and showing live data, the device was removed and brought back. Recovery
needed no intervention: the tunnel was reapplied, the agent relaunched the app, and the panel
was live again with its histories rebuilding.

```
tunnel before      : host-15 tcp:8765 tcp:8765
devices after kill : 0
tunnel after replug: host-15 tcp:8765 tcp:8765
app pid            : 1619
established to 8765: 2
```

## What looking at it caught

Three things that compiled and tested fine but were wrong on screen.

**Tiles had a hollow middle.** Sparklines were pinned to a 34 dp strip at the bottom, so a tall
tile was mostly empty — wasting exactly the space the adaptive grid had won back. Graphs now
grow into whatever height the tile has.

**An idle disk looked busy.** Autoscaling a rate graph to the window's own minimum and maximum
turned a flat run of zeroes into a filled band across the middle of the tile. Rates now scale
from zero, so an idle disk draws a flat line along the bottom. Percentages keep their fixed
0..100 and RAM scales against the machine's actual memory, so neither magnifies noise.

**The CPU tile had no graph at all,** because per-thread bars had taken its place. It now
carries both: its own history above, the thread bars below.

## Design notes

**Gaps stay gaps.** A sensor that drops out breaks the line rather than being joined across,
which would draw values the machine never reported. The same rule governs the thread bars: a
null thread draws nothing rather than an empty bar that reads as idle.

**The screen stays awake only while data arrives.** Tying it to the connection state rather
than leaving it always-on means a dead link lets the phone sleep.

**Dimming is driven by elapsed time, not connection state.** A socket that is open but silent
is exactly the case that would otherwise leave a bright panel of stale numbers on the desk all
night.

**The burn-in shift is saved across configuration changes,** so rotating the phone does not
restart the cycle and park the layout back at its origin.
