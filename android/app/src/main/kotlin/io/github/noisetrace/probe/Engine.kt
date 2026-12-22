package io.github.noisetrace.probe

import android.app.Application
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.os.Process
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import io.github.noisetrace.probe.core.AudioChunk
import io.github.noisetrace.probe.core.CaptureInfo
import io.github.noisetrace.probe.core.CapturePath
import io.github.noisetrace.probe.core.CaptureTimeline
import io.github.noisetrace.probe.core.CheckStep
import io.github.noisetrace.probe.core.DeviceLayout
import io.github.noisetrace.probe.core.EndReason
import io.github.noisetrace.probe.core.LevelMeter
import io.github.noisetrace.probe.core.LinkState
import io.github.noisetrace.probe.core.LinkStats
import io.github.noisetrace.probe.core.LiveSpectrum
import io.github.noisetrace.probe.core.MapPosition
import io.github.noisetrace.probe.core.PairingLink
import io.github.noisetrace.probe.core.PcAddress
import io.github.noisetrace.probe.core.PcCheck
import io.github.noisetrace.probe.core.PcMap
import io.github.noisetrace.probe.core.ProbeClient
import io.github.noisetrace.probe.core.ProbeListener
import io.github.noisetrace.probe.core.RecordingInfo
import io.github.noisetrace.probe.core.RecordingStore
import io.github.noisetrace.probe.core.RecordingWriter
import io.github.noisetrace.probe.core.Upload
import io.github.noisetrace.probe.core.UploadState
import java.io.File
import java.io.IOException
import java.security.DigestInputStream
import java.security.MessageDigest
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.concurrent.Executors
import kotlin.concurrent.thread

class ProbeApp : Application() {
    val engine by lazy { Engine(this) }
}

sealed interface MicState {
    data object Off : MicState
    data object Starting : MicState
    /** [interrupted]: a call, another app or the user's own switch has taken the microphone away for now. */
    data class On(val info: CaptureInfo, val interrupted: Boolean) : MicState
}

enum class Problem { MicrophoneUnavailable, MicrophoneEnded, StorageFull }

/**
 * Everything the app does, independent of any screen: microphone, recording, connection. Methods are called on the main thread.
 * The properties are Compose state and are set from any thread.
 */
class Engine(private val app: Application) : ProbeListener {
    private val main = Handler(Looper.getMainLooper())
    private val files = Executors.newSingleThreadExecutor { Thread(it, "files") }
    private val settings = Settings(app)
    private val key by lazy { KeystoreKey() }
    val recordings = RecordingStore(File(app.filesDir, "recordings"))
    private val client by lazy { ProbeClient(key, phoneName, userAgent, this) }

    var link by mutableStateOf<LinkState>(LinkState.Idle)
        private set
    var map by mutableStateOf<PcMap?>(null)
        private set
    /** The paired PC, or null. */
    var pc by mutableStateOf(settings.pc)
        private set
    var mic by mutableStateOf<MicState>(MicState.Off)
        private set
    var problem by mutableStateOf<Problem?>(null)
    /** Id of the running recording. */
    var recording by mutableStateOf<String?>(null)
        private set
    var recordedSeconds by mutableDoubleStateOf(0.0)
        private set
    var list by mutableStateOf<List<RecordingInfo>>(emptyList())
        private set
    var upload by mutableStateOf<UploadState?>(null)
        private set
    var layout by mutableStateOf(settings.layout)
        private set
    private var position by mutableStateOf(settings.position)
    var ownPositions by mutableStateOf(settings.ownPositions)
        private set

    /** Of the running microphone; the screen reads them when it draws. */
    @Volatile var spectrum: LiveSpectrum? = null
        private set
    @Volatile var meter: LevelMeter? = null
        private set
    @Volatile private var bufferMs: Int? = null

    val stats: LinkStats get() = client.stats
    private var visible = false
    private var reconnectWhenVisible = false
    @Volatile private var unasked = false
    private var recordWhenOn = false
    private var capture: Capture? = null
    private var epoch = 0

    private val recorderLock = Any()
    private var recorder: RecordingWriter? = null

    init {
        val changes = IntentFilter().apply { addAction(Intent.ACTION_SCREEN_ON); addAction(Intent.ACTION_SCREEN_OFF) }
        ContextCompat.registerReceiver(app, object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) = tellPresence()
        }, changes, ContextCompat.RECEIVER_NOT_EXPORTED)
        refresh()
    }

    // ---------------------------------------------------------------- PC

    val isLinked get() = link is LinkState.Connected || link is LinkState.Reconnecting

    fun connect(scanned: PairingLink) {
        val target = PcAddress(scanned.address, scanned.port, scanned.pin)
        introduce()
        client.connect(target, scanned.token, known = pc?.pin.contentEquals(scanned.pin))
    }

    fun connect() {
        pc?.let { introduce(); client.connect(it, null, known = true) }
    }

    /** When the app is opened. If the PC does not answer, that is no error: the user has not asked for it. */
    fun connectOnce() {
        if (link != LinkState.Idle) return
        unasked = true
        connect()
    }

    fun disconnect() = client.leave()

    /** The next pairing gets a new key, so nothing connects the old one with it. */
    fun forgetPc() {
        client.leave()
        settings.pc = null
        pc = null
        files.execute { key.forget() }
    }

    override fun onLink(state: LinkState) {
        link = if (unasked && state == LinkState.Ended(EndReason.Unreachable)) LinkState.Idle else state
        if (state != LinkState.Connecting) unasked = false
        main.post {
            if (state is LinkState.Ended && check is PcCheck.Running) endCheck(PcCheck.Cancelled)
            settle()
        }
    }

    override fun onMap(map: PcMap?) {
        this.map = map
    }

    override fun onAccepted(pc: PcAddress) {
        settings.pc = pc
        this.pc = pc
    }

    // ---------------------------------------------------------------- position

    /** Positions to choose from: those of the PC while connected, otherwise those of the chosen drawing. */
    val positions: List<MapPosition>
        get() = map?.positions?.takeIf { it.isNotEmpty() } ?: if (layout == "custom") ownPositions else DeviceLayout.find(layout)?.positions.orEmpty()

    val drawing: DeviceLayout?
        get() = DeviceLayout.find(map?.layout ?: layout)

    val currentPosition: MapPosition?
        get() {
            val fromPc = map?.takeIf { it.positions.isNotEmpty() }
            val id = if (fromPc != null) fromPc.active else position
            return positions.firstOrNull { it.id == id }
        }

    fun chooseLayout(id: String) {
        layout = id
        settings.layout = id
        choose(null)
    }

    fun choosePosition(id: String?) {
        if (map?.positions?.isNotEmpty() == true) client.sendPosition(id) else choose(id)
    }

    private fun choose(id: String?) {
        position = id
        settings.position = id
    }

    fun addOwnPosition(x: Double, y: Double, name: String) {
        val number = (ownPositions.mapNotNull { it.id.removePrefix("own-").toIntOrNull() }.maxOrNull() ?: 0) + 1
        ownPositions = ownPositions + MapPosition("own-$number", x, y, name)
        settings.ownPositions = ownPositions
        choose("own-$number")
    }

    fun removeOwnPosition(id: String) {
        ownPositions = ownPositions.filter { it.id != id }
        settings.ownPositions = ownPositions
        if (position == id) choose(null)
    }

    fun measure(id: String) = client.startMeasurement(id)
    fun cancelMeasurement() = client.cancelMeasurement()

    // ---------------------------------------------------------------- validation on the PC

    /** The validation that is running on the PC, or how the last one ended until the user has seen it. */
    var check by mutableStateOf<PcCheck?>(null)
        private set
    /** The microphone was started for the validation and stops with it. */
    private var microphoneForCheck = false
    @Volatile private var paths: List<CapturePath> = emptyList()
    private val takes = RecordingStore(File(app.cacheDir, "check"))
    private var take: Take? = null

    /** The few seconds a validation wants, apart from the recordings of the user: not listed anywhere, and deleted when the PC has them. */
    private class Take(val writer: RecordingWriter, val seconds: Double)

    /** Prepares what a PC may ask about this phone. It is only sent once the PC has accepted the phone and takes part in validations. */
    private fun introduce() {
        tellPresence()
        files.execute {
            if (paths.isEmpty() && capture == null && Phone.mayListen(app)) paths = Microphone.paths(app)
            client.setFacts(Phone.facts(app, paths, bufferMs))
        }
    }

    private fun tellPresence() {
        if (visible || link != LinkState.Idle) client.setPresence(app.getSystemService(PowerManager::class.java).isInteractive, visible)
    }

    override fun onCheck(check: PcCheck) {
        main.post {
            if (check !is PcCheck.Running) return@post endCheck(check)
            if (this.check !is PcCheck.Running) introduce() // settings may have changed since the connection was made
            this.check = check
            if (check.step == CheckStep.Recording) recordForCheck(check.seconds)
        }
    }

    private fun endCheck(state: PcCheck) {
        check = state
        if (microphoneForCheck) stopMicrophone()
    }

    /** The user has read how the validation ended. */
    fun closeCheck() {
        if (check !is PcCheck.Running) check = null
    }

    fun skipStep(step: CheckStep, reason: String) = client.skipStep(step, reason)

    /** The permission has been granted. */
    fun startForCheck() {
        microphoneForCheck = capture == null
        startMicrophone()
    }

    private fun recordForCheck(seconds: Double) {
        val on = mic as? MicState.On
        if (on == null || on.interrupted) return client.skipStep(CheckStep.Recording, "microphone")
        if (synchronized(recorderLock) { take != null }) return // the PC has only repeated its wish after an interruption
        files.execute {
            try {
                takes.delete(TAKE)
                val writer = takes.start(RecordingInfo(TAKE, "", System.currentTimeMillis(), on.info.sampleRate, source = on.info.source, app = BuildConfig.VERSION_NAME))
                synchronized(recorderLock) { take = Take(writer, seconds.coerceIn(1.0, 60.0)) }
            } catch (_: IOException) {
                client.skipStep(CheckStep.Recording, "storage")
            }
        }
    }

    /** On the microphone thread. */
    private inline fun recordTake(write: RecordingWriter.() -> Unit) {
        val finished = synchronized(recorderLock) {
            val current = take ?: return
            val written = try {
                current.writer.write()
                true
            } catch (_: IOException) {
                false
            }
            if (written && current.writer.seconds < current.seconds) return
            take = null
            current.takeIf { written }
        }
        files.execute { sendTake(finished) }
    }

    private fun sendTake(finished: Take?) {
        try {
            if (finished == null) throw IOException("the storage is full")
            val info = finished.writer.finish()
            if (!client.send(uploadOf(takes, info, "", forCheck = true))) takes.delete(TAKE) // the PC sees that nothing comes
        } catch (_: IOException) {
            takes.delete(TAKE)
            client.skipStep(CheckStep.Recording, "storage")
        }
    }

    private fun dropTake() {
        val left = synchronized(recorderLock) { take.also { take = null } } ?: return
        client.skipStep(CheckStep.Recording, "microphone")
        files.execute {
            try {
                left.writer.finish()
            } catch (_: IOException) {
            }
            takes.delete(TAKE)
        }
    }

    // ---------------------------------------------------------------- microphone

    /** The permission has been granted. */
    fun startMicrophone() {
        if (capture != null) return
        problem = null
        mic = MicState.Starting
        capture = Capture(++epoch).also { it.start() }
    }

    /** Also ends a recording. */
    fun stopMicrophone() {
        recordWhenOn = false
        microphoneForCheck = false
        stopRecording()
        dropTake()
        capture?.stop()
        capture = null
        mic = MicState.Off
        bufferMs = null
        client.setCapture(null)
        settle()
    }

    /** Reads the microphone and hands every block to the screen, the recording and the PC. */
    private inner class Capture(private val epoch: Int) {
        @Volatile private var running = true
        @Volatile private var source: SoundSource? = null

        fun start() = thread(name = "microphone") { run() }

        fun stop() {
            running = false
            source?.stop()
        }

        private fun run() {
            Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
            val input = try {
                // Before the microphone is open: afterwards some phones refuse to open a second way.
                if (paths.isEmpty()) paths = Microphone.paths(app)
                TestSignal.create(app) ?: Microphone(app)
            } catch (_: MicrophoneException) {
                ended(Problem.MicrophoneUnavailable)
                return
            } catch (_: SecurityException) {
                ended(Problem.MicrophoneUnavailable)
                return
            }
            input.use {
                source = it
                if (!running) return
                bufferMs = it.bufferMs
                main.post { if (running) { introduce(); mic = MicState.On(it.info, it.isSilenced); client.setCapture(it.info); if (recordWhenOn) record(); settle() } }
                pump(it)
            }
            if (running) ended(Problem.MicrophoneEnded)
        }

        private fun pump(input: SoundSource) {
            val rate = input.info.sampleRate
            val timeline = CaptureTimeline(rate, System.nanoTime())
            val live = LiveSpectrum(rate, SPECTRUM_COLUMNS).also { spectrum = it }
            val level = LevelMeter().also { meter = it }
            val buffer = FloatArray(CHUNK_FRAMES)
            var gap = false
            var silenced = input.isSilenced
            while (running && input.read(buffer)) {
                val stamp = input.timestamp()
                val place = timeline.place(buffer.size, System.nanoTime(), stamp?.first, stamp?.second ?: 0)
                if (place.lostFrames > 0) {
                    gap = true
                    record { writeGap(place.lostFrames) }
                    recordTake { writeGap(place.lostFrames) }
                }
                if (input.isSilenced != silenced) {
                    silenced = !silenced
                    main.post { if (running) mic = MicState.On(input.info, input.isSilenced) }
                }
                if (silenced) { // a hole, not recorded silence
                    gap = true
                    record { writeGap(buffer.size.toLong()) }
                    recordTake { writeGap(buffer.size.toLong()) }
                    continue
                }
                val chunk = AudioChunk(epoch, place.firstFrame, rate, place.endTimeMs, gap, buffer.copyOf())
                gap = false
                client.offer(chunk)
                record { write(chunk.samples) }
                recordTake { write(chunk.samples) }
                level.process(chunk.samples, rate)
                live.process(chunk.samples)
            }
        }

        private fun ended(reason: Problem) {
            main.post {
                if (!running) return@post
                stopMicrophone()
                problem = reason
            }
        }
    }

    // ---------------------------------------------------------------- recording

    /** Starts the microphone first if it is off. The permission has been granted. */
    fun record() {
        recordWhenOn = mic !is MicState.On
        val on = mic as? MicState.On ?: return startMicrophone()
        if (recording != null) return
        val now = Instant.now()
        val place = currentPosition
        val info = RecordingInfo(
            id = "NoiseTrace-" + FILE_TIME.format(now.atZone(ZoneId.systemDefault())), name = "", startedAt = now.toEpochMilli(),
            sampleRate = on.info.sampleRate, layout = (map?.layout ?: layout).takeIf { place != null }, position = place?.id, positionLabel = place?.label,
            source = on.info.source, device = phoneName, app = BuildConfig.VERSION_NAME,
        )
        recordedSeconds = 0.0
        recording = info.id
        files.execute {
            try {
                val writer = recordings.start(info)
                synchronized(recorderLock) { recorder = writer }
            } catch (_: IOException) {
                main.post { recording = null; problem = Problem.StorageFull; settle() }
            }
        }
        settle()
    }

    fun stopRecording() {
        if (recording == null) return
        recording = null
        files.execute {
            val writer = synchronized(recorderLock) { recorder.also { recorder = null } }
            try {
                writer?.finish()
            } catch (_: IOException) {
                problem = Problem.StorageFull // what was written so far is put in order when the list is read
            }
            list = recordings.list()
        }
        settle()
    }

    /** On the microphone thread. */
    private inline fun record(write: RecordingWriter.() -> Unit) {
        synchronized(recorderLock) {
            val writer = recorder ?: return
            try {
                writer.write()
                recordedSeconds = writer.seconds
                if (!writer.isFull) return
            } catch (_: IOException) {
            }
        }
        main.post { stopRecording(); problem = Problem.StorageFull }
    }

    fun refresh() = files.execute { list = recordings.list(running = recording) }

    fun rename(id: String, name: String) = change { recordings.rename(id, name) }

    fun delete(id: String) = change { recordings.delete(id) }

    private fun change(action: () -> Unit) = files.execute {
        try {
            action()
        } catch (_: IOException) {
            problem = Problem.StorageFull
        }
        list = recordings.list(running = recording)
    }

    /** Copies the sound file to a place the user picked. */
    fun export(id: String, target: Uri, done: (Boolean) -> Unit) = files.execute {
        val copied = try {
            app.contentResolver.openOutputStream(target, "wt")!!.use { out -> recordings.wav(id).inputStream().use { it.copyTo(out) } }
            true
        } catch (_: IOException) {
            false
        }
        main.post { done(copied) }
    }

    fun sendToPc(info: RecordingInfo, name: String) {
        if (upload is UploadState.Sending) return
        upload = UploadState.Sending(info.id, 0f)
        files.execute {
            try {
                if (!client.send(uploadOf(recordings, info, name))) upload = UploadState.Failed(info.id, "connection")
            } catch (_: IOException) {
                upload = UploadState.Failed(info.id, "read")
            }
        }
    }

    private fun uploadOf(store: RecordingStore, info: RecordingInfo, name: String, forCheck: Boolean = false): Upload {
        val file = store.wav(info.id)
        val digest = MessageDigest.getInstance("SHA-256")
        DigestInputStream(file.inputStream(), digest).use { input ->
            val buffer = ByteArray(1 shl 16)
            while (input.read(buffer) >= 0) { /* the stream digests what it reads */ }
        }
        val offer = info.copy(name = name).toOffer(file.length(), digest.digest())
        return Upload(info.id, file.length(), if (forCheck) offer + ("check" to true) else offer, file::inputStream)
    }

    override fun onUpload(state: UploadState) {
        if (state.id != TAKE) upload = state
        else if (state !is UploadState.Sending) files.execute { takes.delete(TAKE) }
    }

    // ---------------------------------------------------------------- life in the background

    fun onVisible() {
        visible = true
        if (isLinked) introduce() // the user may come from the settings
        if (reconnectWhenVisible) {
            reconnectWhenVisible = false
            connect()
        }
    }

    fun onHidden() {
        visible = false
        tellPresence()
        settle()
        if (!isLinked || needsService) return
        // Without the service Android soon freezes the app; better to say goodbye than to look like a lost phone.
        reconnectWhenVisible = true
        client.leave()
    }

    /** Sound is being recorded or sent: that goes on with the screen off, with a visible notification. */
    val needsService get() = capture != null && (recording != null || isLinked)

    private fun settle() {
        CaptureService.settle(app, needsService, visible)
        if (!needsService && !visible && capture != null) stopMicrophone() // only the live picture: nobody is looking
    }

    companion object {
        const val SPECTRUM_COLUMNS = 240
        private const val CHUNK_FRAMES = 2048
        private const val TAKE = "validation"
        private val FILE_TIME = DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")

        val phoneName: String = (if (Build.MODEL.startsWith(Build.MANUFACTURER, ignoreCase = true)) Build.MODEL else "${Build.MANUFACTURER} ${Build.MODEL}")
            .replaceFirstChar(Char::uppercase).take(60)

        /** A header field: printable ASCII only. */
        private val userAgent = "NoiseTraceProbe/${BuildConfig.VERSION_NAME} (Android ${Build.VERSION.RELEASE}; ${phoneName.filter { it in ' '..'~' && it !in "();" }})"
    }
}
