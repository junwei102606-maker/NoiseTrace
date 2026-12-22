package io.github.noisetrace.probe.core

import java.io.BufferedInputStream
import java.io.Closeable
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/**
 * The client side of RFC 6455, as far as this protocol needs it: no extensions, no redirects, no proxies. One thread calls
 * [receive]; any thread may send. The peer is already authenticated when this class gets the socket.
 */
class WebSocket private constructor(private val socket: Socket, private val input: InputStream) : Closeable {
    private val output = socket.getOutputStream()
    private val random = SecureRandom()
    private val sendLock = Any()
    private var frame = ByteArray(0)
    private var closeSent = false

    /** Sends the text that [build] returns. It is called when the line is free, so it can take a time stamp. */
    fun send(build: () -> String) = synchronized(sendLock) { write(OP_TEXT, build().toByteArray()) }

    fun send(text: String) = send { text }

    fun send(bytes: ByteArray) = synchronized(sendLock) { write(OP_BINARY, bytes) }

    /** The next text message, or null when the other side closed the connection. Binary messages are not part of the protocol. */
    fun receive(): String? {
        var message = ByteArray(0)
        while (true) {
            val head = readByte()
            val length = readByte()
            if (head and 0x70 != 0 || length and 0x80 != 0) throw IOException("invalid WebSocket frame")
            val size = when (length) {
                126 -> readNumber(2)
                127 -> readNumber(8)
                else -> length.toLong()
            }
            val op = head and 0x0f
            val final = head and 0x80 != 0
            if (size < 0 || message.size + size > MAX_MESSAGE_BYTES) throw IOException("WebSocket message too large")
            if (op >= OP_CLOSE && (size > 125 || !final)) throw IOException("invalid control frame")
            val data = ByteArray(size.toInt())
            readFully(data)
            when (op) {
                OP_CONTINUE, OP_TEXT -> {
                    message += data
                    if (final) return message.toString(Charsets.UTF_8)
                }
                OP_PING -> synchronized(sendLock) { write(OP_PONG, data) }
                OP_PONG -> Unit
                OP_CLOSE -> {
                    synchronized(sendLock) { if (!closeSent) write(OP_CLOSE, data.copyOf(minOf(2, data.size))) }
                    return null
                }
                else -> throw IOException("unexpected WebSocket frame")
            }
        }
    }

    /** Tells the other side that this is the end. [close] drops the connection. */
    fun sendClose() = synchronized(sendLock) { if (!closeSent) write(OP_CLOSE, byteArrayOf(0x03, 0xe8.toByte())) }

    override fun close() {
        try {
            socket.close()
        } catch (_: IOException) {
        }
    }

    private fun write(op: Int, payload: ByteArray) {
        if (closeSent) throw IOException("the WebSocket is closed")
        if (op == OP_CLOSE) closeSent = true
        val extra = if (payload.size < 126) 0 else if (payload.size < 65536) 2 else 8
        val start = 2 + extra + 4
        val total = start + payload.size
        if (frame.size < total) frame = ByteArray(total)
        frame[0] = (0x80 or op).toByte()
        frame[1] = (0x80 or if (extra == 0) payload.size else if (extra == 2) 126 else 127).toByte()
        for (i in 0 until extra) frame[2 + i] = (payload.size.toLong() ushr (8 * (extra - 1 - i))).toByte()
        val mask = ByteArray(4).also(random::nextBytes)
        mask.copyInto(frame, 2 + extra)
        for (i in payload.indices) frame[start + i] = (payload[i].toInt() xor mask[i and 3].toInt()).toByte()
        output.write(frame, 0, total)
        output.flush()
    }

    private fun readByte(): Int = input.read().also { if (it < 0) throw EOFException() }

    private fun readNumber(bytes: Int): Long {
        var value = 0L
        repeat(bytes) { value = (value shl 8) or readByte().toLong() }
        return value
    }

    private fun readFully(target: ByteArray) {
        var at = 0
        while (at < target.size) {
            val count = input.read(target, at, target.size - at)
            if (count < 0) throw EOFException()
            at += count
        }
    }

    companion object {
        private const val MAX_MESSAGE_BYTES = 256 * 1024
        private const val MAX_HEADER_BYTES = 8192
        private const val OP_CONTINUE = 0
        private const val OP_TEXT = 1
        private const val OP_BINARY = 2
        private const val OP_CLOSE = 8
        private const val OP_PING = 9
        private const val OP_PONG = 10

        /** Upgrades a connection to the PC. [authority] is `ip:port` as in the pairing link; the PC checks it. */
        fun open(socket: Socket, authority: String, subProtocol: String, userAgent: String): WebSocket {
            val key = Base64.getEncoder().encodeToString(randomBytes(16))
            val request = "GET /ws HTTP/1.1\r\nHost: $authority\r\nOrigin: https://$authority\r\nUser-Agent: $userAgent\r\n" +
                "Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: $key\r\n" +
                "Sec-WebSocket-Protocol: $subProtocol\r\n\r\n"
            socket.getOutputStream().run { write(request.toByteArray(Charsets.US_ASCII)); flush() }

            val input = BufferedInputStream(socket.getInputStream(), 16 * 1024)
            val lines = readHeader(input).split("\r\n")
            val headers = lines.drop(1).associate { it.substringBefore(':').trim().lowercase() to it.substringAfter(':', "").trim() }
            if (!lines[0].startsWith("HTTP/1.1 101 ")) throw IOException("the PC refused the connection: ${lines[0].take(80)}")
            val accept = Base64.getEncoder().encodeToString(
                MessageDigest.getInstance("SHA-1").digest((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").toByteArray())
            )
            if (headers["sec-websocket-accept"] != accept || headers["sec-websocket-protocol"] != subProtocol ||
                "sec-websocket-extensions" in headers
            ) throw IOException("unexpected answer to the WebSocket request")
            return WebSocket(socket, input)
        }

        private fun readHeader(input: InputStream): String {
            val header = StringBuilder()
            while (!header.endsWith("\r\n\r\n")) {
                val b = input.read()
                if (b < 0) throw EOFException()
                header.append(b.toChar())
                if (header.length > MAX_HEADER_BYTES) throw IOException("the answer is too long")
            }
            return header.dropLast(4).toString()
        }
    }
}
