package io.github.noisetrace.probe

import android.content.Context
import android.os.SystemClock
import io.github.noisetrace.probe.core.CaptureInfo
import java.util.Random
import kotlin.math.PI
import kotlin.math.sin

/**
 * Debug builds only: an artificial signal instead of the microphone, for emulators and automated tests. It declares itself as
 * `test-signal`, and the PC marks everything it receives as simulated data. Switched on with
 * `adb shell settings put global noisetrace_test_signal pure` (a 997 Hz tone) or `demo` (hum, a high tone and noise).
 */
object TestSignal {
    fun create(context: Context): SoundSource? =
        when (android.provider.Settings.Global.getString(context.contentResolver, "noisetrace_test_signal")) {
            "pure" -> Generator { frame, _ -> 0.25 * sin(2 * PI * 997 * frame / RATE) }
            "demo" -> Generator { frame, random ->
                val t = frame / RATE.toDouble()
                val load = 0.5 + 0.5 * sin(2 * PI * t / 9) // the high tone comes and goes like coil whine
                0.012 * sin(2 * PI * 100 * t) + 0.006 * sin(2 * PI * 200 * t) + 0.004 * load * sin(2 * PI * (8120 + 60 * load) * t) + 0.004 * random.nextGaussian()
            }
            else -> null
        }

    private const val RATE = 48_000

    private class Generator(private val signal: (Long, Random) -> Double) : SoundSource {
        override val info = CaptureInfo(RATE, "test-signal", null, null, null)
        override val isSilenced = false
        private val random = Random(1)
        private val start = System.nanoTime()
        private var frame = 0L
        @Volatile private var stopped = false

        override fun read(target: FloatArray): Boolean {
            for (i in target.indices) target[i] = signal(frame + i, random).toFloat()
            frame += target.size
            val due = (start + frame * 1_000_000_000 / RATE - System.nanoTime()) / 1_000_000
            if (due > 0) SystemClock.sleep(due)
            return !stopped
        }

        override fun timestamp() = frame to start + frame * 1_000_000_000 / RATE
        override fun stop() { stopped = true }
        override fun close() = Unit
    }
}
