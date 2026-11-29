package dev.deskpanel.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.deskpanel.app.model.GpuView
import dev.deskpanel.app.model.Hello
import dev.deskpanel.app.model.Snap

/** The green of the GPU sweep, so a glance says which screen you are on. */
private val GpuDialColor = Color(0xFF66BB6A)

private val HeaderLabel = Color(0xFF8A8A8A)
private val HeaderValue = Color(0xFFF2F2F2)

/**
 * The GPU as four rev counters.
 *
 * Reached by tapping the GPU tile, and left by tapping anywhere. Unlike the CPU screen there
 * is only one device here, so the grid holds one dial per measurement rather than one per
 * core, and each ring needs its own answer to "out of what":
 *
 *  - utilisation sweeps a fixed 0..100, which is what a percentage means
 *  - VRAM sweeps against the total the agent reported in its hello
 *  - temperature and power sweep against the highest reading seen since launch, because
 *    nothing in the snapshot says what this card's limits are
 *
 * The dials say underneath which of those they are doing, so a half-swept ring is never
 * mistaken for a half-swept ring of a different kind.
 */
@Composable
fun GpuScreen(
    hello: Hello,
    snap: Snap,
    gpu: GpuView,
    onBack: () -> Unit,
    onSeeEngines: () -> Unit,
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
        Header(hello, snap, gpu, onSeeEngines)

        // A parked GPU reports null for every measurement, so the dials draw empty tracks
        // and em dashes. Kept on screen rather than replaced by a message: the layout does
        // not jump when the card wakes, and the header already says it is asleep.
        val asleep = snap.gpu.isAsleep

        // VRAM is the one dial with a real total to scale against. Falling back to the
        // highest figure seen keeps the ring meaningful on a card that did not report one.
        val vramCeiling = hello.gpu.vramTotalMB ?: gpu.peakVramUsedMB
        val vramFootnote = hello.gpu.vramTotalMB
            ?.let { "of ${formatMegabytes(it)}" }
            ?: gpu.peakVramUsedMB?.let { "peak ${formatMegabytes(it)}" }

        // Temperature and power scale against the driver's own ceilings when it reports
        // them, which makes a full ring mean "at the limit the hardware set" rather than
        // "the highest this session happened to reach".
        //
        // The fallback matters: NVML has these, AMD and Intel do not, and the peak-seen
        // scale is what keeps those machines honest instead of being given a ceiling that
        // was never measured. The footnote always says which of the two is in force, so a
        // half-swept ring is never ambiguous about what it is half of.
        val tempCeiling = snap.gpu.tempLimitC ?: gpu.peakTempC
        val tempFootnote = snap.gpu.tempLimitC
            ?.let { "throttles at ${formatTemp(it)}" }
            ?: gpu.peakTempC?.let { "peak ${formatTemp(it)}" }

        val powerCeiling = snap.gpu.powerLimitW ?: gpu.peakPowerW
        val powerFootnote = snap.gpu.powerLimitW
            ?.let { "cap ${formatWatts(it)}" }
            ?: gpu.peakPowerW?.let { "peak ${formatWatts(it)}" }

        Column(
            modifier = Modifier.fillMaxSize(),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth().weight(1f),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Dial(
                    label = "UTILISATION",
                    fraction = if (asleep) null else fractionOf(gpu.load, 100.0),
                    value = formatPercent(if (asleep) null else gpu.load),
                    unit = "%",
                    color = GpuDialColor,
                    modifier = Modifier.weight(1f).fillMaxHeight(),
                    valueSize = 30.sp,
                    footnote = "of 100 %",
                )

                Dial(
                    label = "VRAM",
                    fraction = if (asleep) null else fractionOf(gpu.vramUsedMB, vramCeiling),
                    value = if (asleep) {
                        NO_VALUE
                    } else {
                        gpu.vramUsedMB?.let { formatGigabytesNumber(it) } ?: NO_VALUE
                    },
                    unit = "GB",
                    color = GpuDialColor,
                    modifier = Modifier.weight(1f).fillMaxHeight(),
                    valueSize = 30.sp,
                    footnote = vramFootnote,
                )
            }

            Row(
                modifier = Modifier.fillMaxWidth().weight(1f),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Dial(
                    label = "TEMPERATURE",
                    fraction = if (asleep) null else fractionOf(gpu.tempC, tempCeiling),
                    value = formatPercent(if (asleep) null else gpu.tempC),
                    unit = "°C",
                    color = GpuDialColor,
                    modifier = Modifier.weight(1f).fillMaxHeight(),
                    valueSize = 30.sp,
                    footnote = tempFootnote,
                )

                Dial(
                    label = "POWER",
                    fraction = if (asleep) null else fractionOf(gpu.powerW, powerCeiling),
                    value = formatPercent(if (asleep) null else gpu.powerW),
                    unit = "W",
                    color = GpuDialColor,
                    modifier = Modifier.weight(1f).fillMaxHeight(),
                    valueSize = 30.sp,
                    footnote = powerFootnote,
                )
            }
        }
    }
}

@Composable
private fun Header(hello: Hello, snap: Snap, gpu: GpuView, onSeeEngines: () -> Unit) {
    Column {
        Text(
            hello.gpu.name ?: "GPU",
            color = HeaderValue,
            fontSize = 15.sp,
            fontWeight = FontWeight.Medium,
        )

        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Stat("STATE", snap.gpu.state)
            Stat("CLOCK", formatClock(if (snap.gpu.isAsleep) null else gpu.clockMHz))
            Stat(
                "VRAM",
                buildString {
                    append(formatMegabytes(if (snap.gpu.isAsleep) null else gpu.vramUsedMB))
                    hello.gpu.vramTotalMB?.let { append(" / ${formatMegabytes(it)}") }
                },
            )
        }

        Row(
            modifier = Modifier.padding(top = 2.dp),
            horizontalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Text(
                if (snap.gpu.isAsleep) {
                    "the card is parked and is not being polled — tap anywhere to go back"
                } else {
                    "tap anywhere to go back"
                },
                color = HeaderLabel,
                fontSize = 10.sp,
            )

            // Its own tap target inside a screen where tapping anywhere goes back. Compose
            // gives the innermost clickable the tap, so this does not need the outer one
            // disabled — but it does need to be visibly a separate thing to press.
            Text(
                "see engines ›",
                color = HeaderValue,
                fontSize = 10.sp,
                fontWeight = FontWeight.Medium,
                modifier = Modifier.clickable(onClick = onSeeEngines),
            )
        }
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
