package io.github.noisetrace.probe.core

import java.io.Closeable
import java.io.File
import java.io.IOException
import java.io.RandomAccessFile
import kotlin.math.roundToInt

/** A stretch without sound from the microphone. The file is silent there, so that its timeline stays true. */
data class Gap(val start: Double, val seconds: Double)

/** Everything known about a recording besides the sound. Stored as `<id>.json` next to `<id>.wav`. */
data class RecordingInfo(
    val id: String,
    val name: String,
    /** Unix time in ms. */
    val startedAt: Long,
    val sampleRate: Int,
    val seconds: Double = 0.0,
    val layout: String? = null,
    val position: String? = null,
    val positionLabel: String? = null,
    /** Microphone path, see [CaptureInfo.source]. */
    val source: String = "",
    val device: String = "",
    val app: String = "",
    val gaps: List<Gap> = emptyList(),
    val complete: Boolean = false,
) {
    fun toJson(): JsonObject = linkedMapOf(
        "version" to 1, "id" to id, "name" to name, "startedAt" to startedAt, "sampleRate" to sampleRate, "seconds" to seconds,
        "layout" to layout, "position" to position, "positionLabel" to positionLabel, "source" to source, "device" to device,
        "app" to app, "gaps" to gaps.map { mapOf("start" to it.start, "seconds" to it.seconds) }, "complete" to complete,
    )

    /** The `file-offer` message for sending the recording to the PC. */
    fun toOffer(bytes: Long, hash: ByteArray): JsonObject = linkedMapOf(
        "type" to "file-offer", "id" to id, "bytes" to bytes, "sha256" to Base64Url.encode(hash), "name" to name,
        "startedAt" to startedAt, "seconds" to seconds, "layout" to layout, "position" to position, "positionLabel" to positionLabel,
        "source" to source, "gaps" to gaps.take(MAX_GAPS_SENT).map { mapOf("start" to it.start, "seconds" to it.seconds) },
    ).filterValues { it != null }

    companion object {
        private const val MAX_GAPS_SENT = 100 // the message must stay below 8 KiB

        fun fromJson(json: JsonObject) = RecordingInfo(
            id = json.text("id") ?: throw JsonException("no id"),
            name = json.text("name").orEmpty(),
            startedAt = json.long("startedAt") ?: 0,
            sampleRate = json.long("sampleRate")?.toInt() ?: throw JsonException("no sample rate"),
            seconds = json.double("seconds") ?: 0.0,
            layout = json.text("layout"),
            position = json.text("position"),
            positionLabel = json.text("positionLabel"),
            source = json.text("source").orEmpty(),
            device = json.text("device").orEmpty(),
            app = json.text("app").orEmpty(),
            gaps = json.objects("gaps").map { Gap(it.double("start") ?: 0.0, it.double("seconds") ?: 0.0) },
            complete = json.flag("complete") == true,
        )
    }
}

/**
 * Writes a mono WAV file with 24 bits per sample: no audible loss against the 32-bit samples of the microphone, and readable by
 * practically every program. The sizes in the header are brought up to date every few seconds, so a recording survives the end
 * of the process.
 */
class WavWriter(file: File, private val sampleRate: Int) : Closeable {
    private val out = RandomAccessFile(file, "rw")
    private var buffer = ByteArray(0)
    private var sinceHeader = 0L

    var frames = 0L
        private set

    /** The format cannot describe more than 4 GiB. */
    val isFull get() = frames >= (0xFFFF_FFFFL - HEADER_BYTES) / BYTES_PER_FRAME - 10L * sampleRate

    init {
        out.setLength(0)
        out.write(header(sampleRate, 0))
    }

    fun write(samples: FloatArray) {
        if (buffer.size < samples.size * BYTES_PER_FRAME) buffer = ByteArray(samples.size * BYTES_PER_FRAME)
        var at = 0
        for (x in samples) {
            val value = (x.toDouble() * 8388608).roundToIntSafe().coerceIn(-8388608, 8388607)
            buffer[at++] = value.toByte()
            buffer[at++] = (value shr 8).toByte()
            buffer[at++] = (value shr 16).toByte()
        }
        out.write(buffer, 0, at)
        advance(samples.size.toLong())
    }

    fun writeSilence(count: Long) {
        val zeros = ByteArray(BYTES_PER_FRAME * 4096)
        var left = count * BYTES_PER_FRAME
        while (left > 0) {
            val part = minOf(left, zeros.size.toLong()).toInt()
            out.write(zeros, 0, part)
            left -= part
        }
        advance(count)
    }

    override fun close() {
        updateHeader()
        out.close()
    }

    private fun advance(count: Long) {
        frames += count
        sinceHeader += count
        if (sinceHeader > 5L * sampleRate) updateHeader()
    }

    private fun updateHeader() {
        out.seek(0)
        out.write(header(sampleRate, frames * BYTES_PER_FRAME))
        out.seek(out.length())
        sinceHeader = 0
    }

    private fun Double.roundToIntSafe() = if (isNaN()) 0 else roundToInt()

    companion object {
        const val HEADER_BYTES = 44
        const val BYTES_PER_FRAME = 3

        private fun header(sampleRate: Int, dataBytes: Long): ByteArray {
            val h = java.nio.ByteBuffer.allocate(HEADER_BYTES).order(java.nio.ByteOrder.LITTLE_ENDIAN)
            h.put("RIFF".toByteArray()).putInt((dataBytes + 36).toInt()).put("WAVEfmt ".toByteArray()).putInt(16)
            h.putShort(1).putShort(1).putInt(sampleRate).putInt(sampleRate * BYTES_PER_FRAME).putShort(BYTES_PER_FRAME.toShort()).putShort(24)
            h.put("data".toByteArray()).putInt(dataBytes.toInt())
            return h.array()
        }

        /** Makes the header of an interrupted recording agree with the length of the file. Returns the number of frames. */
        fun repair(file: File, sampleRate: Int): Long {
            RandomAccessFile(file, "rw").use { f ->
                val frames = maxOf(0, f.length() - HEADER_BYTES) / BYTES_PER_FRAME
                f.setLength(HEADER_BYTES + frames * BYTES_PER_FRAME)
                f.seek(0)
                f.write(header(sampleRate, frames * BYTES_PER_FRAME))
                return frames
            }
        }
    }
}

/** A running recording. Used by the capture thread. */
class RecordingWriter internal constructor(private val store: RecordingStore, private var info: RecordingInfo) {
    private val wav = WavWriter(store.wav(info.id), info.sampleRate)

    val id get() = info.id
    val seconds get() = wav.frames / info.sampleRate.toDouble()
    val isFull get() = wav.isFull

    fun write(samples: FloatArray) = wav.write(samples)

    /** The microphone delivered nothing for this long. */
    fun writeGap(frames: Long) {
        val start = seconds
        val length = frames / info.sampleRate.toDouble()
        val last = info.gaps.lastOrNull()
        val continues = last != null && start - (last.start + last.seconds) < 1e-3
        info = info.copy(gaps = if (continues) info.gaps.dropLast(1) + Gap(last.start, last.seconds + length) else info.gaps + Gap(start, length))
        wav.writeSilence(frames)
        if (!continues) store.save(info)
    }

    fun finish(): RecordingInfo {
        wav.close()
        info = info.copy(seconds = seconds, complete = true)
        store.save(info)
        return info
    }
}

/** The recordings on the phone: one folder in the private storage of the app. */
class RecordingStore(private val folder: File) {
    init {
        folder.mkdirs()
    }

    fun wav(id: String) = File(folder, "$id.wav")
    private fun json(id: String) = File(folder, "$id.json")

    fun start(info: RecordingInfo): RecordingWriter {
        require(ID.matches(info.id))
        save(info)
        return RecordingWriter(this, info)
    }

    /** All recordings, latest first. One that was cut off by the end of the process is put in order; [running] is left alone. */
    fun list(running: String? = null): List<RecordingInfo> = folder.listFiles { f -> f.name.endsWith(".json") }.orEmpty().mapNotNull { file ->
        try {
            val info = RecordingInfo.fromJson(Json.parseObject(file.readText()))
            val sound = wav(info.id)
            when {
                info.id == running || !ID.matches(info.id) || !sound.exists() -> null
                info.complete -> info
                else -> info.copy(seconds = WavWriter.repair(sound, info.sampleRate) / info.sampleRate.toDouble(), complete = true).also(::save)
            }
        } catch (_: JsonException) {
            null
        } catch (_: IOException) {
            null
        }
    }.sortedByDescending { it.startedAt }

    fun rename(id: String, name: String) {
        val info = RecordingInfo.fromJson(Json.parseObject(json(id).readText()))
        save(info.copy(name = name.trim().take(80)))
    }

    fun delete(id: String) {
        json(id).delete()
        wav(id).delete()
    }

    internal fun save(info: RecordingInfo) {
        val temp = File(folder, "${info.id}.tmp")
        temp.writeText(Json.write(info.toJson()))
        if (!temp.renameTo(json(info.id))) { // only Windows refuses to replace a file
            json(info.id).delete()
            temp.renameTo(json(info.id))
        }
    }

    private companion object {
        val ID = Regex("[A-Za-z0-9-]{1,64}")
    }
}
