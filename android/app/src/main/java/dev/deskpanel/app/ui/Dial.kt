package dev.deskpanel.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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

/** Degrees of sweep, leaving a gap at the bottom like a car's tachometer. */
internal const val START_ANGLE = 135f
internal const val SWEEP_ANGLE = 270f

internal val DialTrack = Color(0xFF1A1A1A)
internal val DialLabel = Color(0xFF8A8A8A)
internal val DialValue = Color(0xFFF2F2F2)

/**
 * One rev counter: a ring that sweeps with some fraction, and a figure in the middle.
 *
 * Deliberately knows nothing about what it is showing. The caller decides what the ring
 * sweeps against, because that differs per metric and is the part worth being careful about:
 * a utilisation ring has a true 0..100, while a temperature ring does not have a ceiling the
 * hardware ever told us.
 *
 * @param fraction 0..1, or null when nothing was measured. A null draws the empty track and
 *  no sweep, so a missing sensor reads as absent rather than as a measured zero.
 * @param footnote small print under the dial, for saying what the ring is scaled against.
 */
@Composable
fun Dial(
    label: String,
    fraction: Float?,
    value: String,
    unit: String,
    color: Color,
    modifier: Modifier = Modifier,
    valueSize: TextUnit = 20.sp,
    footnote: String? = null,
) {
    Column(
        modifier = modifier,
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Text(
            label,
            color = DialLabel,
            fontSize = 10.sp,
            fontFamily = FontFamily.Monospace,
            fontWeight = FontWeight.Medium,
        )

        // No aspectRatio here. Forcing the box square from its height made each ring wider
        // than its grid column and every dial overlapped its neighbour on the phone. The
        // canvas already draws a circle on the smaller dimension and centres it, so letting
        // the box simply fill the cell keeps the dial round and inside its column.
        Box(
            modifier = Modifier.fillMaxWidth().weight(1f),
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

                if (fraction != null) {
                    drawArc(
                        color = color,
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
                    value,
                    color = DialValue,
                    fontSize = valueSize,
                    fontWeight = FontWeight.Light,
                    fontFamily = FontFamily.Monospace,
                )
                Text(unit, color = DialLabel, fontSize = 8.sp)
            }
        }

        if (footnote != null) {
            Text(footnote, color = DialLabel, fontSize = 8.sp, fontFamily = FontFamily.Monospace)
        }
    }
}

/**
 * The share of [ceiling] that [value] represents, or null if either is unknown.
 *
 * Returns null rather than falling back to some assumed maximum: a ring drawn against a
 * ceiling nobody measured would imply a limit this project does not know.
 */
internal fun fractionOf(value: Double?, ceiling: Double?): Float? {
    if (value == null || ceiling == null || ceiling <= 0.0) {
        return null
    }

    return (value / ceiling).coerceIn(0.0, 1.0).toFloat()
}
