package io.github.noisetrace.probe

import android.content.Context

/** Only debug builds have an artificial signal. Here the microphone is the only source. */
object TestSignal {
    fun create(@Suppress("UNUSED_PARAMETER") context: Context): SoundSource? = null
}
