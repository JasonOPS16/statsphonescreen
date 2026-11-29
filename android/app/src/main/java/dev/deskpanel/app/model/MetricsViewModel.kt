package dev.deskpanel.app.model

import android.app.Application
import android.os.SystemClock
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import dev.deskpanel.app.net.ConnState
import dev.deskpanel.app.net.WsClient
import dev.deskpanel.app.store.TokenStore
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlin.math.ceil

/**
 * A fixed-size window of recent values for one metric.
 *
 * Backed by one array that is written in a circle, so a panel left running for hours never
 * grows its memory use. Nulls are kept rather than skipped: a gap in a sensor is part of the
 * history and a graph should show it as a gap, not close over it.
 */
class History(val capacity: Int = HISTORY_SIZE) {
    private val values = arrayOfNulls<Double>(capacity)
    private var next = 0
    private var filled = 0

    val size: Int get() = filled

    fun add(value: Double?) {
        values[next] = value
        next = (next + 1) % capacity
        if (filled < capacity) {
            filled++
        }
    }

    /** Oldest first, so a caller can draw left to right without reversing anything. */
    fun toList(): List<Double?> {
        if (filled == 0) {
            return emptyList()
        }

        val start = if (filled < capacity) 0 else next
        return List(filled) { values[(start + it) % capacity] }
    }

    fun latest(): Double? = if (filled == 0) null else values[(next - 1 + capacity) % capacity]

    /**
     * Mean of the most recent [count] readings, ignoring gaps, or null if every one of them
     * is a gap. Used to steady a displayed number without touching the stored samples, so a
     * graph still shows what was actually measured.
     */
    fun mean(count: Int): Double? {
        if (filled == 0 || count <= 0) {
            return null
        }

        var sum = 0.0
        var seen = 0
        val take = minOf(count, filled)
        for (i in 1..take) {
            values[(next - i + capacity) % capacity]?.let {
                sum += it
                seen++
            }
        }

        return if (seen == 0) null else sum / seen
    }

    companion object {
        const val HISTORY_SIZE = 120
    }
}

/** Every metric the dashboard keeps a history for. */
class MetricHistories {
    val cpuLoad = History()
    val cpuTemp = History()
    val cpuPower = History()
    val gpuLoad = History()
    val gpuTemp = History()
    val gpuPower = History()
    val ramUsed = History()
    val netDown = History()
    val netUp = History()

    /**
     * Total I/O per disk, kept per drive letter because a machine can have several and their
     * traffic has nothing to do with each other.
     */
    private val diskIo = mutableMapOf<String, History>()

    fun diskIo(name: String): History = diskIo.getOrPut(name) { History() }

    /** Clock history per physical core, keyed by the name the CPU reports. */
    private val coreClocks = mutableMapOf<String, History>()

    fun coreClock(name: String): History = coreClocks.getOrPut(name) { History() }

    fun record(snap: Snap) {
        cpuLoad.add(snap.cpu.load)
        cpuTemp.add(snap.cpu.tempC)
        cpuPower.add(snap.cpu.powerW)
        gpuLoad.add(snap.gpu.load)
        gpuTemp.add(snap.gpu.tempC)
        gpuPower.add(snap.gpu.powerW)
        ramUsed.add(snap.ram.usedMB)
        netDown.add(snap.net.downBps)
        netUp.add(snap.net.upBps)

        snap.cpu.cores.forEach { core -> coreClock(core.name).add(core.clockMHz) }

        snap.disks.forEach { disk ->
            // Null only when neither end could be read; a disk that is simply idle reports 0
            // and should draw a flat line rather than a gap.
            val total = when {
                disk.readBps == null && disk.writeBps == null -> null
                else -> (disk.readBps ?: 0.0) + (disk.writeBps ?: 0.0)
            }
            diskIo(disk.name).add(total)
        }
    }
}

/**
 * Holds the connection and the rolling history, and survives rotation so turning the phone
 * does not blank the graphs.
 */
class MetricsViewModel(application: Application) : AndroidViewModel(application) {

    private val tokenStore = TokenStore(application)
    private val client = WsClient(viewModelScope)

    val state: StateFlow<ConnState> = client.state

    private val _snapshot = MutableStateFlow<Snap?>(null)
    val snapshot: StateFlow<Snap?> = _snapshot.asStateFlow()

    /** Mutated in place as snapshots arrive; [revision] is what tells Compose to redraw. */
    val histories = MetricHistories()

    private val _revision = MutableStateFlow(0)
    val revision: StateFlow<Int> = _revision.asStateFlow()

    /**
     * CPU load for the tile, averaged over the last few seconds.
     *
     * The raw per-second value already tracks what Task Manager reports, but both are
     * instantaneous samples, so side by side the two numbers jitter against each other. This
     * is smoothed for reading only: snapshots and history keep the measured values, so the
     * sparklines stay honest.
     */
    private val _cpuLoadDisplay = MutableStateFlow<Double?>(null)
    val cpuLoadDisplay: StateFlow<Double?> = _cpuLoadDisplay.asStateFlow()

    /**
     * True when nothing has arrived for a while, which dims the screen.
     *
     * Driven by elapsed time rather than by the connection state on purpose: a socket that
     * is open but silent leaves a bright panel of stale numbers on the desk, and that is
     * exactly the case worth catching.
     */
    private val _stale = MutableStateFlow(false)
    val stale: StateFlow<Boolean> = _stale.asStateFlow()

    /**
     * The scale the core dials sweep against: the fastest clock seen this session, rounded up
     * to the next half gigahertz and never below a sane floor.
     *
     * Self-calibrating on purpose. A hard-coded turbo figure would be wrong on any other
     * machine, and the protocol does not carry one.
     */
    private val _peakClockMHz = MutableStateFlow(DIAL_FLOOR_MHZ)
    val peakClockMHz: StateFlow<Double> = _peakClockMHz.asStateFlow()

    /**
     * Each core's clock averaged over the last few seconds, keyed by core name.
     *
     * A core's clock swings between idle and boost from one second to the next as the
     * scheduler moves work around, which left fourteen dials flickering against each other
     * and made the screen hard to read. The ring and the figure both follow this; the stored
     * history keeps the measured values.
     */
    private val _coreClockDisplay = MutableStateFlow<Map<String, Double?>>(emptyMap())
    val coreClockDisplay: StateFlow<Map<String, Double?>> = _coreClockDisplay.asStateFlow()

    private var lastDataAt = 0L

    init {
        viewModelScope.launch {
            client.snapshots.collect { snap ->
                if (snap != null) {
                    histories.record(snap)
                    _snapshot.value = snap
                    _cpuLoadDisplay.value = histories.cpuLoad.mean(CPU_SMOOTHING_SAMPLES)
                    _revision.value = _revision.value + 1
                    lastDataAt = SystemClock.elapsedRealtime()
                    _stale.value = false

                    _coreClockDisplay.value = snap.cpu.cores.associate { core ->
                        core.name to histories.coreClock(core.name).mean(CORE_SMOOTHING_SAMPLES)
                    }

                    // The scale follows the measured peak, not the smoothed one, so a dial
                    // never pegs at full sweep.
                    val fastest = snap.cpu.cores.mapNotNull { it.clockMHz }.maxOrNull()
                    if (fastest != null && fastest > _peakClockMHz.value) {
                        _peakClockMHz.value = ceil(fastest / DIAL_STEP_MHZ) * DIAL_STEP_MHZ
                    }
                }
            }
        }

        viewModelScope.launch {
            while (true) {
                delay(STALE_CHECK_MS)
                val since = SystemClock.elapsedRealtime() - lastDataAt
                _stale.value = lastDataAt != 0L && since > STALE_AFTER_MS
            }
        }
    }

    /**
     * Takes the token the agent passed as an intent extra, remembering it so a relaunch by
     * hand — from the launcher, with no extra — still connects.
     */
    fun start(tokenFromIntent: String?) {
        viewModelScope.launch {
            if (tokenFromIntent != null) {
                tokenStore.save(tokenFromIntent)
            }

            val token = tokenFromIntent ?: tokenStore.load()
            if (token != null) {
                client.connect(token)
            }
        }
    }

    override fun onCleared() {
        client.stop()
        super.onCleared()
    }

    private companion object {
        /** Four seconds at one snapshot per second. */
        const val CPU_SMOOTHING_SAMPLES = 4

        const val STALE_AFTER_MS = 5 * 60 * 1000L
        const val STALE_CHECK_MS = 10_000L

        /** Five seconds at one snapshot per second. */
        const val CORE_SMOOTHING_SAMPLES = 5

        const val DIAL_FLOOR_MHZ = 4_000.0
        const val DIAL_STEP_MHZ = 500.0
    }
}
