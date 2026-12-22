package io.github.noisetrace.probe.core

import java.io.Closeable
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.InetAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.Signature
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.security.spec.X509EncodedKeySpec
import java.util.Base64
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLServerSocket
import kotlin.concurrent.thread

/** A self-signed certificate with its key, made by the keytool of the JDK that runs the tests. */
class TestIdentity private constructor(private val store: KeyStore) {
    val certificate get() = store.getCertificate("pc") as X509Certificate
    val pin get() = PinnedTrustManager.pinOf(certificate)

    fun serverContext(): SSLContext = SSLContext.getInstance("TLS").apply {
        val keys = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
        keys.init(store, PASSWORD.toCharArray())
        init(keys.keyManagers, null, null)
    }

    companion object {
        private const val PASSWORD = "test-only"

        /** [start] is keytool's relative start date, for example `-10d`. [renewed] also returns a second certificate of the same key. */
        fun create(start: String = "-1d", days: Int = 100): TestIdentity = inFolder { file ->
            keytool("-genkeypair", file, "-keyalg", "EC", "-groupname", "secp256r1", "-startdate", start, "-validity", "$days", "-dname", "CN=test")
            load(file)
        }

        /** An identity and the same key in a new certificate, as after a renewal. */
        fun createRenewed(): Pair<TestIdentity, TestIdentity> = inFolder { file ->
            keytool("-genkeypair", file, "-keyalg", "EC", "-groupname", "secp256r1", "-validity", "10", "-dname", "CN=test")
            val first = load(file)
            keytool("-selfcert", file, "-validity", "300", "-dname", "CN=renewed")
            first to load(file)
        }

        private fun <T> inFolder(use: (File) -> T): T {
            val folder = Files.createTempDirectory("noisetrace-test").toFile()
            try {
                return use(File(folder, "keys.p12"))
            } finally {
                folder.deleteRecursively()
            }
        }

        private fun keytool(command: String, file: File, vararg arguments: String) {
            val tool = File(System.getProperty("java.home"), "bin/keytool").path
            val process = ProcessBuilder(tool, command, "-alias", "pc", "-storetype", "PKCS12", "-keystore", file.path, "-storepass", PASSWORD, *arguments)
                .redirectErrorStream(true).start()
            val output = process.inputStream.readBytes().decodeToString()
            check(process.waitFor() == 0) { output }
        }

        private fun load(file: File) = TestIdentity(KeyStore.getInstance("PKCS12").apply { file.inputStream().use { load(it, PASSWORD.toCharArray()) } })
    }
}

/** A device key in memory. The app keeps its key in the Android Keystore. */
class TestKey : DeviceKey {
    private val pair = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()
    override val publicKey: ByteArray = pair.public.encoded
    override fun sign(data: ByteArray): ByteArray = Signature.getInstance("SHA256withECDSA").run {
        initSign(pair.private)
        update(data)
        sign()
    }
}

/**
 * The PC side of the protocol, written from docs/PROBE_PROTOCOL.md for tests of the phone side. The real server is tested against
 * the real client in EndToEndTest.
 */
class FakePc(@Volatile var identity: TestIdentity) : Closeable {
    private var server = listen(0)
    val port: Int = server.localPort
    val address get() = PcAddress("127.0.0.1", port, identity.pin)

    @Volatile var token: ByteArray? = randomBytes(16)
    @Volatile var refuseWith: String? = null
    @Volatile var wrongProof = false
    @Volatile var hangUp = false
    val devices = CopyOnWriteArrayList<String>()
    val messages = LinkedBlockingQueue<JsonObject>()
    val audio = CopyOnWriteArrayList<ByteBuffer>()
    val files = CopyOnWriteArrayList<ByteBuffer>()
    /** Sizes of the pieces of test data, and how much sound had arrived before each. */
    val testData = CopyOnWriteArrayList<Pair<Int, Int>>()
    val connections = CopyOnWriteArrayList<Connection>()
    /** Sent with the next welcome of a known phone. */
    @Volatile var session = "session-1"
    @Volatile var nextFrame: Long? = null
    @Volatile var acceptsFiles = true
    /** Null for a PC before 0.12, which knows no validations. */
    @Volatile var checkVersion: Int? = 1
    /** TLS connections on which the phone sent anything at all. */
    @Volatile var requests = 0

    init {
        serve()
    }

    private fun listen(port: Int): SSLServerSocket =
        identity.serverContext().serverSocketFactory.createServerSocket(port, 8, InetAddress.getLoopbackAddress()) as SSLServerSocket

    private fun serve() {
        val current = server
        thread(isDaemon = true) {
            while (true) {
                val socket = try {
                    current.accept()
                } catch (_: IOException) {
                    return@thread
                }
                thread(isDaemon = true) {
                    try {
                        Connection(socket).run()
                    } catch (_: IOException) {
                    } finally {
                        socket.close()
                    }
                }
            }
        }
    }

    /** Another certificate appears at the same address. */
    fun restartAs(other: TestIdentity) {
        close()
        identity = other
        server = listen(port)
        serve()
    }

    override fun close() {
        server.close()
        connections.forEach { it.drop() }
        connections.clear()
    }

    fun expect(type: String): JsonObject {
        val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (true) {
            val message = messages.poll(until - System.nanoTime(), TimeUnit.NANOSECONDS) ?: throw AssertionError("no '$type' from the phone")
            if (message.text("type") == type) return message
        }
    }

    inner class Connection(private val socket: Socket) {
        private val input: InputStream = socket.getInputStream()
        lateinit var code: String

        fun drop() = socket.close()

        fun run() {
            val header = StringBuilder()
            while (!header.endsWith("\r\n\r\n")) header.append(byte().toChar())
            requests++
            val key = Regex("Sec-WebSocket-Key: (.*)\r\n").find(header)!!.groupValues[1]
            check("Origin: https://127.0.0.1:$port\r\n" in header && "Host: 127.0.0.1:$port\r\n" in header)
            val accept = Base64.getEncoder().encodeToString(MessageDigest.getInstance("SHA-1").digest((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").toByteArray()))
            socket.getOutputStream().write(
                ("HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: $accept\r\n" +
                    "Sec-WebSocket-Protocol: ${Protocol.SUB_PROTOCOL}\r\n\r\n").toByteArray()
            )
            if (!handshake()) return
            connections += this
            while (true) {
                val (op, data) = frame() ?: return
                when {
                    op == 1 -> messages += Json.parseObject(data.decodeToString())
                    data[0].toInt() == 1 -> audio += ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN)
                    data[0].toInt() == 3 -> testData += data.size - 16 to audio.size
                    else -> files += ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN)
                }
            }
        }

        private fun handshake(): Boolean {
            val hello = Json.parseObject(frame()!!.second.decodeToString())
            val pairing = hello.text("mode") == "pair"
            if (hangUp) return false
            refuseWith?.let { return refuse(it) }
            if (!pairing && hello.text("device") !in devices) return refuse("unknown-device")
            val nonce = randomBytes(16)
            send(mapOf("type" to "challenge", "proto" to 2, "nonce" to Base64Url.encode(nonce)))
            val auth = Json.parseObject(frame()!!.second.decodeToString())
            fun bytes(name: String) = Base64.getUrlDecoder().decode(auth.text(name))
            val publicKey = if (pairing) bytes("key").also { keys[hello.text("device")!!] = it } else keys.getValue(hello.text("device")!!)
            val check = Handshake(PublicOnly(publicKey), identity.pin, nonce, Base64Url.decode(hello.text("nonce"), 16)!!)
            val transcript = "noisetrace-probe/2 device".toByteArray() + 0 + nonce + Base64Url.decode(hello.text("nonce"), 16)!! + identity.pin + sha256(publicKey)
            val signed = Signature.getInstance("SHA256withECDSA").run {
                initVerify(KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(publicKey)))
                update(transcript)
                verify(bytes("sig"))
            }
            val secret = token
            if (!signed || (pairing && (secret == null || !bytes("mac").contentEquals(check.tokenProof(secret))))) return refuse("auth-failed")
            val welcome = linkedMapOf<String, Any?>(
                "type" to "welcome", "proto" to 2, "session" to session, "confirmed" to !pairing, "files" to acceptsFiles,
                "positions" to listOf(mapOf("id" to "gpu", "label" to "GPU", "x" to 0.6, "y" to 0.6)), "position" to null, "layout" to "tower",
                "measure" to mapOf("state" to "ready"),
            )
            checkVersion?.let { welcome["check"] = it }
            if (pairing) {
                token = null
                code = check.confirmCode(secret!!)
                val proof = java.util.HexFormat.of().formatHex(serverProof(secret, nonce, Base64Url.decode(hello.text("nonce"), 16)!!, sha256(publicKey)))
                welcome["proof"] = Base64Url.encode(java.util.HexFormat.of().parseHex(proof).also { if (wrongProof) it[0] = (it[0] + 1).toByte() })
            }
            nextFrame?.let { welcome["epoch"] = 1; welcome["nextFrame"] = it }
            send(welcome)
            this@FakePc.lastDevice = hello.text("device")!!
            return true
        }

        private fun serverProof(token: ByteArray, serverNonce: ByteArray, clientNonce: ByteArray, keyHash: ByteArray) =
            javax.crypto.Mac.getInstance("HmacSHA256").run {
                init(javax.crypto.spec.SecretKeySpec(token, "HmacSHA256"))
                doFinal("noisetrace-probe/2 server".toByteArray() + 0 + serverNonce + clientNonce + identity.pin + keyHash)
            }

        fun confirm() {
            devices += lastDevice
            send(mapOf("type" to "confirmed"))
        }

        private fun refuse(reason: String): Boolean {
            bye(reason)
            return false
        }

        fun bye(reason: String) {
            send(mapOf("type" to "bye", "reason" to reason))
            Thread.sleep(50)
        }

        fun send(message: JsonObject) = synchronized(socket) {
            val data = Json.write(message).toByteArray()
            val head = if (data.size < 126) byteArrayOf(0x81.toByte(), data.size.toByte())
                else byteArrayOf(0x81.toByte(), 126, (data.size shr 8).toByte(), data.size.toByte())
            socket.getOutputStream().write(head + data)
        }

        private fun byte() = input.read().also { if (it < 0) throw IOException("closed") }

        private fun frame(): Pair<Int, ByteArray>? {
            val op = byte() and 0x0f
            var size = (byte() and 0x7f).toLong()
            if (size == 126L) size = (byte().toLong() shl 8) or byte().toLong()
            else if (size == 127L) { size = 0; repeat(8) { size = (size shl 8) or byte().toLong() } }
            val mask = ByteArray(4) { byte().toByte() }
            val data = input.readNBytes(size.toInt())
            for (i in data.indices) data[i] = (data[i].toInt() xor mask[i and 3].toInt()).toByte()
            return if (op == 8) null else op to data
        }
    }

    private val keys = java.util.concurrent.ConcurrentHashMap<String, ByteArray>()
    @Volatile private var lastDevice = ""

    private class PublicOnly(override val publicKey: ByteArray) : DeviceKey {
        override fun sign(data: ByteArray) = error("the PC does not have the private key")
    }
}
