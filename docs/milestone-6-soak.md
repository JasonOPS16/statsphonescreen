# Milestone 6 — unattended run during real use

36 minutes across a gaming session, sampled every 10 seconds. Raw data in
[`milestone-6-soak.csv`](milestone-6-soak.csv); the agent's own readings were cross-checked
against `nvidia-smi`, an independent source for the same sensors.

The agent under test was the one Windows started by itself at logon — the single-file
published build, launched by the Scheduled Task, not run by hand.

## It stayed up

226 samples, no gaps, one process id throughout. The agent did not crash, restart or
stop responding while the GPU was saturated.

## Cost

| | while gaming (GPU ≥ 50%) | while idle (GPU < 5%) |
|---|---|---|
| CPU, % of one core | 6.16 | 5.62 |
| CPU, % of the machine (20 logical) | 0.308 | 0.281 |

Load barely moves the cost: sampling fourteen cores and a GPU once a second is the same work
whether or not the machine is busy.

Memory is the number that needed correcting. Working set ranged
13.8–92.4 MB while private bytes sat at
200.4–208.6 MB. Windows trimmed the agent's resident
set to 13.8 MB under the memory pressure of a game, which is the honest
answer to "how much RAM does this cost": most of the ~200 MB is pageable and gets handed back
the moment something else wants it.

## Leak check: inconclusive, leaning no

Private bytes by ten-minute block: 202.0 → 203.9 → 205.6 → 206.6 MB. Monotonic, +4.6 MB over
36 minutes, but decelerating, which is what a settling GC heap looks like rather than a leak.
Handles (756–824) and threads
(20–26) both fluctuated without trending,
and a handle or thread leak is usually the first thing to show.

36 minutes is too short to call it. A multi-hour run would settle it.

## The GPU numbers the dials are drawn from

| | peak |
|---|---|
| Utilisation | 100% |
| Temperature | 81 °C (throttles at 97) |
| Power | 80.6 W (enforced cap 110–115) |
| Clock | 2460 MHz |
| VRAM | 3559 MB |

Both scaled dials behaved as intended under real load: temperature reached 84% of its ring
and power 71% of its. Neither pegged, neither sat invisibly near zero — which is what the
whole argument about ceilings was about.

The enforced power limit moved between 110 W and 115 W during the session, so the power
dial's ceiling drifts by about 4% as the firmware shifts budget around. Worth knowing; not
worth hiding behind a constant.

## Agreement with nvidia-smi

Sampled at the same moment, at idle:

| | agent | nvidia-smi |
|---|---|---|
| Temperature | 39 °C | 39.61 °C |
| Power | 2.06 W | 1.91 W |
| Clock | 210 MHz | 210 MHz |
| Enforced limit | 115 W | 115.00 W |

## Not verified

The engines screen was never captured under load — the phone was left on the dashboard
during the session and the two-minute sparkline window had emptied by the time it was
checked. The screen's populated and expandable states are verified at idle
([`gpu-engines.png`](images/gpu-engines.png)); a row actually lighting up is not.
