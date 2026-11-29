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
    fun `mean averages only the most recent readings`() {
        val history = History(8)
        listOf(0.0, 0.0, 10.0, 20.0, 30.0, 40.0).forEach(history::add)

        assertEquals(25.0, history.mean(4)!!, 0.0001)
    }

    @Test
    fun `mean ignores gaps rather than counting them as zero`() {
        // Counting a missing reading as zero would drag a smoothed number down and invent a
        // dip the machine never had.
        val history = History(8)
        history.add(20.0)
        history.add(null)
        history.add(40.0)

        assertEquals(30.0, history.mean(3)!!, 0.0001)
    }

    @Test
    fun `mean is null when every recent reading is a gap`() {
        val history = History(8)
        history.add(null)
        history.add(null)

        assertNull(history.mean(2))
    }

    @Test
    fun `mean copes with fewer samples than asked for`() {
        val history = History(8)
        history.add(10.0)

        assertEquals(10.0, history.mean(4)!!, 0.0001)
        assertNull(History(8).mean(4))
    }

    @Test
    fun `each core keeps its own clock history`() {
        // Keyed by the name the CPU reports, so a P-core boosting cannot drag an E-core's
        // dial up with it.
        val histories = MetricHistories()
        histories.coreClock("P-Core #1").add(4800.0)
        histories.coreClock("E-Core #1").add(2400.0)

        assertEquals(4800.0, histories.coreClock("P-Core #1").latest()!!, 0.0001)
        assertEquals(2400.0, histories.coreClock("E-Core #1").latest()!!, 0.0001)
    }

    @Test
    fun `a five second core average smooths a boost spike`() {
        val history = History(8)
        listOf(1000.0, 1000.0, 4800.0, 1000.0, 1000.0).forEach(history::add)

        // The raw latest reading is an idle 1.0 GHz; the window says the core has been busy.
        assertEquals(1000.0, history.latest()!!, 0.0001)
        assertEquals(1760.0, history.mean(5)!!, 0.0001)
    }

    @Test
    fun `default capacity holds two minutes at one hertz`() {
        assertEquals(120, History().capacity)
    }
}
