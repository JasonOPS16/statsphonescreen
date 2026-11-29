package dev.deskpanel.app.ui

import java.util.Locale

/** An em dash, not a zero: a missing reading must never look like a measured one. */
const val NO_VALUE = "—"

fun formatPercent(value: Double?): String =
    value?.let { String.format(Locale.US, "%.0f", it) } ?: NO_VALUE

fun formatTemp(value: Double?): String =
    value?.let { String.format(Locale.US, "%.0f°", it) } ?: NO_VALUE

fun formatWatts(value: Double?): String =
    value?.let { String.format(Locale.US, "%.0f W", it) } ?: NO_VALUE

fun formatClock(mhz: Double?): String = when {
    mhz == null -> NO_VALUE
    mhz >= 1000 -> String.format(Locale.US, "%.2f GHz", mhz / 1000)
    else -> String.format(Locale.US, "%.0f MHz", mhz)
}

/** Just the number, for a dial that already carries its unit underneath. */
fun formatGhzNumber(mhz: Double): String =
    String.format(Locale.US, "%.1f", mhz / 1000)

fun formatMegabytes(mb: Double?): String = when {
    mb == null -> NO_VALUE
    mb >= 1024 -> String.format(Locale.US, "%.1f GB", mb / 1024)
    else -> String.format(Locale.US, "%.0f MB", mb)
}

/**
 * Byte rates, in the decimal units network equipment is sold in. A desk panel is read at a
 * glance, so the scale changes rather than the number growing wide.
 */
fun formatRate(bytesPerSecond: Double?): String {
    if (bytesPerSecond == null) {
        return NO_VALUE
    }

    val bits = bytesPerSecond
    return when {
        bits >= 1_000_000_000 -> String.format(Locale.US, "%.1f GB/s", bits / 1_000_000_000)
        bits >= 1_000_000 -> String.format(Locale.US, "%.1f MB/s", bits / 1_000_000)
        bits >= 1_000 -> String.format(Locale.US, "%.0f kB/s", bits / 1_000)
        else -> String.format(Locale.US, "%.0f B/s", bits)
    }
}

/** Just the number in GB, for a dial that already carries its unit underneath. */
fun formatGigabytesNumber(mb: Double): String =
    String.format(Locale.US, "%.1f", mb / 1024)
