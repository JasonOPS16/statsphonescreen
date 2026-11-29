package dev.deskpanel.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.deskpanel.app.model.Hello
import dev.deskpanel.app.model.Snap
import kotlin.math.ceil
import kotlin.math.sqrt

private val HeaderLabel = Color(0xFF8A8A8A)
private val HeaderValue = Color(0xFFF2F2F2)

/**
 * Every core as its own rev counter.
 *
 * Reached by tapping the CPU tile, and left by tapping anywhere. The dial scale is shared
 * across all cores so they can be compared at a glance, and it is driven by the fastest clock
 * seen this session rather than a hard-coded turbo figure, which would be wrong on any other
 * machine.
 */
@Composable
fun CpuScreen(
    hello: Hello,
    snap: Snap,
    peakClockMHz: Double,
    coreClocks: Map<String, Double?>,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .background(Background)
            .clickable(onClick = onBack)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Header(hello, snap, peakClockMHz)

        if (snap.cpu.cores.isEmpty()) {
            Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Text(
                    "This machine does not report per-core clocks.\n" +
                        "On Windows that needs the PawnIO driver and an elevated agent.",
                    color = HeaderLabel,
                    fontSize = 14.sp,
                )
            }
            return@Column
        }

        BoxWithConstraints(modifier = Modifier.fillMaxSize()) {
            // Roughly square dials: pick the column count that comes closest, given how much
            // wider than tall the screen is.
            val aspect = maxWidth / maxHeight
            val count = snap.cpu.cores.size
            val columns = ceil(sqrt(count * aspect)).toInt().coerceIn(2, count)

            Column(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                snap.cpu.cores.chunked(columns).forEach { row ->
                    Row(
                        modifier = Modifier.fillMaxWidth().weight(1f),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        row.forEach { core ->
                            CoreDial(
                                name = core.name,
                                // Falls back to the raw reading for the first tick, before
                                // there is anything to average.
                                clockMHz = coreClocks[core.name] ?: core.clockMHz,
                                maxClockMHz = peakClockMHz,
                                modifier = Modifier.weight(1f).fillMaxHeight(),
                            )
                        }
                        repeat(columns - row.size) {
                            Box(modifier = Modifier.weight(1f))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Header(hello: Hello, snap: Snap, peakClockMHz: Double) {
    Column {
        Text(
            hello.cpu.name ?: "CPU",
            color = HeaderValue,
            fontSize = 15.sp,
            fontWeight = FontWeight.Medium,
        )

        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Stat("LOAD", formatPercent(snap.cpu.load) + " %")
            Stat("PACKAGE", formatTemp(snap.cpu.tempC))
            // Package power, not per core: nothing on this hardware reports a single core's
            // draw, and a divided figure would be invented.
            Stat("PACKAGE POWER", formatWatts(snap.cpu.powerW))
            Stat("SCALE", formatClock(peakClockMHz))
        }

        Text(
            "tap anywhere to go back",
            color = HeaderLabel,
            fontSize = 10.sp,
            modifier = Modifier.padding(top = 2.dp),
        )
    }
}

@Composable
private fun Stat(label: String, value: String) {
    Column {
        Text(label, color = HeaderLabel, fontSize = 9.sp, fontWeight = FontWeight.Medium)
        Text(
            value,
            color = HeaderValue,
            fontSize = 14.sp,
            fontFamily = FontFamily.Monospace,
        )
    }
}
