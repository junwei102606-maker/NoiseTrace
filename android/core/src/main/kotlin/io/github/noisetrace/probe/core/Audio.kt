package io.github.noisetrace.probe.core

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Random
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.math.roundToLong

/** A piece of recorded sound. [firstFrame] counts captured frames since the microphone was started, [epoch] counts those starts. */
class AudioChunk(
    val epoch: Int,
    val firstFrame: Long,
    val sampleRate: Int,
    /** Phone time (monotonic, ms) when the last frame was captured. */
    val timeMs: Double,
    /** Something is missing before this chunk. */
    var gapBefore: Boolean,
    val samples: FloatArray,
) {
    val seconds get() = samples.size / sampleRate.toDouble()

    /** The binary message of the protocol: 32 bytes of header, then samples. */
    fun encode(epochBase: Long, int16: Boolean, random: Random): ByteArray {
        val out = ByteBuffer.allocate(HEADER_BYTES + samples.size * if (int16) 2 else 4).order(ByteOrder.LITTLE_ENDIAN)
        out.put(1).put(if (int16) 1 else 2).put(1)
        out.put(((if (gapBefore) FLAG_GAP else 0) or (if (int16) FLAG_DITHER else 0)).toByte())
        out.putInt((epochBase + epoch).toInt()).putLong(firstFrame).putInt(samples.size).putInt(sampleRate).putDouble(timeMs)
        if (int16) {
            // Triangular dither keeps quiet tones free of quantisation distortion.
            for (x in samples) out.putShort((x * 32768 + random.nextFloat() - random.nextFloat()).roundToInt().coerceIn(-32768, 32767).toShort())
        } else {
            out.asFloatBuffer().put(samples)
        }
        return out.array()
    }

    private companion object {
        const val HEADER_BYTES = 32
        const val FLAG_GAP = 1
        const val FLAG_DITHER = 2
    }
}

/**
 * The last seconds of sound, sent and unsent. After an interruption the PC says what it has, and sending continues from there.
 * When the buffer is full the oldest chunk goes; if it was never sent, that is counted and marked. Not thread-safe.
 */
class SendQueue(private val capacitySeconds: Double = Protocol.BUFFER_SECONDS) {
    private val chunks = ArrayDeque<AudioChunk>()
    private var cursor = 0
    private var held = 0.0
    private var droppedFrames = 0L

    val hasNext get() = cursor < chunks.size
    val backlogSeconds get() = (cursor until chunks.size).sumOf { chunks[it].seconds }

    /** Returns the seconds of sound that had to be given up for this chunk. */
    fun add(chunk: AudioChunk): Double {
        chunks.addLast(chunk)
        held += chunk.seconds
        var lost = 0.0
        while (held > capacitySeconds && chunks.size > 1) {
            val oldest = chunks.removeFirst()
            held -= oldest.seconds
            if (cursor > 0) {
                cursor--
            } else {
                lost += oldest.seconds
                droppedFrames += oldest.samples.size
                chunks.first().gapBefore = true
            }
        }
        return lost
    }

    fun next(): AudioChunk? = if (hasNext) chunks[cursor++] else null

    /** Frames given up since the last call. */
    fun takeDropped() = droppedFrames.also { droppedFrames = 0 }

    /** Continues with the first chunk that ends after [nextFrame] of [epoch], which is what the PC does not have yet. */
    fun rewind(epoch: Long, nextFrame: Long, epochBase: Long) {
        cursor = chunks.indexOfFirst {
            val own = epochBase + it.epoch
            own > epoch || (own == epoch && it.firstFrame + it.samples.size > nextFrame)
        }.let { if (it < 0) chunks.size else it }
    }

    fun clear() {
        chunks.clear()
        cursor = 0
        held = 0.0
        droppedFrames = 0
    }
}

/** Halves the data rate when the network cannot keep up, and goes back to full resolution after a calm while. */
class FormatPolicy {
    var int16 = false
        private set
    private var previous = 0.0
    private var calmSinceMs = 0.0

    /** Call about once per second. */
    fun update(backlogSeconds: Double, nowMs: Double) {
        if (backlogSeconds > 1.0 && backlogSeconds >= previous) int16 = true
        if (backlogSeconds > 0.2) calmSinceMs = nowMs
        else if (int16 && nowMs - calmSinceMs > 10_000) int16 = false
        previous = backlogSeconds
    }
}

/**
 * Gives every block that is read from the microphone its place on the timeline.
 *
 * The time comes from the time stamps of the audio system ("frame p passed at time t"), which is far better than the moment at which
 * the app got around to reading. If the app is held up for longer than the audio buffer lasts, the system throws sound away
 * without a word. That shows as a lag between capture and reading that stays larger than before; the missing frames are then added
 * to the frame count, so nothing after the hole is stretched or shifted.
 */
class CaptureTimeline(private val sampleRate: Int, private val startNs: Long) {
    private var frames = 0L
    private var baseline = Double.NaN
    private var previousNs = startNs
    private val recent = DoubleArray(WINDOW) { Double.NEGATIVE_INFINITY }
    private var blocks = 0

    class Place(val firstFrame: Long, val endTimeMs: Double, val lostFrames: Long)

    /**
     * @param count frames just read
     * @param nowNs monotonic time after reading
     * @param stampFrame frame position of the audio system's latest time stamp, or null when there is none
     * @param stampNs monotonic time at which that frame was captured
     */
    fun place(count: Int, nowNs: Long, stampFrame: Long?, stampNs: Long): Place {
        val usable = stampFrame != null && stampFrame > 0 && kotlin.math.abs(nowNs - stampNs) < MAX_STAMP_AGE_NS &&
            stampFrame < frames + count + 5L * sampleRate
        val end = frames + count
        fun timeOf(frame: Long): Double =
            if (usable) stampNs + (frame - stampFrame) * 1e9 / sampleRate else startNs + frame * 1e9 / sampleRate

        val lag = (nowNs - timeOf(end)) / 1e9
        // The clocks may drift apart a little when there are no time stamps; the baseline follows slowly.
        baseline = if (baseline.isNaN()) lag else min(baseline + (nowNs - previousNs) / 1e9 * MAX_DRIFT, lag)
        previousNs = nowNs
        recent[blocks++ % WINDOW] = lag
        var lost = 0L
        val excess = recent.min() - baseline
        if (blocks >= WINDOW && excess > MIN_LOSS_SECONDS) {
            lost = (excess * sampleRate).roundToLong()
            for (i in recent.indices) recent[i] -= excess
        }
        val first = frames + lost
        frames = first + count
        val endTime = if (usable) min(timeOf(frames), nowNs.toDouble()) else nowNs.toDouble()
        return Place(first, endTime / 1e6, lost)
    }

    private companion object {
        const val WINDOW = 24                    // about one second of blocks
        const val MIN_LOSS_SECONDS = 0.08
        const val MAX_DRIFT = 2e-4
        const val MAX_STAMP_AGE_NS = 5_000_000_000L
    }
}

/** Level of the sound: a full-scale sine reads 0 dBFS, as on the PC. */
class LevelMeter {
    var levelDb = Double.NaN
        private set
    var peakDb = Double.NaN
        private set
    /** Frames since the last sample that was not exactly zero. Real microphones always have some noise. */
    var silentFrames = 0L
        private set
    private var clippedFramesAgo = Long.MAX_VALUE
    private var power = Double.NaN

    fun isClipping(sampleRate: Int) = clippedFramesAgo < 3L * sampleRate / 2

    fun process(samples: FloatArray, sampleRate: Int) {
        var sum = 0.0
        var squares = 0.0
        var peak = 0f
        for (x in samples) {
            sum += x
            squares += x.toDouble() * x
            peak = max(peak, kotlin.math.abs(x))
        }
        val mean = sum / samples.size
        val now = squares / samples.size - mean * mean
        val alpha = 1 - kotlin.math.exp(-samples.size / (0.125 * sampleRate))
        power = if (power.isNaN()) now else power + (now - power) * alpha
        levelDb = db(2 * power)
        peakDb = db(peak.toDouble() * peak)
        clippedFramesAgo = if (peak >= 0.9995f) 0 else if (clippedFramesAgo == Long.MAX_VALUE) clippedFramesAgo else clippedFramesAgo + samples.size
        silentFrames = if (peak > 0) 0 else silentFrames + samples.size
    }
}

internal fun db(power: Double) = if (power > 1e-16) 10 * kotlin.math.log10(power) else -160.0
