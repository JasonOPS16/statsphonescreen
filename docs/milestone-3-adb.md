# Milestone 3 — AdbWatcher

## Status: passed

The gate is "plug in phone → app opens and connects within 3 s; unplug/replug recovers on its
own". The agent half was verified first against real tooling (adb 1.0.41,
`Medium_Phone_API_37.0` emulator); the launch-and-connect half was closed once the app existed
in milestone 4.

Measured cold, with the app force-stopped and the tunnel removed beforehand:

```
ELAPSED agent-start -> app connected: 2637 ms
  Preparing emulator-5554
  emulator-5554 is ready
  Client connected
```

That 2637 ms includes starting the agent, locating adb, starting the adb server and opening
the device stream — none of which a real plug-in repeats, since the agent is already running.

| Behaviour | Verified |
|---|---|
| Prefers the adb already on the machine | `Using adb at C:\Users\jason\AppData\Local\Android\Sdk\platform-tools\adb.exe` |
| Tracks devices over the adb server socket | real frame `0015` + `emulator-5554\tdevice\n` |
| Applies the reverse tunnel | `host-17 tcp:8765 tcp:8765` on the device |
| Recovers from an adb server restart | after `adb kill-server`: reconnected, reapplied as `host-18` |
| Recovers from unplug/replug | device removed and re-added: re-prepared, fresh tunnel `host-15` |
| Waits for Android to finish booting | `emulator-5554 is still booting; waiting` |
| Reports a phone awaiting the USB prompt | unit-tested; the emulator never enters that state |
| Launches the app and connects within 3 s | 2637 ms from a cold start, including agent startup |

## Design notes

**Device tracking is a socket, not a child process.** The plan said "long-running
`adb track-devices`", and that CLI command does exist. The agent instead opens
`host:track-devices` on 127.0.0.1:5037 directly, because of what the plan asks for next:
reapplying the tunnel when another tool restarts the adb server. On a socket that event is
unmistakable — the connection drops. Through a child process's stdout it is a guess about why
output stopped. Verified by killing the server and watching the watcher reconnect and reissue
the tunnel.

**The machine's own adb is preferred over a downloaded one.** adb refuses to talk to a server
of a different version, and Android Studio or scrcpy will restart the server with their own
binary. Sharing the user's copy avoids that fight; the platform-tools download is only for a
machine with no Android tooling at all.

**Both ends of a reverse tunnel are checked.** `adb reverse --list` prints
`host-17 tcp:8765 tcp:8765`, and matching only one field would mistake another tool's tunnel
that happens to touch port 8765 for ours.

## What the gate caught

**`am start` exits 0 when it fails.** Launching a component that does not exist returns exit
code 0 with `Error type 3` on stdout. Trusting the exit code would have reported a successful
launch every time the app was missing, so the output is inspected too.

**A device reports `device` before Android has booted.** The first replug test failed with
`cmd: Can't find service: activity` — adbd was up but the activity manager was not. The
original code treated a failed launch as final, so on a cold boot the app would never have
started even though the phone was ready. The watcher now polls `sys.boot_completed` before
launching and retries the launch three times. A replugged phone is already booted and passes
the first check, so the normal path is unaffected.

**A device going away has to be forgotten.** The watcher tracks which serials it has prepared
so repeated frames are not acted on twice, but a serial that disappears must be dropped from
that set or a replug would be treated as already prepared and never get its tunnel back.
Confirmed by the removal/re-add cycle producing a new tunnel.
