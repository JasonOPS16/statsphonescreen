package dev.deskpanel.app.model

import kotlinx.serialization.ExperimentalSerializationApi
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonClassDiscriminator

/**
 * The wire format, as defined by `shared/protocol.md` and `shared/snapshot.schema.json`.
 * Those files are the contract; change them before changing this.
 *
 * Every measurement is nullable, and a null is never a zero. It means the sensor does not
 * exist on that machine, the driver needed to read it is unavailable, or a rate has nothing
 * to difference against yet. The UI renders it as an em dash.
 */
const val PROTOCOL_VERSION = 1

@OptIn(ExperimentalSerializationApi::class)
@Serializable
@JsonClassDiscriminator("type")
sealed interface Message

@Serializable
@SerialName("hello")
data class Hello(
    val v: Int,
    val host: String,
    val cpu: CpuInfo,
    val gpu: GpuInfo,
    val ramTotalMB: Double? = null,
    val disks: List<String> = emptyList(),
) : Message

@Serializable
data class CpuInfo(
    val name: String? = null,
    val cores: Int? = null,
    val threads: Int? = null,
)

@Serializable
data class GpuInfo(
    val name: String? = null,
    val vramTotalMB: Double? = null,
)

@Serializable
@SerialName("snap")
data class Snap(
    val t: Long,
    val cpu: CpuSnap,
    val gpu: GpuSnap,
    val ram: RamSnap,
    val disks: List<DiskSnap> = emptyList(),
    val net: NetSnap,
) : Message

/**
 * One physical core. No power field: this hardware reports power for the whole package only,
 * and a package figure split by core count would look measured without being so.
 */
@Serializable
data class CoreSnap(
    val name: String,
    val load: Double? = null,
    val clockMHz: Double? = null,
    val tempC: Double? = null,
)

@Serializable
data class CpuSnap(
    val load: Double? = null,
    val perCore: List<Double?> = emptyList(),
    val cores: List<CoreSnap> = emptyList(),
    val tempC: Double? = null,
    val clockMHz: Double? = null,
    val powerW: Double? = null,
)

@Serializable
data class GpuSnap(
    val state: String,
    val load: Double? = null,
    val tempC: Double? = null,
    val vramUsedMB: Double? = null,
    val powerW: Double? = null,
    val clockMHz: Double? = null,
    /**
     * Limits the driver reported, not measurements, and null unless it reported them. A gauge
     * may scale against these; nothing may substitute a typical figure for the card when they
     * are absent, because an invented ceiling looks exactly like a real one on screen.
     *
     * [tempLimitC] is where the card throttles, which is well above the temperature its
     * cooling aims for, so it must not be shown as an expected operating temperature.
     */
    val powerLimitW: Double? = null,
    val tempLimitC: Double? = null,
) {
    /**
     * A parked GPU reports null for every measurement rather than zeroes, which would be
     * indistinguishable from a GPU that is awake and idle.
     */
    val isAsleep: Boolean get() = state == "asleep"
}

@Serializable
data class RamSnap(val usedMB: Double? = null)

@Serializable
data class DiskSnap(
    val name: String,
    val readBps: Double? = null,
    val writeBps: Double? = null,
    val usedPct: Double? = null,
)

@Serializable
data class NetSnap(
    val downBps: Double? = null,
    val upBps: Double? = null,
)

/**
 * Unknown keys are ignored on purpose: the contract says a v1.x agent may add fields, and an
 * app that refused them could not talk to a newer agent over the same major version.
 */
val protocolJson: Json = Json {
    ignoreUnknownKeys = true
    isLenient = false
}
