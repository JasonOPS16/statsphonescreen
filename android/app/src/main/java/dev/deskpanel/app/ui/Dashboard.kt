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
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.deskpanel.app.model.Hello
import dev.deskpanel.app.model.MetricHistories
import dev.deskpanel.app.model.Snap
import dev.deskpanel.app.net.ConnState

/** True black, so an OLED panel left on for hours lights only the pixels that carry data. */
val Background = Color.Black
private val TileBackground = Color(0xFF0E0E0E)
private val Label = Color(0xFF8A8A8A)
private val Value = Color(0xFFF2F2F2)
private val Secondary = Color(0xFFB0B0B0)
private val Track = Color(0xFF1C1C1C)

private val CpuColor = Color(0xFF4FC3F7)
private val GpuColor = Color(0xFF9CCC65)
private val RamColor = Color(0xFFBA68C8)
private val NetColor = Color(0xFF4DD0E1)
private val DiskColor = Color(0xFFFFB74D)
private val Warn = Color(0xFFFFB74D)

/** How far the panel is nudged to spread OLED wear. Kept in dp, not pixels. */
data class PanelShift(val x: Dp, val y: Dp) {
    companion object {
        val None = PanelShift(0.dp, 0.dp)
    }
}

/** One pane of the grid: everything a tile needs in order to draw itself. */
private data class Pane(
    val label: String,
    val value: String,
    val unit: String,
    val secondary: String,
    val history: List<Double?>,
    val color: Color,
    val range: ClosedFloatingPointRange<Double>?,
    val dimmed: Boolean = false,
    val perCore: List<Double?>? = null,
    val onClick: (() -> Unit)? = null,
)

@Composable
fun Dashboard(
    state: ConnState,
    snapshot: Snap?,
    histories: MetricHistories,
    revision: Int,
    cpuLoadDisplay: Double? = null,
    shift: PanelShift = PanelShift.None,
    onCpuClick: (() -> Unit)? = null,
    onGpuClick: (() -> Unit)? = null,
    modifier: Modifier = Modifier,
) {
    Box(
        modifier = modifier
            .fillMaxSize()
            .background(Background)
            // Burn-in shift: the whole panel moves a pixel or two every few minutes so that
            // no tile edge sits on the same OLED pixels for hours.
            .offset(x = shift.x, y = shift.y),
        contentAlignment = Alignment.Center,
    ) {
        when (state) {
            is ConnState.Live ->
                if (snapshot == null) {
                    Message("Connected", "waiting for the first reading")
                } else {
                    Panels(
                        state.hello,
                        snapshot,
                        histories,
                        revision,
                        cpuLoadDisplay,
                        onCpuClick,
                        onGpuClick,
                    )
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
private fun Panels(
    hello: Hello,
    snap: Snap,
    histories: MetricHistories,
    revision: Int,
    cpuLoadDisplay: Double?,
    onCpuClick: (() -> Unit)?,
    onGpuClick: (() -> Unit)?,
) {
    // The ring buffers are mutated in place rather than replaced, so reading revision here
    // is what ties a new snapshot to a recomposition.
    @Suppress("UNUSED_EXPRESSION")
    revision

    val percentRange = 0.0..100.0

    val panes = buildList {
        add(
            Pane(
                label = "CPU",
                value = formatPercent(cpuLoadDisplay ?: snap.cpu.load),
                unit = "%",
                secondary = listOf(
                    formatTemp(snap.cpu.tempC),
                    formatClock(snap.cpu.clockMHz),
                    formatWatts(snap.cpu.powerW),
                ).joinToString("  "),
                history = histories.cpuLoad.toList(),
                color = CpuColor,
                range = percentRange,
                perCore = snap.cpu.perCore.takeIf { it.isNotEmpty() },
                onClick = onCpuClick,
            ),
        )

        add(
            Pane(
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
                history = histories.gpuLoad.toList(),
                color = GpuColor,
                range = percentRange,
                dimmed = snap.gpu.isAsleep,
                // Still tappable while the card is parked: the screen it opens says so, and
                // a tile that stops responding reads as a bug rather than as a sleeping GPU.
                onClick = onGpuClick,
            ),
        )

        add(
            Pane(
                label = "RAM",
                value = formatMegabytes(snap.ram.usedMB),
                unit = "",
                secondary = hello.ramTotalMB?.let { "of ${formatMegabytes(it)}" } ?: "",
                history = histories.ramUsed.toList(),
                color = RamColor,
                // Scaled against the machine's actual memory, so the line shows how full the
                // machine is rather than magnifying a few hundred megabytes of noise.
                range = hello.ramTotalMB?.let { 0.0..it },
            ),
        )

        add(
            Pane(
                label = "NET",
                value = formatRate(snap.net.downBps),
                unit = "down",
                secondary = "up ${formatRate(snap.net.upBps)}",
                history = histories.netDown.toList(),
                color = NetColor,
                // Autoscaled: throughput has no natural ceiling to plot against.
                range = null,
            ),
        )

        snap.disks.forEach { disk ->
            add(
                Pane(
                    label = "DISK ${disk.name}",
                    value = formatPercent(disk.usedPct),
                    unit = "% used",
                    secondary = "r ${formatRate(disk.readBps)}   w ${formatRate(disk.writeBps)}",
                    history = histories.diskIo(disk.name).toList(),
                    color = DiskColor,
                    // Autoscaled: the graph is read plus write, which has no fixed ceiling.
                    range = null,
                ),
            )
        }
    }

    BoxWithConstraints(modifier = Modifier.fillMaxSize()) {
        // Three columns when there is width to spare, two when the phone is upright. Rows
        // share the height, so the grid fills the screen instead of leaving dead black below.
        val columns = if (maxWidth > maxHeight) 3 else 2

        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(10.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                hello.host,
                color = Label,
                fontSize = 12.sp,
                fontFamily = FontFamily.Monospace,
            )

            panes.chunked(columns).forEach { row ->
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    row.forEach { pane ->
                        Tile(pane, modifier = Modifier.weight(1f).fillMaxHeight())
                    }
                    // Keeps a short last row's tiles the same width as every other row's.
                    repeat(columns - row.size) {
                        Box(modifier = Modifier.weight(1f))
                    }
                }
            }
        }
    }
}

@Composable
private fun Tile(pane: Pane, modifier: Modifier = Modifier) {
    Column(
        modifier = modifier
            .background(TileBackground, RoundedCornerShape(10.dp))
            .let { if (pane.onClick != null) it.clickable(onClick = pane.onClick) else it }
            .padding(horizontal = 12.dp, vertical = 10.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(pane.label, color = Label, fontSize = 11.sp, fontWeight = FontWeight.Medium)
            if (pane.onClick != null) {
                // A quiet hint that the tile opens something, without a button competing
                // with the reading for attention.
                Text(
                    "  ›",
                    color = Label,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.Medium,
                )
            }
        }

        Row(verticalAlignment = Alignment.Bottom) {
            Text(
                pane.value,
                color = if (pane.dimmed) Label else Value,
                fontSize = 30.sp,
                fontWeight = FontWeight.Light,
                fontFamily = FontFamily.Monospace,
            )
            if (pane.unit.isNotEmpty()) {
                Text(
                    pane.unit,
                    color = Label,
                    fontSize = 11.sp,
                    modifier = Modifier.padding(start = 4.dp, bottom = 5.dp),
                )
            }
        }

        if (pane.secondary.isNotEmpty()) {
            Text(
                pane.secondary,
                color = Secondary,
                fontSize = 11.sp,
                fontFamily = FontFamily.Monospace,
            )
        }

        // The graph grows into whatever height the tile has. A fixed strip left a tall tile
        // mostly empty, which wasted the space the adaptive grid had just won back.
        Column(
            modifier = Modifier.weight(1f).fillMaxWidth().padding(top = 6.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (pane.history.size >= 2) {
                Sparkline(
                    values = pane.history,
                    color = pane.color,
                    range = pane.range,
                    modifier = Modifier.fillMaxWidth().weight(1f),
                )
            } else {
                Box(modifier = Modifier.weight(1f))
            }

            // The CPU tile carries per-thread bars as well as its own history.
            if (pane.perCore != null) {
                PerCore(pane.perCore, modifier = Modifier.height(28.dp))
            }
        }
    }
}

/** Bars rather than numbers: twenty threads of detail has to read at a glance. */
@Composable
private fun PerCore(perCore: List<Double?>, modifier: Modifier = Modifier) {
    Row(
        modifier = modifier
            .fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(2.dp),
        verticalAlignment = Alignment.Bottom,
    ) {
        perCore.forEach { load ->
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxHeight()
                    .background(Track, RoundedCornerShape(2.dp)),
                contentAlignment = Alignment.BottomCenter,
            ) {
                // A null thread reading draws nothing, so a missing sensor is visibly absent
                // rather than shown as idle.
                if (load != null) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .fillMaxHeight((load / 100.0).toFloat().coerceIn(0.02f, 1f))
                            .background(
                                if (load > 85) Warn else CpuColor,
                                RoundedCornerShape(2.dp),
                            ),
                    )
                }
            }
        }
    }
}
