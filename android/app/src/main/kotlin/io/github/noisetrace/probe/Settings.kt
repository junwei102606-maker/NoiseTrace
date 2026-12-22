package io.github.noisetrace.probe

import android.content.Context
import androidx.core.content.edit
import io.github.noisetrace.probe.core.Base64Url
import io.github.noisetrace.probe.core.Json
import io.github.noisetrace.probe.core.JsonException
import io.github.noisetrace.probe.core.MapPosition
import io.github.noisetrace.probe.core.PcAddress
import io.github.noisetrace.probe.core.double
import io.github.noisetrace.probe.core.objects
import io.github.noisetrace.probe.core.text

/** What the app remembers. Nothing here is secret: the key of the phone is in the Keystore, the pin is a public value. */
class Settings(context: Context) {
    private val store = context.getSharedPreferences("probe", Context.MODE_PRIVATE)

    /** The paired PC, or null. */
    var pc: PcAddress?
        get() {
            val pin = Base64Url.decode(store.getString("pc.pin", null), 32) ?: return null
            return PcAddress(store.getString("pc.address", null) ?: return null, store.getInt("pc.port", 0), pin)
        }
        set(value) = store.edit {
            if (value == null) {
                remove("pc.address"); remove("pc.port"); remove("pc.pin")
            } else {
                putString("pc.address", value.address)
                putInt("pc.port", value.port)
                putString("pc.pin", Base64Url.encode(value.pin))
            }
        }

    /** Device drawing and position used for recordings without a PC. */
    var layout: String
        get() = store.getString("layout", null) ?: "tower"
        set(value) = store.edit { putString("layout", value) }

    var position: String?
        get() = store.getString("position", null)
        set(value) = store.edit { putString("position", value) }

    var ownPositions: List<MapPosition>
        get() = try {
            store.getString("own", null)?.let { json ->
                Json.parseObject(json).objects("positions").mapNotNull { p -> p.text("id")?.let { MapPosition(it, p.double("x"), p.double("y"), p.text("label")) } }
            }.orEmpty()
        } catch (_: JsonException) {
            emptyList()
        }
        set(value) = store.edit {
            putString("own", Json.write(mapOf("positions" to value.map { mapOf("id" to it.id, "x" to it.x, "y" to it.y, "label" to it.label) })))
        }
}
