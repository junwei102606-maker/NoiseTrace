package io.github.noisetrace.probe.core

import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.cert.CertificateExpiredException
import java.security.cert.CertificateNotYetValidException
import java.util.Random
import java.util.concurrent.TimeUnit
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.thread
import kotlin.concurrent.withLock

/** Where the PC is and how it is recognised. */
class PcAddress(val address: String, val port: Int, val pin: ByteArray)

/** Why a connection is over. Everything except [Left] deserves an explanation on the screen. */
enum class EndReason {
    Left, Disconnected, ServerStopping, Rejected, Timeout, Expired, AuthFailed, Busy, Locked, Superseded, Unsupported, Protocol,
    /** The PC does not know this phone (any more): a new code is needed. */
    UnknownDevice,
    /** Somebody else answers at the address of the PC, or the PC got a new identity. */
    WrongPc,
    /** The certificate is not valid at the date this phone believes it is. */
    WrongDate,
    Unreachable;

    companion object {
        fun ofBye(reason: String?) = when (reason) {
            "disconnected" -> Disconnected
            "server-stopping" -> ServerStopping
            "rejected" -> Rejected
            "timeout" -> Timeout
            "expired" -> Expired
            "auth-failed" -> AuthFailed
            "busy" -> Busy
            "locked" -> Locked
            "superseded" -> Superseded
            "unsupported" -> Unsupported
            "unknown-device", "revoked" -> UnknownDevice
            else -> Protocol
        }
    }
}

sealed interface LinkState {
    data object Idle : LinkState
    data object Connecting : LinkState
    /** Both sides show [code]; the user of the PC has to confirm it. */
    data class Awaiting(val code: String) : LinkState
    data object Connected : LinkState
    /** The connection dropped; sound is kept for a while and the phone keeps trying. */
    data object Reconnecting : LinkState
    data class Ended(val reason: EndReason) : LinkState {
        /** The technical cause, for people who want to know. Not part of what makes two states equal. */
        var detail: String? = null
            internal set
    }
}

/** What this phone delivers. Unknown processing flags are null. */
data class CaptureInfo(
    val sampleRate: Int,
    /** `unprocessed`, `voice-recognition`, `mic` or `test-signal`. */
    val source: String,
    val echoCancellation: Boolean?,
    val noiseSuppression: Boolean?,
    val autoGainControl: Boolean?,
)

data class LinkStats(val sentSeconds: Double = 0.0, val lostSeconds: Double = 0.0, val reconnects: Int = 0, val int16: Boolean = false, val backlogSeconds: Double = 0.0)

/** A recording to be sent. [offer] is the `file-offer` message. */
class Upload(val id: String, val bytes: Long, val offer: JsonObject, val open: () -> InputStream)

sealed interface UploadState {
    val id: String

    data class Sending(override val id: String, val fraction: Float) : UploadState
    data class Done(override val id: String) : UploadState
    /** [reason] as in the protocol (`disabled`, `no-space`, ...), or `read` when the file could not be read. */
    data class Failed(override val id: String, val reason: String) : UploadState
}

/** Called on the threads of the client; return quickly. */
interface ProbeListener {
    fun onLink(state: LinkState)
    fun onMap(map: PcMap?)
    /** The PC has accepted this phone, now or earlier. From here on it can be reached at this address without a new code. */
    fun onAccepted(pc: PcAddress)
    fun onUpload(state: UploadState)
    /** The PC runs a validation in which this phone takes part, or has just ended it. */
    fun onCheck(check: PcCheck) = Unit
}

/**
 * The connection to one PC: TLS with the pinned key, handshake, sound, positions, recordings, and coming back after an interruption.
 * See docs/PROBE_PROTOCOL.md. All methods may be called from any thread and never wait for the network.
 */
class ProbeClient(
    private val key: DeviceKey,
    private val phoneName: String,
    private val userAgent: String,
    private val listener: ProbeListener,
    private val nowMs: () -> Double = { System.nanoTime() / 1e6 },
    private val newSocket: () -> Socket = ::Socket,
) {
    private val clockId = Base64Url.encode(randomBytes(12)) // names the timeline of nowMs
    private val lock = ReentrantLock()
    private val changed = lock.newCondition()
    private var link: Link? = null

    private var capture: CaptureInfo? = null
    private var upload: Upload? = null
    private var facts: PhoneFacts? = null
    private var screenOn = true
    private var visible = true
    private var statistics = LinkStats()

    val stats: LinkStats get() = lock.withLock { statistics.copy(backlogSeconds = link?.queue?.backlogSeconds ?: 0.0) }

    /**
     * Connects to a PC. With [known] the phone identifies itself with its key; with a [token] it pairs. With both, a PC that has
     * forgotten this phone is asked again with the token. Replaces an existing connection.
     */
    fun connect(pc: PcAddress, token: ByteArray?, known: Boolean) = lock.withLock {
        require(token != null || known)
        link?.leave()
        statistics = LinkStats()
        link = Link(pc, token, known).also { it.start() }
    }

    fun leave() = lock.withLock { link?.leave() }

    /** What the microphone delivers, or null while it is off. */
    fun setCapture(info: CaptureInfo?) = lock.withLock {
        capture = info
        link?.announceCapture()
    }

    /** What the PC may know about this phone in a validation. Sent only to a PC that has accepted this phone and asks for it. */
    fun setFacts(value: PhoneFacts): Unit = lock.withLock {
        if (value == facts) return
        facts = value
        link?.introduce() ?: Unit
    }

    /** Whether the screen is on and whether the app is the one the user sees. */
    fun setPresence(screenOn: Boolean, visible: Boolean): Unit = lock.withLock {
        if (this.screenOn == screenOn && this.visible == visible) return
        this.screenOn = screenOn
        this.visible = visible
        link?.announceState() ?: Unit
    }

    /** The phone will not do [step]. [reason]: `user`, `denied`, `microphone` or `storage`. */
    fun skipStep(step: CheckStep, reason: String): Unit = lock.withLock { link?.post(mapOf("type" to "check-skip", "step" to step.id, "reason" to reason)) ?: Unit }

    /** Hands over a chunk. It is sent, kept for an interruption, or ignored when no PC has accepted this phone. */
    fun offer(chunk: AudioChunk) = lock.withLock { link?.offer(chunk) }

    fun sendPosition(id: String?) = lock.withLock { link?.post(mapOf("type" to "position", "id" to id)) }

    fun startMeasurement(id: String) = lock.withLock { link?.post(mapOf("type" to "measure", "start" to true, "id" to id)) }

    fun cancelMeasurement() = lock.withLock { link?.post(mapOf("type" to "measure", "start" to false)) }

    /** Sends a recording. After an interruption it starts again from the beginning. Returns false while another one is on its way. */
    fun send(file: Upload): Boolean = lock.withLock {
        val current = link
        if (upload != null || current == null || !current.accepted) return false
        upload = file
        current.offerUpload()
        true
    }

    private class Bye(val reason: EndReason) : Exception()

    private inner class Link(private val pc: PcAddress, private val token: ByteArray?, private var known: Boolean) {
        val queue = SendQueue()
        /** The user of the PC has accepted this phone, now or earlier. */
        var accepted = false
            private set

        // Guarded by the lock of the client.
        private val outbox = ArrayDeque<JsonObject>()
        private var leaving = false
        private var ready = false              // the handshake of the current connection is done
        private var socket: Socket? = null
        private val format = FormatPolicy()
        private var formatCheckedAt = 0.0
        private var epochBase = 0L
        private var session: String? = null
        private var filesAllowed = false
        private var knowsChecks = false         // the PC understands the messages for a validation
        private var testBytes = 0L              // meaningless data the PC still wants, to measure the speed
        private var stream: InputStream? = null // of the upload the PC has accepted
        private var sentBytes = 0L
        private var map: PcMap? = null
        private var announced = false
        private var recognised = false          // the right PC has answered

        fun start() = thread(name = "probe-link", isDaemon = true) { run() }

        /** Says goodbye if there is a connection; the thread ends by itself. */
        fun leave() {
            if (leaving) return
            leaving = true
            if (ready) outbox.addLast(mapOf("type" to "bye"))
            changed.signalAll()
            val open = socket
            val wait = if (ready) 1000L else 0L
            if (open != null) thread(name = "probe-close", isDaemon = true) {
                Thread.sleep(wait) // time for the goodbye
                open.closeQuietly()
            }
        }

        fun post(message: JsonObject) {
            if (!ready || !accepted) return
            outbox.addLast(message)
            changed.signalAll()
        }

        fun announceCapture() {
            if (!ready) return
            capture?.let {
                outbox.addLast(
                    mapOf(
                        "type" to "capture", "sampleRate" to it.sampleRate, "channelCount" to 1, "echoCancellation" to it.echoCancellation,
                        "noiseSuppression" to it.noiseSuppression, "autoGainControl" to it.autoGainControl, "source" to it.source,
                    ).filterValues { value -> value != null }
                )
            }
            announceState()
        }

        fun announceState() {
            if (!ready) return
            val state = linkedMapOf<String, Any?>("type" to "status", "state" to if (capture != null) "capturing" else "idle", "hidden" to false)
            if (knowsChecks && accepted) {
                state["screen"] = screenOn
                state["visible"] = visible
            }
            outbox.addLast(state)
            changed.signalAll()
        }

        fun introduce() {
            if (!ready || !accepted || !knowsChecks) return
            facts?.let { outbox.addLast(it.toJson()) }
            changed.signalAll()
        }

        fun offer(chunk: AudioChunk) {
            if (!accepted || leaving) return // nothing is kept or sent before the PC user has agreed
            val lost = queue.add(chunk)
            if (lost > 0) statistics = statistics.copy(lostSeconds = statistics.lostSeconds + lost)
            val now = nowMs()
            if (now - formatCheckedAt > 1000) {
                formatCheckedAt = now
                if (ready) format.update(queue.backlogSeconds, now)
                statistics = statistics.copy(int16 = format.int16)
            }
            changed.signalAll()
        }

        fun offerUpload() {
            val file = upload ?: return
            if (!ready) return
            if (!filesAllowed) {
                upload = null
                thread(isDaemon = true) { listener.onUpload(UploadState.Failed(file.id, "disabled")) }
                return
            }
            outbox.addLast(file.offer)
            changed.signalAll()
        }

        private fun run() {
            listener.onLink(LinkState.Connecting)
            var lostAt = 0.0
            var attempt = 0
            var reason: EndReason
            var detail: String? = null
            while (true) {
                var connected = false
                reason = try {
                    connection { connected = true }
                    EndReason.Unreachable // it was lost
                } catch (bye: Bye) {
                    bye.reason
                } catch (e: IOException) {
                    detail = e.causes().last().let { "${it::class.java.simpleName}: ${it.message}" }
                    reasonOf(e)
                } catch (_: JsonException) {
                    EndReason.Protocol
                }
                lock.withLock { closeConnection() }
                if (lock.withLock { leaving }) { reason = EndReason.Left; break }
                if (reason == EndReason.UnknownDevice && known && token != null && !connected) {
                    known = false // the PC has forgotten this phone, but there is a fresh code
                    continue
                }
                val welcomed = lock.withLock { accepted }
                val temporary = reason == EndReason.Unreachable || (reason == EndReason.Expired && known)
                if (!temporary || !welcomed) {
                    if (reason == EndReason.Unreachable && session != null) reason = EndReason.Expired // lost before it was accepted
                    else if (reason == EndReason.Unreachable && recognised) reason = EndReason.Protocol // it was reached, but hung up
                    break
                }

                val now = nowMs()
                if (connected || lostAt == 0.0) {
                    lostAt = now
                    attempt = 0
                    listener.onLink(LinkState.Reconnecting)
                }
                if (now - lostAt > GIVE_UP_MS) break
                val delay = RETRY_DELAYS_MS.getOrElse(attempt++) { if (now - lostAt < FAST_RETRY_MS) RETRY_DELAYS_MS.last() else SLOW_RETRY_MS }
                lock.withLock { if (!leaving) changed.await(delay, TimeUnit.MILLISECONDS) }
            }

            val failed = lock.withLock {
                queue.clear()
                accepted = false
                if (link !== this) return // replaced by another connection, which speaks for itself
                link = null
                upload.also { upload = null }
            }
            if (failed != null) listener.onUpload(UploadState.Failed(failed.id, "connection"))
            listener.onMap(null)
            listener.onLink(LinkState.Ended(reason).also { it.detail = detail })
        }

        private fun reasonOf(e: IOException) = when {
            e.causes().any { it is PinMismatchException } -> EndReason.WrongPc
            e.causes().any { it is CertificateExpiredException || it is CertificateNotYetValidException } -> EndReason.WrongDate
            else -> EndReason.Unreachable
        }

        /** One connection from TCP to its end. Throws [Bye] when the PC ended it, returns or throws [IOException] when it was lost. */
        private fun connection(onWelcome: () -> Unit) {
            key.publicKey // made on first use, which takes a moment; not while the PC is waiting
            val tcp = newSocket()
            lock.withLock { if (leaving) return else socket = tcp }
            tcp.tcpNoDelay = true
            tcp.soTimeout = HANDSHAKE_TIMEOUT_MS
            tcp.connect(InetSocketAddress(pc.address, pc.port), CONNECT_TIMEOUT_MS)
            val tls = PinnedTls.handshake(tcp, pc.address, pc.port, pc.pin)
            lock.withLock { socket = tls }
            recognised = true
            val authority = if (pc.port == 443) pc.address else "${pc.address}:${pc.port}"
            val ws = WebSocket.open(tls, authority, Protocol.SUB_PROTOCOL, userAgent)
            val code = authenticate(ws, PinnedTls.presentedPin(tls))
            tls.soTimeout = SILENCE_TIMEOUT_MS // the PC pings every two seconds
            onWelcome()
            if (code == null && !announced) listener.onAccepted(pc)
            announced = true

            val sender = thread(name = "probe-send", isDaemon = true) {
                try {
                    sendLoop(ws)
                } catch (_: IOException) {
                    ws.close() // the receiving side notices and decides what follows
                }
            }
            try {
                if (code != null) listener.onLink(LinkState.Awaiting(code)) else listener.onLink(LinkState.Connected)
                while (true) handle(ws, Json.parseObject(ws.receiveStamped() ?: return))
            } finally {
                lock.withLock {
                    ready = false
                    changed.signalAll()
                }
                ws.close()
                sender.join(SENDER_JOIN_MS)
            }
        }

        private var receivedAt = 0.0
        private fun WebSocket.receiveStamped() = receive().also { receivedAt = nowMs() }

        private fun expect(ws: WebSocket, type: String): JsonObject {
            while (true) {
                val message = Json.parseObject(ws.receive() ?: throw IOException("closed during the handshake"))
                when (message.text("type")) {
                    type -> return message
                    "bye" -> throw Bye(EndReason.ofBye(message.text("reason")))
                }
            }
        }

        /** Returns the code to compare, or null when the PC knows this phone. */
        private fun authenticate(ws: WebSocket, presentedPin: ByteArray): String? {
            val pairing = !known
            val clientNonce = randomBytes(Protocol.NONCE_BYTES)
            ws.send(
                Json.write(
                    mapOf(
                        "type" to "hello", "proto" to Protocol.VERSION, "mode" to if (pairing) "pair" else "device",
                        "nonce" to Base64Url.encode(clientNonce), "device" to Base64Url.encode(sha256(key.publicKey)), "clock" to clockId,
                    )
                )
            )
            val serverNonce = Base64Url.decode(expect(ws, "challenge").text("nonce"), Protocol.NONCE_BYTES) ?: throw Bye(EndReason.Protocol)
            val handshake = Handshake(key, presentedPin, serverNonce, clientNonce)
            val auth = linkedMapOf<String, Any?>("type" to "auth", "sig" to Base64Url.encode(handshake.signature()))
            if (pairing) {
                auth["mac"] = Base64Url.encode(handshake.tokenProof(token!!))
                auth["key"] = Base64Url.encode(key.publicKey)
                auth["name"] = phoneName
            }
            ws.send(Json.write(auth))
            val welcome = expect(ws, "welcome")
            if (pairing && !handshake.isServerProof(token!!, Base64Url.decode(welcome.text("proof"), 32))) throw Bye(EndReason.WrongPc)
            val confirmed = welcome.flag("confirmed") == true

            lock.withLock {
                val id = welcome.text("session")
                val epoch = welcome.long("epoch")
                val nextFrame = welcome.long("nextFrame")
                if (id != null && id == session) {
                    statistics = statistics.copy(reconnects = statistics.reconnects + 1)
                    if (epoch != null && nextFrame != null) queue.rewind(epoch, nextFrame, epochBase)
                } else {
                    // A session this process does not know: older sound means nothing to the PC, and its frame counter goes on above ours.
                    queue.clear()
                    if (epoch != null) epochBase = epoch
                    session = id
                }
                filesAllowed = welcome.flag("files") == true
                knowsChecks = (welcome.long("check") ?: 0) >= 1
                testBytes = 0
                outbox.clear()
                accepted = confirmed
                ready = true
                introduce()
                announceCapture()
                if (confirmed) offerUpload()
                map = PcMap.fromJson(welcome)
            }
            listener.onMap(map)
            return if (confirmed) null else handshake.confirmCode(token ?: throw Bye(EndReason.Protocol))
        }

        private fun handle(ws: WebSocket, message: JsonObject) {
            when (message.text("type")) {
                "ping" -> {
                    val received = receivedAt
                    ws.send { Json.write(mapOf("type" to "pong", "id" to message.long("id"), "t2" to received, "t3" to nowMs())) }
                }
                "confirmed" -> {
                    lock.withLock {
                        accepted = true
                        introduce()
                        announceState()
                    }
                    known = true
                    listener.onAccepted(pc)
                    listener.onLink(LinkState.Connected)
                }
                "positions" -> {
                    map = PcMap.fromJson(message)
                    listener.onMap(map)
                }
                "position" -> {
                    map = map?.copy(active = message.text("id"))
                    listener.onMap(map)
                }
                "check" -> PcCheck.fromJson(message)?.let(listener::onCheck)
                "check-data" -> lock.withLock {
                    testBytes = if (accepted) (message.long("bytes") ?: 0).coerceIn(0, Protocol.MAX_TEST_BYTES) else 0
                    changed.signalAll()
                }
                "file-accept" -> lock.withLock {
                    val file = upload
                    if (file != null && file.id == message.text("id")) {
                        stream = try {
                            file.open()
                        } catch (_: IOException) {
                            outbox.addLast(mapOf("type" to "file-cancel"))
                            finishUpload(UploadState.Failed(file.id, "read"))
                            null
                        }
                        sentBytes = 0
                        changed.signalAll()
                    }
                }
                "file-done" -> lock.withLock { upload?.let { if (it.id == message.text("id")) finishUpload(UploadState.Done(it.id)) } }
                "file-refuse" -> lock.withLock {
                    upload?.let { if (it.id == message.text("id")) finishUpload(UploadState.Failed(it.id, message.text("reason").orEmpty())) }
                }
                "bye" -> throw Bye(EndReason.ofBye(message.text("reason")))
            }
        }

        private fun finishUpload(state: UploadState) {
            closeStream()
            upload = null
            thread(isDaemon = true) { listener.onUpload(state) } // not while the lock is held
        }

        private fun closeStream() {
            stream?.closeQuietly()
            stream = null
        }

        private fun closeConnection() {
            ready = false
            closeStream()
            socket?.closeQuietly()
            socket = null
        }

        /** Messages first, then sound, then a recording, and test data only when nothing else is waiting. */
        private fun sendLoop(ws: WebSocket) {
            val random = Random()
            val fileBuffer = ByteArray(Protocol.FILE_CHUNK_BYTES)
            val testMessage = ByteArray(FILE_HEADER_BYTES + Protocol.FILE_CHUNK_BYTES).also { it[0] = 3 }
            while (true) {
                var message: JsonObject? = null
                var chunk: AudioChunk? = null
                var dropped = 0L
                var file: InputStream? = null
                var int16 = false
                var test = 0
                lock.withLock {
                    while (ready && outbox.isEmpty() && !(accepted && queue.hasNext) && stream == null && testBytes == 0L) changed.await()
                    if (!ready) return
                    message = outbox.removeFirstOrNull()
                    if (message == null) {
                        chunk = queue.next()
                        if (chunk != null) {
                            dropped = queue.takeDropped()
                            int16 = format.int16
                            statistics = statistics.copy(sentSeconds = statistics.sentSeconds + chunk.seconds)
                        } else {
                            file = stream
                            if (file == null) {
                                test = minOf(testBytes, Protocol.FILE_CHUNK_BYTES.toLong()).toInt()
                                testBytes -= test
                            }
                        }
                    }
                }
                message?.let {
                    ws.send(Json.write(it))
                    if (it["type"] == "bye") ws.sendClose()
                }
                chunk?.let {
                    if (dropped > 0) ws.send(Json.write(mapOf("type" to "gap", "frames" to dropped, "reason" to "overflow")))
                    ws.send(it.encode(epochBase, int16, random))
                }
                file?.let { sendFilePart(ws, it, fileBuffer) }
                if (test > 0) ws.send(if (test == Protocol.FILE_CHUNK_BYTES) testMessage else testMessage.copyOf(FILE_HEADER_BYTES + test))
            }
        }

        private fun sendFilePart(ws: WebSocket, input: InputStream, buffer: ByteArray) {
            val count = try {
                input.read(buffer)
            } catch (_: IOException) {
                -1
            }
            val file = lock.withLock {
                if (stream !== input) return
                upload ?: return
            }
            if (count <= 0) { // shorter than announced: the file changed or cannot be read
                lock.withLock {
                    outbox.addLast(mapOf("type" to "file-cancel"))
                    finishUpload(UploadState.Failed(file.id, "read"))
                }
                return
            }
            val message = ByteBuffer.allocate(FILE_HEADER_BYTES + count).order(ByteOrder.LITTLE_ENDIAN)
            message.put(0, 2).putLong(8, sentBytes)
            message.position(FILE_HEADER_BYTES)
            message.put(buffer, 0, count)
            ws.send(message.array())
            sentBytes += count
            listener.onUpload(UploadState.Sending(file.id, (sentBytes.toDouble() / file.bytes).toFloat()))
            if (sentBytes >= file.bytes) lock.withLock { if (stream === input) closeStream() } // now the PC checks it
        }
    }

    private fun Closeable.closeQuietly() = try {
        close()
    } catch (_: IOException) {
    }

    private companion object {
        const val CONNECT_TIMEOUT_MS = 6_000
        const val HANDSHAKE_TIMEOUT_MS = 10_000
        const val SILENCE_TIMEOUT_MS = 10_000
        const val SENDER_JOIN_MS = 2_000L
        const val FILE_HEADER_BYTES = 16
        val RETRY_DELAYS_MS = listOf(250L, 500L, 1_000L, 2_000L)
        const val FAST_RETRY_MS = 60_000
        const val SLOW_RETRY_MS = 5_000L
        const val GIVE_UP_MS = 600_000
    }
}
