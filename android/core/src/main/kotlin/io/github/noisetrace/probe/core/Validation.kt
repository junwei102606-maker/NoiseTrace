package io.github.noisetrace.probe.core

/** A way to the microphone that could be opened, with the sample rates it accepted. [source] as in [CaptureInfo]. */
data class CapturePath(val source: String, val rates: List<Int>)

/**
 * What this phone tells the PC for a validation, after the user of the PC has accepted it. Nothing here identifies the phone or its owner: no serial
 * number, no Android id, no addresses, no names of networks or of connected headsets.
 */
data class PhoneFacts(
    val maker: String,
    val model: String,
    /** "17" */
    val android: String,
    val api: Int,
    val app: String,
    val emulator: Boolean,
    val microphoneAllowed: Boolean,
    /** `built-in`, `usb`, `wired`, `bluetooth`, `other`. */
    val inputs: List<String>,
    val paths: List<CapturePath>,
    val bufferMs: Int?,
    /** `unrestricted`, `optimised` or `restricted`. */
    val battery: String?,
    val powerSave: Boolean?,
) {
    /** The `device` message. */
    fun toJson(): JsonObject = linkedMapOf(
        "type" to "device", "check" to Protocol.CHECK_VERSION, "maker" to maker.take(40), "model" to model.take(60), "android" to android.take(16), "api" to api,
        "app" to app.take(16), "emulator" to emulator,
        // "Not allowed" is only said when the user has been asked, by skipping the step: before that it means nothing.
        "microphone" to if (microphoneAllowed) "allowed" else null,
        "inputs" to inputs, "sources" to paths.map { mapOf("source" to it.source, "rates" to it.rates) }, "bufferMs" to bufferMs, "battery" to battery, "powerSave" to powerSave,
    ).filterValues { it != null }
}

/** What the user of the phone has to do, or what is going on. The PC only sends the id; the words are those of this app. */
enum class CheckStep(val id: String) {
    Connect("connect"), Device("device"), Microphone("microphone"), Listen("listen"), Network("network"), Still("still"), ScreenOff("screen-off"), Background("background"),
    Return("return"), Reconnect("reconnect"), Wifi("wifi"), Recording("recording"), Positions("positions"),
    /** From a newer PC. The user is told to follow the hints there. */
    Unknown("");

    /** The user is asked to do something and may say no. */
    val canSkip get() = this == Microphone || this == ScreenOff || this == Background || this == Wifi || this == Positions

    companion object {
        fun of(id: String?) = entries.firstOrNull { it.id == id && it != Unknown } ?: Unknown
    }
}

/** A validation on the PC, as far as this phone shows it. */
sealed interface PcCheck {
    data class Running(val step: CheckStep, val number: Int, val count: Int, /** 0 = not known */ val seconds: Double) : PcCheck

    /** [open]: not run, or not possible with this phone. */
    data class Done(val passed: Int, val attention: Int, val failed: Int, val open: Int) : PcCheck
    data object Cancelled : PcCheck

    companion object {
        /** Reads a `check` message; null for a state this app does not know. */
        fun fromJson(json: JsonObject): PcCheck? = when (json.text("state")) {
            "running" -> {
                val count = (json.long("count") ?: 1).coerceIn(1, 99).toInt()
                Running(CheckStep.of(json.text("step")), (json.long("number") ?: 1).coerceIn(1, count.toLong()).toInt(), count, (json.double("seconds") ?: 0.0).coerceIn(0.0, 3600.0))
            }
            "done" -> Done(json.number("passed"), json.number("attention"), json.number("failed"), json.number("open"))
            "cancelled" -> Cancelled
            else -> null
        }

        private fun JsonObject.number(name: String) = (long(name) ?: 0).coerceIn(0, 99).toInt()
    }
}
