package io.github.noisetrace.probe.core

/** A place where the phone can lie. [label] is given by the PC or the user; null means a built-in name for [id]. */
data class MapPosition(val id: String, val x: Double?, val y: Double?, val label: String? = null, val measured: Boolean = false)

/**
 * A drawing of a device with suggested positions, the same as on the PC (NoiseTrace.Engine/MapLayouts.cs). Coordinates are 0..1 with y
 * downwards. Towers are seen from the side with the front on the left, laptops from above with the hinge at the top.
 */
class DeviceLayout(val id: String, val width: Float, val height: Float, val outline: String, val details: String?, val positions: List<MapPosition>) {
    companion object {
        private fun at(id: String, x: Double, y: Double) = MapPosition(id, x, y)

        val all = listOf(
            DeviceLayout(
                "tower", 420f, 460f, "M10 0H410A10 10 0 0 1 420 10V450A10 10 0 0 1 410 460H10A10 10 0 0 1 0 450V10A10 10 0 0 1 10 0Z",
                "M26 30V360 M44 30V360 M120 16H330 M345 60A45 45 0 1 0 345.1 60 M190 90H290V190H190Z M110 250H392V300H110Z M0 375H420 M270 395H400V440H270Z",
                listOf(at("front", 0.04, 0.45), at("top", 0.5, 0.03), at("rear", 0.96, 0.23), at("side", 0.24, 0.62), at("cpu", 0.57, 0.31), at("gpu", 0.6, 0.6), at("psu", 0.8, 0.9)),
            ),
            DeviceLayout(
                "sff", 460f, 300f, "M10 0H450A10 10 0 0 1 460 10V290A10 10 0 0 1 450 300H10A10 10 0 0 1 0 290V10A10 10 0 0 1 10 0Z",
                "M24 24V276 M60 40H190V130H60Z M60 170H430V250H60Z M240 40H430V130H240Z",
                listOf(at("front", 0.04, 0.5), at("top", 0.5, 0.04), at("rear", 0.96, 0.5), at("side", 0.5, 0.48), at("cpu", 0.27, 0.28), at("gpu", 0.53, 0.7), at("psu", 0.73, 0.28)),
            ),
            DeviceLayout(
                "laptop", 460f, 310f, "M14 0H446A14 14 0 0 1 460 14V296A14 14 0 0 1 446 310H14A14 14 0 0 1 0 296V14A14 14 0 0 1 14 0Z",
                "M30 14H200 M260 14H430 M34 40H426V170H34Z M150 200H310V288H150Z",
                listOf(at("hingeLeft", 0.15, 0.05), at("hingeRight", 0.85, 0.05), at("keyboard", 0.5, 0.36), at("left", 0.03, 0.5), at("right", 0.97, 0.5), at("frontEdge", 0.5, 0.95), at("charger", 0.97, 0.15)),
            ),
            DeviceLayout("custom", 420f, 320f, "M6 0H414A6 6 0 0 1 420 6V314A6 6 0 0 1 414 320H6A6 6 0 0 1 0 314V6A6 6 0 0 1 6 0Z", null, emptyList()),
        )

        fun find(id: String?) = all.firstOrNull { it.id == id }
    }
}

enum class MeasureState { Unavailable, Ready, Settling, Measuring }

/** What the PC shows on its acoustic map. */
data class PcMap(
    val layout: String?,
    val positions: List<MapPosition>,
    /** Where the phone is, as last reported. */
    val active: String?,
    /** Where the PC would like to have the phone next. */
    val wanted: String?,
    val measure: MeasureState,
    /** The position being measured. */
    val measuring: String?,
    /** Length of the current phase. */
    val phaseSeconds: Double,
) {
    companion object {
        /** Reads the shared part of `welcome` and `positions`. */
        fun fromJson(json: JsonObject): PcMap {
            val measure = json.obj("measure")
            return PcMap(
                layout = json.text("layout"),
                positions = json.objects("positions").take(64).mapNotNull { p ->
                    p.text("id")?.let { MapPosition(it, p.double("x"), p.double("y"), p.text("label").orEmpty().take(80), p.flag("measured") == true) }
                },
                active = json.text("position"),
                wanted = json.text("wanted"),
                measure = when (measure?.text("state")) {
                    "ready" -> MeasureState.Ready
                    "settling" -> MeasureState.Settling
                    "measuring" -> MeasureState.Measuring
                    else -> MeasureState.Unavailable
                },
                measuring = measure?.text("id"),
                phaseSeconds = measure?.double("seconds") ?: 0.0,
            )
        }
    }
}
