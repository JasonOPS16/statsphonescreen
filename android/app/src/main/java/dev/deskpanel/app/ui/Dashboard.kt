package dev.deskpanel.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.material3.Text
import dev.deskpanel.app.model.Hello
import dev.deskpanel.app.model.Snap
import dev.deskpanel.app.net.ConnState

/** True black, so an OLED panel left on for hours lights only the pixels that carry data. */
val Background = Color.Black
private val TileBackground = Color(0xFF0E0E0E)
private val Label = Color(0xFF8A8A8A)
private val Value = Color(0xFFF2F2F2)
private val Secondary = Color(0xFFB0B0B0)
private val Accent = Color(0xFF4FC3F7)
private val Warn = Color(0xFFFFB74D)
private val Track = Color(0xFF1C1C1C)

@Composable
fun Dashboard(
    state: ConnState,
    snapshot: Snap?,
    cpuLoadDisplay: Double? = null,
    modifier: Modifier = Modifier,
) {
    Box(
        modifier = modifier
            .fillMaxSize()
            .background(Background),
        contentAlignment = Alignment.Center,
    ) {
        when (state) {
            is ConnState.Live ->
                if (snapshot == null) {
                    Message("Connected", "waiting for the first reading")
                } else {
                    Tiles(state.hello, snapshot, cpuLoadDisplay)
                }

            is ConnState.Waiting -> Message(
                "Waiting for PC",
                "Plug the phone in over USB with USB debugging enabled, and start the " +
                    "DeskPanel agent. It opens this app and hands over its token.",
            )

            is ConnState.Connecting -> Message("Connecting", "reaching the agent")

            is ConnState.Disconnected -> Message("Disconnected", "${state.reason} — retrying")

            is ConnState.AuthFailed -> Message(
                "Token refused",
                "The agent did not accept this token. Use \"Reset token\" in the agent's " +
                    "tray menu; it will relaunch this app with a new one.",
            )

            is ConnState.VersionMismatch -> Message(
                "Version mismatch",
                "The agent speaks protocol v${state.theirs} and this app speaks v1. " +
                    "Update whichever is older.",
            )
        }
    }
}

@Composable
private fun Message(title: String, detail: String) {
    Column(
        modifier = Modifier.padding(32.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(title, color = Value, fontSize = 28.sp, fontWeight = FontWeight.Medium)
        Text(
            detail,
            color = Label,
            fontSize = 15.sp,
            textAlign = TextAlign.Center,
            modifier = Modifier.padding(top = 12.dp),
        )
    }
}

@Composable
private fun Tiles(hello: Hello, snap: Snap, cpuLoadDisplay: Double?) {
    // Milestone 4 keeps the layout deliberately plain; the adaptive grid and sparklines are
    // milestone 5.
    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text(
            hello.host,
            color = Label,
            fontSize = 13.sp,
            fontFamily = FontFamily.Monospace,
        )

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Tile(
                label = "CPU",
                // Smoothed for reading; snap.cpu.load keeps the measured value.
                value = formatPercent(cpuLoadDisplay ?: snap.cpu.load),
                unit = "%",
                secondary = listOf(
                    formatTemp(snap.cpu.tempC),
                    formatClock(snap.cpu.clockMHz),
                    formatWatts(snap.cpu.powerW),
                ).joinToString("  "),
                modifier = Modifier.weight(1f),
            )

            Tile(
                label = "GPU",
                value = if (snap.gpu.isAsleep) NO_VALUE else formatPercent(snap.gpu.load),
                unit = if (snap.gpu.isAsleep) "" else "%",
                secondary = if (snap.gpu.isAsleep) {
                    "asleep"
                } else {
                    listOf(
                        formatTemp(snap.gpu.tempC),
                        formatClock(snap.gpu.clockMHz),
                        formatWatts(snap.gpu.powerW),
                    ).joinToString("  ")
                },
                valueColor = if (snap.gpu.isAsleep) Label else Value,
                modifier = Modifier.weight(1f),
            )
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Tile(
                label = "RAM",
                value = formatMegabytes(snap.ram.usedMB),
                unit = "",
                secondary = hello.ramTotalMB?.let { "of ${formatMegabytes(it)}" } ?: "",
                modifier = Modifier.weight(1f),
            )

            Tile(
                label = "NET",
                value = formatRate(snap.net.downBps),
                unit = "",
                secondary = "up ${formatRate(snap.net.upBps)}",
                modifier = Modifier.weight(1f),
            )
        }

        snap.disks.forEach { disk ->
            Tile(
                label = "DISK ${disk.name}",
                value = formatPercent(disk.usedPct),
                unit = "% used",
                secondary = "r ${formatRate(disk.readBps)}   w ${formatRate(disk.writeBps)}",
                modifier = Modifier.fillMaxWidth(),
            )
        }

        if (snap.cpu.perCore.isNotEmpty()) {
            PerCore(snap.cpu.perCore)
        }
    }
}

@Composable
private fun Tile(
    label: String,
    value: String,
    unit: String,
    secondary: String,
    modifier: Modifier = Modifier,
    valueColor: Color = Value,
) {
    Column(
        modifier = modifier
            .background(TileBackground, RoundedCornerShape(10.dp))
            .padding(horizontal = 14.dp, vertical = 12.dp),
    ) {
        Text(label, color = Label, fontSize = 12.sp, fontWeight = FontWeight.Medium)
        Row(verticalAlignment = Alignment.Bottom) {
            Text(
                value,
                color = valueColor,
                fontSize = 34.sp,
                fontWeight = FontWeight.Light,
                fontFamily = FontFamily.Monospace,
            )
            if (unit.isNotEmpty()) {
                Text(
                    unit,
                    color = Label,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(start = 4.dp, bottom = 5.dp),
                )
            }
        }
        if (secondary.isNotEmpty()) {
            Text(
                secondary,
                color = Secondary,
                fontSize = 12.sp,
                fontFamily = FontFamily.Monospace,
            )
        }
    }
}

/** Bars rather than numbers: twenty threads of detail has to read at a glance. */
@Composable
private fun PerCore(perCore: List<Double?>) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(TileBackground, RoundedCornerShape(10.dp))
            .padding(horizontal = 14.dp, vertical = 12.dp),
    ) {
        Text("THREADS", color = Label, fontSize = 12.sp, fontWeight = FontWeight.Medium)
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .height(32.dp)
                .padding(top = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(3.dp),
        ) {
            perCore.forEach { load ->
                Box(
                    modifier = Modifier
                        .weight(1f)
                        .fillMaxHeight()
                        .background(Track, RoundedCornerShape(2.dp)),
                    contentAlignment = Alignment.BottomCenter,
                ) {
                    // A null thread reading draws nothing, so a missing sensor is visibly
                    // absent rather than shown as idle.
                    if (load != null) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .fillMaxHeight((load / 100.0).toFloat().coerceIn(0f, 1f))
                                .background(
                                    if (load > 85) Warn else Accent,
                                    RoundedCornerShape(2.dp),
                                ),
                        )
                    }
                }
            }
        }
    }
}
