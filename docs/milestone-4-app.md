# Milestone 4 — Android app

## Status: passed on the emulator; one check left for you

Gate: "live numbers on the phone match Task Manager." The whole chain runs — the agent
launches the app over adb, the app dials the reverse tunnel, and tiles update every second.

![The panel running on the emulator](images/milestone-4-panel.png)

Against Windows' own counters, with the agent unelevated:

| | Agent | Windows |
|---|---|---|
| RAM in use | 13430 MB | 13509 MB (sampled ~1 s later) |
| RAM total | 16020 MB | 16020 MB |

CPU temperature, clock and power show `—` in that screenshot, and disk read/write show `—`,
because the agent was running unelevated. That is the correct rendering: nothing is invented,
and nothing reads as zero. The elevated comparison against Task Manager under load is the one
part still to confirm by eye.

## Design notes

**No `INTERNET` permission.** Loopback does not require one, and the reverse tunnel is the only
path the app ever uses, so the app genuinely cannot reach the network. This is a property worth
keeping: the panel reads the machine's telemetry and has nowhere to send it.

**Nulls are an em dash everywhere.** A CPU with no MSR driver shows dashes for temperature,
clock and power while load, RAM, GPU and network keep working. A parked GPU shows `asleep`
rather than a row of zeroes. A thread with no reading draws no bar rather than an empty one,
so a missing sensor is visibly absent rather than silently idle.

**The token lives in DataStore as well as the intent.** The agent passes it as an intent extra
so the user never types it, but storing it means opening the app from the launcher still
connects, and a replug does not depend on the agent winning a race to relaunch the activity.

**`singleTask` plus `onNewIntent`.** The agent relaunches the activity with a fresh token after
a replug; with `singleTask` that arrives at the existing instance, so the token has to be
picked up there rather than only in `onCreate`.

**Backoff resets on `hello`, not on socket open.** A successful `hello` is the only proof the
token was accepted. A 401 sets `AuthFailed` and stops retrying altogether, because nothing
about waiting makes a wrong token right.

## Toolchain findings

**AGP 9 has built-in Kotlin support** and fails hard if `org.jetbrains.kotlin.android` is also
applied (`AgpWithBuiltInKotlinAppliedCheck`, surfacing as "Failed to apply plugin ... >
java.lang.Throwable (no error message)"). That plugin is deliberately absent from
`app/build.gradle.kts`.

**Compose 1.13 requires `compileSdk 37.1`**, and the only platform installed is 37.0, so all
six Compose artifacts failed the AAR metadata check. The Compose BOM is pinned to `2026.09.00`
(Compose 1.12.1), the newest that compiles against 37.0. `compileSdk` is 37 with `targetSdk` 35
as the plan specifies; `targetSdk` needs no platform of its own, so no extra download.

**Gradle was not installed.** The wrapper was generated from a downloaded Gradle 9.9.3 in a
scratch directory and copied in, because running `gradle wrapper` inside the project
configures the app module and hit the AGP/Kotlin conflict above before it could write anything.

## Tests

7 Android tests over the 120-sample ring buffer: wraparound order, that it never grows past
its capacity over a thousand writes, and that gaps are kept rather than closed over — a sensor
dropping out is part of the history and a graph should show it as a gap.

## Deliberately left for milestone 5

Sparklines, the adaptive 3×2 / 2×3 grid, immersive full-screen, the dim-after-idle behaviour
and the burn-in shift. The current layout is a plain column and leaves dead space at the
bottom in portrait.
