# Milestone 1 — what this machine's sensors actually report

Findings from `dotnet run --project agent/DeskPanel.Agent -- --dump` on the host
(`JASONS-LAPTOP`, Razer Blade 15 2023, i7-13800H, RTX 4070 Laptop, Windows 11 26300).
These drive the sampler design in milestone 2.

## Status: passed

Gate met on real hardware after `winget install namazso.PawnIO`, elevated:

```
cpu.load         OK       15.22 %
cpu.tempC        OK       88 °C        from CPU Package
cpu.clockMHz     OK       3723.775 MHz  from P-Core #1
cpu.powerW       OK       37.213 W      from CPU Package
gpu.load         OK       0 %           from GPU Core
gpu.tempC        OK       61 °C        from GPU Core
gpu.vramUsedMB   OK       242 MB        from GPU Memory Used
gpu.vramTotalMB  OK       8188 MB       from GPU Memory Total
gpu.powerW       OK       3.779 W       from GPU Package
gpu.clockMHz     OK       210 MHz       from GPU Core
ram.usedMB       OK       13.492 GB     from Total Memory
disks            OK       2 storage device(s)
```

Installing PawnIO was the whole fix; no Memory Integrity change was needed.

## Confirmed readings

| Protocol field | Source sensor | Device | Needs admin |
|---|---|---|---|
| `cpu.load` | `CPU Total` (Load) | 13th Gen Intel Core i7-13800H | no |
| `cpu.perCore` | `CPU Core #n Thread #n` (Load) | same | no |
| `cpu.tempC` | `CPU Package` (Temperature) | same | admin **+ PawnIO** |
| `cpu.clockMHz` | `P-Core #1..6`, `E-Core #1..8` (Clock) | same | admin **+ PawnIO** |
| `cpu.powerW` | `CPU Package` (Power) | same | admin **+ PawnIO** |
| `gpu.load` | `GPU Core` (Load) | RTX 4070 Laptop | no |
| `gpu.tempC` | `GPU Core` (Temperature) | same | no |
| `gpu.vramUsedMB` | `GPU Memory Used` (SmallData) | same | no |
| `gpu.vramTotalMB` | `GPU Memory Total` (SmallData) → 8188 MB | same | no |
| `gpu.powerW` | `GPU Package` (Power) | same | no |
| `gpu.clockMHz` | `GPU Core` (Clock) | same | no |
| `ram.usedMB` | `Memory Used` (Data) | **Total Memory** | no |
| `disks[]` | 2 devices, elevated only | — | **yes** |
| `net` | not from LHM — `NetworkInterface` byte counters | — | no |

## Things that bite

**CPU package power reads `0 W`, not null, when the driver is missing.** Temperature and clock
null out honestly; power reports a plausible zero. The sampler must treat CPU power as
unavailable whenever the on-die sensors are unavailable rather than publishing `0`, or the phone
will show a confident, wrong number.

**LHM sensor identifiers are not unique.** On the 4070, `GPU Bus` and `GPU Memory` both
report the identifier `/gpu-nvidia/0/load/3`. Identifiers cannot be used as map keys;
select on `(HardwareType, SensorType)` plus a role hint, as `SensorMap` does.

**`HardwareType.Memory` covers two devices.** `Total Memory` is physical RAM; `Virtual Memory`
includes the page file and reported 22.7 GB used on a 16 GB machine. The protocol means the
physical one, so the device has to be chosen before the sensor on it. This was a live bug in
the first version of the mapping.

**No `Storage` device appears without elevation.** Elevated, 2 devices show up. Per-disk
`usedPct` can come from `DriveInfo` without elevation if a non-admin fallback is wanted;
read/write throughput cannot.

**36 `Network` devices, nearly all junk.** The list is dominated by filter-driver
pseudo-interfaces (`Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000`,
`Ethernet-QoS Packet Scheduler-0000`, `Local Area Connection* 3-Native WiFi Filter Driver-0000`).
The plan's choice of `NetworkInterface` byte-counter deltas over LHM's NIC list is the right
one; filter interfaces must never reach the protocol.

**This machine has 16 GB of RAM, not 32 GB.** `Total Memory` reports ~15.64 GB
(13.2 used + 2.4 available). `PLAN.md`'s `"ramTotalMB": 32768` was an illustrative value;
`ramTotalMB` must be read, never assumed.

## On-die CPU sensors need PawnIO, not just elevation

Running elevated made the disks appear but left `cpu.tempC` and `cpu.clockMHz` null and
`cpu.powerW` at 0 W. Elevation was not the missing piece.

LibreHardwareMonitorLib 0.9.6 no longer uses WinRing0. Its embedded resources are PawnIO
modules — `LibreHardwareMonitor.Resources.PawnIo.IntelMSR.bin` is the one that reads this CPU
— and the PawnIO driver is installed separately rather than shipped with the library. It is
absent here: no `PawnIO` service, no `PawnIO.sys`, nothing in the uninstall registry.

This matters because the host has **Memory Integrity (HVCI) enabled** along with the vulnerable
driver blocklist, which is what blocks the old WinRing0 that most monitoring tools still carry.
PawnIO is signed and HVCI-compatible, so the fix is to install it rather than to weaken the
machine:

```
winget install namazso.PawnIO
```

`KernelDriver.DiagnoseMissingCpuSensors` now reports this in the dump header, so a null CPU
temperature names its own cause instead of sending the reader back to check elevation.

If PawnIO is ever unavailable, the driver-free fallbacks are the PDH counters
`\Processor Information(_Total)\% Processor Performance` (× base MHz, for clock) and
`\Thermal Zone Information(*)\Temperature` (Kelvin, for an approximate temperature).
Package power has no driver-free equivalent and would stay null.

## The Optimus risk, as measured

The plan assumed the discrete GPU's power state could be read first and the poll skipped.
**That approach does not work on this machine**, and the premise it rests on did not hold either.

What was tried and rejected:

- `DEVPKEY_Device_PowerState` via `SetupDiGetDeviceProperty` on the display class: the
  property exists but holds a capability bitfield, identical for the Iris Xe and the 4070.
  Not a live state.
- `SetupDiGetDevicePropertyKeys` over both adapters: no `DEVPROP_TYPE_BINARY` property at
  all, so no `CM_POWER_DATA` to decode.
- `CM_Get_DevNode_Registry_Property(CM_DRP_DEVICE_POWER_DATA)` via cfgmgr32: returns
  `CR_NO_SUCH_VALUE` (37) for both adapters.

What is actually true: the 4070 does not park on this machine. Left completely alone for four
minutes it stayed at **pstate P8, ~3.6 W, ~59 °C** and answered the next query in **67 ms**:

```
baseline  21:17:45   P8, 59.41 °C, 3.54 W
sleeping 240s with no GPU access...
after idle 21:21:45  P8, 59.21 °C, 3.67 W     first-query latency: 67 ms
```

A parked GPU would have shown a cold first query (hundreds of ms to seconds while the driver
resumes it) and a falling temperature. Neither happened. Full load, temperature, VRAM, power and
clock readings come back **without elevation**, immediately.

So the premise behind the risk — that a 1 Hz poll would be waking a sleeping GPU and draining the
battery — does not hold here: the GPU is already awake at idle, and our poll is not what keeps it
there. The ~3.6 W floor is the cost of the dGPU being resident, not the cost of monitoring it.
Worth re-measuring on battery, where Optimus is more aggressive.

The design changed accordingly: rather than gate the poll on a power state that cannot be read,
`SensorMap.LooksAsleep` infers the state from the readings — an adapter reporting no load, no
temperature and no power is published as `"asleep"` instead of a row of zeroes, which would be
indistinguishable from a genuinely idle GPU. This still needs verifying against a 4070 that has
actually parked; four minutes of idle on AC never produced that state, so the branch is currently
untested against real hardware.
