package io.github.noisetrace.probe.core

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.log10
import kotlin.math.min
import kotlin.math.sin

/** Power spectrum of real blocks of [size] samples (a power of two): Hann window, a full-scale sine reads 1. */
class PowerSpectrum(private val size: Int) {
    private val half = size / 2
    private val window = DoubleArray(size) { 0.5 - 0.5 * cos(2 * PI * it / size) }
    private val cosine = DoubleArray(half) { cos(2 * PI * it / size) }
    private val sine = DoubleArray(half) { sin(2 * PI * it / size) }
    private val re = DoubleArray(half)
    private val im = DoubleArray(half)
    private val scale = 2.0 / window.sum()

    init {
        require(size >= 16 && size and (size - 1) == 0)
    }

    /** Writes size / 2 values; bin k is the frequency k * rate / size. [input] is a ring whose oldest sample is at [start]. */
    fun compute(input: FloatArray, start: Int, power: DoubleArray) {
        // A real transform of n values is a complex one of n / 2, taken apart afterwards.
        for (i in 0 until half) {
            re[i] = input[(start + 2 * i) % size] * window[2 * i]
            im[i] = input[(start + 2 * i + 1) % size] * window[2 * i + 1]
        }
        transform()
        power[0] = square((re[0] + im[0]) * scale / 2)
        for (k in 1 until half) {
            val n = half - k
            val evenRe = (re[k] + re[n]) / 2
            val evenIm = (im[k] - im[n]) / 2
            val oddRe = (im[k] + im[n]) / 2
            val oddIm = (re[n] - re[k]) / 2
            val x = evenRe + cosine[k] * oddRe + sine[k] * oddIm
            val y = evenIm + cosine[k] * oddIm - sine[k] * oddRe
            power[k] = (x * x + y * y) * scale * scale
        }
    }

    private fun transform() {
        var j = 0
        for (i in 1 until half) {
            var bit = half shr 1
            while (j and bit != 0) {
                j = j xor bit
                bit = bit shr 1
            }
            j = j xor bit
            if (i < j) {
                re[i] = re[j].also { re[j] = re[i] }
                im[i] = im[j].also { im[j] = im[i] }
            }
        }
        var length = 2
        while (length <= half) {
            val step = size / length
            for (block in 0 until half step length) {
                for (k in 0 until length / 2) {
                    val c = cosine[k * step]
                    val s = -sine[k * step]
                    val a = block + k
                    val b = a + length / 2
                    val x = re[b] * c - im[b] * s
                    val y = re[b] * s + im[b] * c
                    re[b] = re[a] - x
                    im[b] = im[a] - y
                    re[a] += x
                    im[a] += y
                }
            }
            length *= 2
        }
    }

    private fun square(x: Double) = x * x
}

/** A tone that stands out from its surroundings. */
data class Tone(val hz: Double, val db: Double)

/**
 * The live spectrum: [columns] levels in dBFS between [LOW_HZ] and [HIGH_HZ] on a logarithmic frequency axis, and the
 * strongest clear tone. Fed by one thread; [read] may be called by another.
 */
class LiveSpectrum(private val sampleRate: Int, val columns: Int) {
    private val transform = PowerSpectrum(SIZE)
    private val ring = FloatArray(SIZE)
    private var at = 0
    private var filled = 0
    private val power = DoubleArray(SIZE / 2)
    private val average = DoubleArray(SIZE / 2)
    private val levels = FloatArray(columns) { FLOOR_DB }
    private var tone: Tone? = null
    private var updates = 0L

    fun process(samples: FloatArray) {
        for (x in samples) {
            ring[at] = x
            at = (at + 1) % SIZE
        }
        filled = min(SIZE, filled + samples.size)
        if (filled < SIZE) return
        transform.compute(ring, at, power)
        val alpha = 1 - exp(-samples.size / (AVERAGE_SECONDS * sampleRate))
        for (i in power.indices) average[i] = if (updates == 0L) power[i] else average[i] + (power[i] - average[i]) * alpha
        val found = strongestTone()
        synchronized(this) {
            for (i in 0 until columns) levels[i] = db(columnPower(i)).toFloat()
            tone = found
            updates++
        }
    }

    /** Copies the current levels into [target] and returns how often they have changed so far. */
    fun read(target: FloatArray): Long = synchronized(this) {
        levels.copyInto(target)
        updates
    }

    fun currentTone(): Tone? = synchronized(this) { tone }

    /** Highest power within the column; between two bins where the columns are narrower than the bins. */
    private fun columnPower(column: Int): Double {
        val from = hzOf(column.toDouble() / columns) * SIZE / sampleRate
        val to = hzOf((column + 1.0) / columns) * SIZE / sampleRate
        val first = kotlin.math.ceil(from).toInt()
        val last = min(floor(to).toInt(), average.size - 1)
        if (from >= average.size - 1) return 0.0
        if (first > last) {
            val middle = (from + to) / 2
            val k = floor(middle).toInt()
            val f = middle - k
            return average[k] * (1 - f) + average[min(k + 1, average.size - 1)] * f
        }
        var best = 0.0
        for (k in first..last) if (average[k] > best) best = average[k]
        return best
    }

    private fun strongestTone(): Tone? {
        val low = (LOW_HZ * SIZE / sampleRate).toInt()
        var best = -1
        for (k in low until average.size - AROUND) {
            val p = average[k]
            if (p < MIN_TONE_POWER || (best >= 0 && p <= average[best]) || p < average[k - 1] || p < average[k + 1]) continue
            var sum = 0.0
            var count = 0
            for (n in kotlin.math.max(LOWEST_BIN, k - AROUND)..k + AROUND) {
                if (kotlin.math.abs(n - k) < NEAR) continue
                sum += average[n]
                count++
            }
            if (p > TONE_RATIO * sum / count) best = k
        }
        if (best < 0) return null
        val a = ln(average[best - 1])
        val b = ln(average[best])
        val c = ln(average[best + 1])
        val offset = 0.5 * (a - c) / (a - 2 * b + c)
        return Tone((best + offset) * sampleRate / SIZE, db(exp(b - 0.25 * (a - c) * offset)))
    }

    companion object {
        const val SIZE = 8192
        const val LOW_HZ = 40.0
        const val HIGH_HZ = 20_000.0
        const val FLOOR_DB = -160f
        private const val AVERAGE_SECONDS = 0.35
        private const val LOWEST_BIN = 2         // below that is only drift
        private const val NEAR = 4
        private const val AROUND = 24
        private const val TONE_RATIO = 25.0      // 14 dB above the neighbourhood
        private const val MIN_TONE_POWER = 1e-12 // -120 dBFS

        /** Frequency at [position] (0..1) of the axis. */
        fun hzOf(position: Double) = LOW_HZ * Math.pow(HIGH_HZ / LOW_HZ, position)
        fun positionOf(hz: Double) = log10(hz / LOW_HZ) / log10(HIGH_HZ / LOW_HZ)
    }
}
