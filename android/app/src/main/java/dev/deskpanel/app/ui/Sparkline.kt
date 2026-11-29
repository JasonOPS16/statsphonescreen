package dev.deskpanel.app.ui

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.dp

/**
 * A small history plot for one metric.
 *
 * Gaps are drawn as gaps. A sensor that drops out leaves a break in the line rather than a
 * segment joining the readings either side, which would draw values the machine never
 * reported.
 *
 * @param range the fixed vertical range, or null to autoscale from zero.
 *  Percentages pass 0..100 so a quiet period looks quiet instead of being stretched to fill
 *  the tile. Autoscaling keeps the floor at zero because the metrics that use it are rates:
 *  an idle disk has to draw a flat line along the bottom, not a band across the middle.
 */
@Composable
fun Sparkline(
    values: List<Double?>,
    color: Color,
    modifier: Modifier = Modifier,
    range: ClosedFloatingPointRange<Double>? = null,
) {
    Canvas(modifier = modifier) {
        if (values.size < 2 || size.width <= 0f || size.height <= 0f) {
            return@Canvas
        }

        val present = values.filterNotNull()
        if (present.isEmpty()) {
            return@Canvas
        }

        val low: Double
        val high: Double
        if (range != null) {
            low = range.start
            high = range.endInclusive
        } else {
            // Floor at zero, headroom above the peak. Scaling to the window's own minimum
            // would lift an idle disk off the bottom and make nothing look like something.
            low = 0.0
            high = maxOf(present.max() * 1.1, 1.0)
        }

        val span = (high - low).takeIf { it > 1e-9 } ?: 1.0
        val stepX = size.width / (values.size - 1).toFloat()

        fun pointAt(index: Int, value: Double): Offset {
            val fraction = ((value - low) / span).coerceIn(0.0, 1.0)
            return Offset(index * stepX, size.height - (fraction * size.height).toFloat())
        }

        // One path per unbroken run, so nulls leave the line genuinely interrupted.
        val line = Path()
        val fill = Path()
        var runStart = -1

        fun closeRun(endIndex: Int) {
            if (runStart >= 0 && endIndex > runStart) {
                fill.lineTo(endIndex * stepX, size.height)
                fill.lineTo(runStart * stepX, size.height)
                fill.close()
            }
            runStart = -1
        }

        values.forEachIndexed { index, value ->
            if (value == null) {
                closeRun(index - 1)
                return@forEachIndexed
            }

            val point = pointAt(index, value)
            if (runStart < 0) {
                runStart = index
                line.moveTo(point.x, point.y)
                fill.moveTo(point.x, point.y)
            } else {
                line.lineTo(point.x, point.y)
                fill.lineTo(point.x, point.y)
            }
        }
        closeRun(values.lastIndex)

        drawPath(
            path = fill,
            brush = Brush.verticalGradient(
                listOf(color.copy(alpha = 0.28f), color.copy(alpha = 0f)),
            ),
        )
        drawPath(path = line, color = color, style = Stroke(width = 1.5.dp.toPx()))
    }
}
