package dev.deskpanel.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.deskpanel.app.model.GpuEngineSnap
import dev.deskpanel.app.model.MetricHistories
import dev.deskpanel.app.model.Snap

private val EngineColor = Color(0xFF66BB6A)
private val EngineIdle = Color(0xFF4A4A4A)
private val BarTrack = Color(0xFF1A1A1A)
private val RowLabel = Color(0xFF8A8A8A)
private val RowValue = Color(0xFFF2F2F2)

/** A row counts as doing something at or above this, which decides whether it lights up. */
private const val ACTIVE_PERCENT = 1.0

/**
 * Which engines earn a row, in the order they are shown.
 *
 * The card reports nineteen. Several of them — the two security engines, the overlay, the
 * optical flow accelerator — sit at zero permanently on a desktop machine and would be rows
 * of noise. The agent still sends every one, so changing this list changes nothing else.
 */
private val SHOWN_GROUPS = listOf(
    "3d" to "3D",
    "copy" to "COPY",
    "video-decode" to "VIDEO DECODE",
    "video-encode" to "VIDEO ENCODE",
    "vr" to "VR",
    "memory-controller" to "MEMORY CTRL",
    "bus" to "BUS",
    "memory" to "MEMORY",
)

/**
 * What the GPU is busy doing, one row per engine.
 *
 * Reached from the GPU screen, which stays the glanceable view. There is deliberately no
 * per-core screen to match the CPU's: a GPU exposes nothing per core — one graphics clock
 * and three temperature sensors cover thousands of them — so engines are the closest real
 * division of the hardware.
 *
 * A kind of engine the card reports several of, six copy engines here, collapses to one row
 * carrying the busiest of them. Tapping that row splits out every member. The collapse is a
 * decision made on the viewer's behalf, so the row says how many engines it stands for.
 */
@Composable
fun GpuEnginesScreen(
    snap: Snap,
    histories: MetricHistories,
    revision: Int,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    // The ring buffers are mutated in place rather than replaced, so reading revision here
    // is what ties a new snapshot to a recomposition.
    @Suppress("UNUSED_EXPRESSION")
    revision

    var expanded by rememberSaveable { mutableStateOf<String?>(null) }

    Column(
        modifier = modifier
            .fillMaxSize()
            .background(Background)
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Header(snap, onBack)

        if (snap.gpu.isAsleep) {
            Message("The card is parked. Nothing is being polled, so it reports no engines.")
            return@Column
        }

        if (snap.gpu.engines.isEmpty()) {
            Message("This card does not report per-engine utilisation.")
            return@Column
        }

        val byGroup = snap.gpu.engines.groupBy { it.group }

        Column(
            modifier = Modifier.fillMaxSize(),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            SHOWN_GROUPS.forEach { (group, label) ->
                val members = byGroup[group] ?: return@forEach

                if (members.size == 1) {
                    EngineRow(
                        label = label,
                        engine = members.single(),
                        histories = histories,
                        modifier = Modifier.fillMaxWidth().weight(1f),
                    )
                    return@forEach
                }

                val isExpanded = expanded == group

                // The collapsed row carries the busiest member, not a mean: the question
                // this screen answers is whether anything is using that kind of engine, and
                // averaging six where one is saturated hides exactly that.
                EngineRow(
                    label = label + "  x" + members.size,
                    engine = members.maxBy { it.load ?: -1.0 },
                    histories = histories,
                    expandable = true,
                    expanded = isExpanded,
                    onClick = { expanded = if (isExpanded) null else group },
                    modifier = Modifier.fillMaxWidth().weight(1f),
                )

                if (isExpanded) {
                    members.forEach { member ->
                        EngineRow(
                            label = member.name.uppercase(),
                            engine = member,
                            histories = histories,
                            indented = true,
                            modifier = Modifier.fillMaxWidth().weight(1f),
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun EngineRow(
    label: String,
    engine: GpuEngineSnap,
    histories: MetricHistories,
    modifier: Modifier = Modifier,
    expandable: Boolean = false,
    expanded: Boolean = false,
    indented: Boolean = false,
    onClick: (() -> Unit)? = null,
) {
    val load = engine.load
    val history = histories.engineLoad(engine.name).toList()

    // Grey rather than green when nothing is happening, so on a screen where most rows sit
    // at zero the ones doing work are what catches the eye.
    val active = (load ?: 0.0) >= ACTIVE_PERCENT
    val color = if (active) EngineColor else EngineIdle

    val marker = when {
        !expandable -> ""
        expanded -> "  v"
        else -> "  >"
    }

    Row(
        modifier = modifier
            .let { if (onClick != null) it.clickable(onClick = onClick) else it }
            .padding(start = if (indented) 16.dp else 0.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text(
            label + marker,
            color = if (active) RowValue else RowLabel,
            fontSize = 11.sp,
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Medium,
            modifier = Modifier.width(150.dp),
        )

        Text(
            formatPercent(load) + " %",
            color = if (active) RowValue else RowLabel,
            fontSize = 13.sp,
            fontFamily = FontFamily.Monospace,
            modifier = Modifier.width(56.dp),
        )

        // The bar reads this instant, the sparkline reads the last two minutes. Neither is
        // smoothed: here a brief spike is the signal, not noise to average away.
        Box(
            modifier = Modifier
                .width(100.dp)
                .height(10.dp)
                .background(BarTrack, RoundedCornerShape(3.dp)),
        ) {
            // A null reading draws nothing at all, so an engine the card could not read is
            // visibly absent rather than shown as idle.
            if (load != null) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth((load / 100.0).toFloat().coerceIn(0f, 1f))
                        .fillMaxHeight()
                        .background(color, RoundedCornerShape(3.dp)),
                )
            }
        }

        if (history.size >= 2) {
            Sparkline(
                values = history,
                color = color,
                range = 0.0..100.0,
                modifier = Modifier.weight(1f).fillMaxHeight(),
            )
        } else {
            Box(modifier = Modifier.weight(1f))
        }
    }
}

@Composable
private fun Message(text: String) {
    Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Text(text, color = RowLabel, fontSize = 14.sp)
    }
}

@Composable
private fun Header(snap: Snap, onBack: () -> Unit) {
    Column(modifier = Modifier.clickable(onClick = onBack)) {
        Text("GPU ENGINES", color = RowValue, fontSize = 15.sp, fontWeight = FontWeight.Medium)

        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            // The two sensors that appear nowhere else. Both normally read above the core
            // figure, and on a laptop the memory junction is usually the hottest of the three.
            Stat("CORE", formatTemp(snap.gpu.tempC))
            Stat("HOT SPOT", formatTemp(snap.gpu.hotSpotTempC))
            Stat("MEMORY JUNCTION", formatTemp(snap.gpu.memoryJunctionTempC))
        }

        Text(
            "tap the title to go back",
            color = RowLabel,
            fontSize = 10.sp,
            modifier = Modifier.padding(top = 2.dp),
        )
    }
}

@Composable
private fun Stat(label: String, value: String) {
    Column {
        Text(label, color = RowLabel, fontSize = 9.sp, fontWeight = FontWeight.Medium)
        Text(value, color = RowValue, fontSize = 14.sp, fontFamily = FontFamily.Monospace)
    }
}
