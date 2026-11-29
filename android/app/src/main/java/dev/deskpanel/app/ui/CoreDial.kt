package dev.deskpanel.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** The blue of the rev-counter sweep, and the unlit track behind it. */
private val DialColor = Color(0xFF29B6F6)
private val DialTrack = Color(0xFF1A1A1A)
private val DialLabel = Color(0xFF8A8A8A)
private val DialValue = Color(0xFFF2F2F2)

/** Degrees of sweep, leaving a gap at the bottom like a car's tachometer. */
private const val START_ANGLE = 135f
private const val SWEEP_ANGLE = 270f

/**
 * One core as a rev counter.
 *
 * The ring fills clockwise with the core's clock and the centre carries the figure in GHz.
 * Nothing else: this hardware reports power only for the whole package, and showing a
 * temperature per core while power could only ever be a package figure made the dials read
 * as if the two belonged together. Package temperature and power sit in the screen header,
 * where they are honest about their scope.
 *
 * @param clockMHz the figure to display, already smoothed by the caller. Fourteen dials each
 *  following a raw per-second clock flickered against one another; the stored history still
 *  holds what was measured.
 */
@Composable
fun CoreDial(
    name: String,
    clockMHz: Double?,
    maxClockMHz: Double,
    modifier: Modifier = Modifier,
    valueSize: TextUnit = 20.sp,
) {
    val fraction = clockMHz
        ?.let { (it / maxClockMHz).coerceIn(0.0, 1.0).toFloat() }
        ?: 0f

    Column(
        modifier = modifier,
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Text(
            name,
            color = DialLabel,
            fontSize = 10.sp,
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Medium,
        )

        Box(
            modifier = Modifier.fillMaxWidth().weight(1f).aspectRatio(1f, matchHeightConstraintsFirst = true),
            contentAlignment = Alignment.Center,
        ) {
            Canvas(modifier = Modifier.fillMaxSize()) {
                val stroke = size.minDimension * 0.10f
                val arcSize = Size(size.minDimension - stroke, size.minDimension - stroke)
                val topLeft = Offset(
                    (size.width - arcSize.width) / 2f,
                    (size.height - arcSize.height) / 2f,
                )

                drawArc(
                    color = DialTrack,
                    startAngle = START_ANGLE,
                    sweepAngle = SWEEP_ANGLE,
                    useCenter = false,
                    topLeft = topLeft,
                    size = arcSize,
                    style = Stroke(width = stroke, cap = StrokeCap.Round),
                )

                // A core reporting nothing leaves the ring empty rather than drawing a zero
                // that looks like a measured idle.
                if (clockMHz != null) {
                    drawArc(
                        color = DialColor,
                        startAngle = START_ANGLE,
                        sweepAngle = SWEEP_ANGLE * fraction,
                        useCenter = false,
                        topLeft = topLeft,
                        size = arcSize,
                        style = Stroke(width = stroke, cap = StrokeCap.Round),
                    )
                }
            }

            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                Text(
                    clockMHz?.let { formatGhzNumber(it) } ?: NO_VALUE,
                    color = DialValue,
                    fontSize = valueSize,
                    fontWeight = FontWeight.Light,
                    fontFamily = FontFamily.Monospace,
                )
                Text("GHz", color = DialLabel, fontSize = 8.sp)
            }
        }
    }
}
