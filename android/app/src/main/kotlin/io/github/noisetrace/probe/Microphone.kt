package io.github.noisetrace.probe

import android.annotation.SuppressLint
import android.content.Context
import android.media.AudioDeviceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioRecord
import android.media.AudioRecordingConfiguration
import android.media.AudioTimestamp
import android.media.MediaRecorder
import android.media.audiofx.AcousticEchoCanceler
import android.media.audiofx.AudioEffect
import android.media.audiofx.AutomaticGainControl
import android.media.audiofx.NoiseSuppressor
import android.os.Build
import io.github.noisetrace.probe.core.CaptureInfo
import io.github.noisetrace.probe.core.CapturePath
import java.io.Closeable
import java.util.UUID

/** Where blocks of sound come from. One thread reads. */
interface SoundSource : Closeable {
    val info: CaptureInfo

    /** How much sound fits into the buffer of the system, or null when there is none. */
    val bufferMs: Int? get() = null

    /** The system gives the microphone to somebody else or the user switched it off: what arrives now is made-up silence. */
    val isSilenced: Boolean

    /** Fills [target] completely, waiting as long as that takes. Returns false when the source has ended. */
    fun read(target: FloatArray): Boolean

    /** The latest time stamp: a frame position and the monotonic time (ns) at which it was captured, or null. */
    fun timestamp(): Pair<Long, Long>?

    /** Makes a waiting [read] return. May be called by any thread. */
    fun stop()
}

class MicrophoneException(message: String) : Exception(message)

/**
 * The microphone with as little processing as the phone allows: the unprocessed path if the phone has one, otherwise the path for
 * speech recognition, which by the rules of Android has neither noise suppression nor automatic gain. 48 kHz, mono, 32-bit float
 * where possible.
 */
class Microphone @SuppressLint("MissingPermission") constructor(context: Context) : SoundSource {
    private val manager = context.getSystemService(AudioManager::class.java)
    private val record: AudioRecord
    private val effects = mutableListOf<AudioEffect>()
    private val stamp = AudioTimestamp()
    private var shorts: ShortArray? = null
    private var silenceCallback: Any? = null
    @Volatile private var stopped = false

    @Volatile override var isSilenced = false
        private set

    override val info: CaptureInfo

    init {
        var opened: AudioRecord? = null
        var name = ""
        search@ for ((source, sourceName) in sources(manager)) {
            for (rate in RATES) {
                for (encoding in ENCODINGS) {
                    opened = open(source, rate, encoding) ?: continue
                    name = sourceName
                    break@search
                }
            }
        }
        record = opened ?: throw MicrophoneException("no microphone could be opened")
        if (record.audioFormat == AudioFormat.ENCODING_PCM_16BIT) shorts = ShortArray(0)
        preferBuiltIn()

        val session = record.audioSessionId
        val echo = switchOff(AcousticEchoCanceler.isAvailable()) { AcousticEchoCanceler.create(session) }
        val noise = switchOff(NoiseSuppressor.isAvailable()) { NoiseSuppressor.create(session) }
        val gain = switchOff(AutomaticGainControl.isAvailable()) { AutomaticGainControl.create(session) }

        record.startRecording()
        if (record.recordingState != AudioRecord.RECORDSTATE_RECORDING) {
            close()
            throw MicrophoneException("the microphone did not start")
        }
        if (Build.VERSION.SDK_INT >= 29) watchSilence()
        info = CaptureInfo(record.sampleRate, name, active(AudioEffect.EFFECT_TYPE_AEC, echo), active(AudioEffect.EFFECT_TYPE_NS, noise), active(AudioEffect.EFFECT_TYPE_AGC, gain))
    }

    override val bufferMs get() = (record.bufferSizeInFrames * 1000L / record.sampleRate).toInt()

    /** A headset lying on the table is not what the user points at the PC. A USB microphone is connected on purpose. */
    private fun preferBuiltIn() {
        val devices = manager.getDevices(AudioManager.GET_DEVICES_INPUTS)
        if (devices.any { it.type == AudioDeviceInfo.TYPE_USB_DEVICE || it.type == AudioDeviceInfo.TYPE_USB_HEADSET }) return
        devices.firstOrNull { it.type == AudioDeviceInfo.TYPE_BUILTIN_MIC }?.let { record.preferredDevice = it }
    }

    /** Null when the phone has no such effect to switch. */
    private fun switchOff(available: Boolean, create: () -> AudioEffect?): Boolean? {
        if (!available) return null
        val effect = try {
            create()
        } catch (_: RuntimeException) {
            null
        } ?: return null
        effects += effect
        if (effect.enabled) effect.enabled = false
        return effect.enabled
    }

    /** What the system says is really applied counts more than our own switch. */
    private fun active(type: UUID, switched: Boolean?): Boolean? {
        if (Build.VERSION.SDK_INT < 29) return switched
        val configuration = record.activeRecordingConfiguration ?: return switched
        return (configuration.effects + configuration.clientEffects).any { it.type == type } && switched != false
    }

    private fun watchSilence() {
        if (Build.VERSION.SDK_INT < 29) return
        isSilenced = record.activeRecordingConfiguration?.isClientSilenced == true
        val callback = object : AudioManager.AudioRecordingCallback() {
            override fun onRecordingConfigChanged(configs: List<AudioRecordingConfiguration>) {
                configs.firstOrNull { it.clientAudioSessionId == record.audioSessionId }?.let { isSilenced = it.isClientSilenced }
            }
        }
        record.registerAudioRecordingCallback({ it.run() }, callback)
        silenceCallback = callback
    }

    override fun read(target: FloatArray): Boolean {
        val integers = shorts
        if (integers == null) {
            var at = 0
            while (at < target.size) {
                val count = record.read(target, at, target.size - at, AudioRecord.READ_BLOCKING)
                if (count <= 0 || stopped) return false
                at += count
            }
            return true
        }
        val buffer = if (integers.size == target.size) integers else ShortArray(target.size).also { shorts = it }
        var at = 0
        while (at < buffer.size) {
            val count = record.read(buffer, at, buffer.size - at, AudioRecord.READ_BLOCKING)
            if (count <= 0 || stopped) return false
            at += count
        }
        for (i in target.indices) target[i] = buffer[i] / 32768f
        return true
    }

    override fun timestamp(): Pair<Long, Long>? =
        if (record.getTimestamp(stamp, AudioTimestamp.TIMEBASE_MONOTONIC) == AudioRecord.SUCCESS) stamp.framePosition to stamp.nanoTime else null

    override fun stop() {
        stopped = true
        try {
            record.stop()
        } catch (_: IllegalStateException) {
        }
    }

    override fun close() {
        if (Build.VERSION.SDK_INT >= 29) (silenceCallback as? AudioManager.AudioRecordingCallback)?.let(record::unregisterAudioRecordingCallback)
        effects.forEach(AudioEffect::release)
        record.release()
    }

    companion object {
        private val RATES = intArrayOf(48_000, 44_100)
        private val ENCODINGS = intArrayOf(AudioFormat.ENCODING_PCM_FLOAT, AudioFormat.ENCODING_PCM_16BIT)

        /** Best first. The unprocessed path only when the phone says that it has one: asked for without that, Android quietly gives another. */
        private fun sources(manager: AudioManager) = buildList {
            if (manager.getProperty(AudioManager.PROPERTY_SUPPORT_AUDIO_SOURCE_UNPROCESSED) == "true") add(MediaRecorder.AudioSource.UNPROCESSED to "unprocessed")
            add(MediaRecorder.AudioSource.VOICE_RECOGNITION to "voice-recognition")
            add(MediaRecorder.AudioSource.MIC to "mic")
        }

        /** Which ways to the microphone this phone really opens. Nothing is listened to: opening alone does not start the microphone. */
        fun paths(context: Context): List<CapturePath> = sources(context.getSystemService(AudioManager::class.java)).mapNotNull { (source, name) ->
            RATES.filter { rate -> ENCODINGS.any { open(source, rate, it)?.also(AudioRecord::release) != null } }.takeIf { it.isNotEmpty() }?.let { CapturePath(name, it) }
        }

        @SuppressLint("MissingPermission") // the caller has checked it
        private fun open(source: Int, rate: Int, encoding: Int): AudioRecord? {
            val smallest = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO, encoding)
            if (smallest <= 0) return null
            return try {
                val format = AudioFormat.Builder().setSampleRate(rate).setChannelMask(AudioFormat.CHANNEL_IN_MONO).setEncoding(encoding).build()
                // Two seconds, so that a busy phone does not lose sound. This does not add delay.
                AudioRecord.Builder().setAudioSource(source).setAudioFormat(format).setBufferSizeInBytes(maxOf(smallest, 2 * rate * 4)).build()
                    .takeIf { it.state == AudioRecord.STATE_INITIALIZED }
            } catch (_: UnsupportedOperationException) {
                null
            } catch (_: IllegalArgumentException) {
                null
            }
        }
    }
}
