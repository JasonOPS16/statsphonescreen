# Milestone 3 — AdbWatcher

## Status: agent side verified; gate not yet closed

The gate is "plug in phone → app opens and connects within 3 s; unplug/replug recovers on its
own". The app does not exist until milestone 4, so the launch-and-connect half cannot pass yet.
Everything that does not depend on the app is verified against real tooling (adb 1.0.41,
`Medium_Phone_API_37.0` emulator), and the launch call itself is exercised — it fails with
`Activity class dev.deskpanel.app/.MainActivity does not exist`, which is the correct error for
an app that has not been built.

| Behaviour | Verified |
|---|---|
| Prefers the adb already on the machine | `Using adb at C:\Users\jason\AppData\Local\Android\Sdk\platform-tools\adb.exe` |
| Tracks devices over the adb server socket | real frame `0015` + `emulator-5554\tdevice\n` |
| Applies the reverse tunnel | `host-17 tcp:8765 tcp:8765` on the device |
| Recovers from an adb server restart | after `adb kill-server`: reconnected, reapplied as `host-18` |
| Recovers from unplug/replug | device removed and re-added: re-prepared, fresh tunnel `host-15` |
| Waits for Android to finish booting | `emulator-5554 is still booting; waiting` |
| Reports a phone awaiting the USB prompt | unit-tested; the emulator never enters that state |
| Launches the app and connects within 3 s | **blocked on milestone 4** |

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
