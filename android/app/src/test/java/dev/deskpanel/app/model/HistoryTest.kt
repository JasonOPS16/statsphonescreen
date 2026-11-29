package dev.deskpanel.app.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/**
 * The ring buffer is the one piece of real logic on the app side: it is written in a circle
 * so a panel left running for hours never grows, and getting the wraparound order wrong would
 * draw a graph that jumps backwards in time.
 */
class HistoryTest {

    @Test
    fun `starts empty`() {
        val history = History(4)

        assertEquals(0, history.size)
        assertEquals(emptyList<Double?>(), history.toList())
        assertNull(history.latest())
    }

    @Test
    fun `keeps values oldest first before wrapping`() {
        val history = History(4)
        history.add(1.0)
        history.add(2.0)
        history.add(3.0)

        assertEquals(listOf(1.0, 2.0, 3.0), history.toList())
        assertEquals(3, history.size)
        assertEquals(3.0, history.latest()!!, 0.0)
    }

    @Test
    fun `drops the oldest value once full and stays in order`() {
        val history = History(4)
        listOf(1.0, 2.0, 3.0, 4.0, 5.0, 6.0).forEach(history::add)

        assertEquals(listOf(3.0, 4.0, 5.0, 6.0), history.toList())
        assertEquals(4, history.size)
        assertEquals(6.0, history.latest()!!, 0.0)
    }

    @Test
    fun `never grows beyond its capacity`() {
        val history = History(8)
        repeat(1_000) { history.add(it.toDouble()) }

        assertEquals(8, history.size)
        assertEquals(listOf(992.0, 993.0, 994.0, 995.0, 996.0, 997.0, 998.0, 999.0), history.toList())
    }

    @Test
    fun `keeps gaps rather than skipping them`() {
        // A sensor that drops out is part of the history; a graph should show the gap rather
        // than close over it and imply a reading that was never taken.
        val history = History(4)
        history.add(1.0)
        history.add(null)
        history.add(3.0)

        assertEquals(listOf(1.0, null, 3.0), history.toList())
        assertEquals(3, history.size)
    }

    @Test
    fun `latest reflects a gap`() {
        val history = History(4)
        history.add(1.0)
        history.add(null)

        assertNull(history.latest())
    }

    @Test
    fun `default capacity holds two minutes at one hertz`() {
        assertEquals(120, History().capacity)
    }
}
