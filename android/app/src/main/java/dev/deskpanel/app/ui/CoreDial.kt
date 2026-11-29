package dev.deskpanel.app.ui

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp

/** The blue of the CPU rev-counter sweep. */
internal val CpuDialColor = Color(0xFF29B6F6)

/**
 * One core as a rev counter.
 *
 * The ring sweeps with the core's utilisation and the centre carries its clock in GHz: how
 * hard the core is working, and how fast it is running to do it. Those are different
 * questions, and a core pinned at full load while clocked down reads very differently from
 * one boosting through a short burst.
 * Nothing else: this hardware reports power only for the whole package, and showing a
 * temperature per core while power could only ever be a package figure made the dials read
 * as if the two belonged together. Package temperature and power sit in the screen header,
 * where they are honest about their scope.
 *
 * @param loadPercent utilisation 0..100, already smoothed by the caller. Fixed 0..100 rather
 *  than scaled to anything observed, so a half-swept ring means the same on every core and
 *  every machine.
 * @param clockMHz the clock to show in the centre, smoothed the same way. Fourteen dials
 *  each following raw per-second readings flickered against one another; the stored
 *  history still holds what was measured.
 */
@Composable
fun CoreDial(
    name: String,
    loadPercent: Double?,
    clockMHz: Double?,
    modifier: Modifier = Modifier,
    valueSize: TextUnit = 20.sp,
) {
    Dial(
        label = name,
        fraction = fractionOf(loadPercent, 100.0),
        value = clockMHz?.let { formatGhzNumber(it) } ?: NO_VALUE,
        unit = "GHz",
        color = CpuDialColor,
        modifier = modifier,
        valueSize = valueSize,
    )
}
