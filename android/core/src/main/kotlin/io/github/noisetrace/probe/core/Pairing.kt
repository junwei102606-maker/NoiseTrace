package io.github.noisetrace.probe.core

import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** What a scanned or pasted code turned out to be. */
sealed interface ScannedCode {
    /** A pairing link this app can use. */
    class Pairing(val link: PairingLink) : ScannedCode
    /** Not from NoiseTrace at all. */
    data object Foreign : ScannedCode
    /** From NoiseTrace 0.9: a link for the browser only, without the key of the PC. */
    data object BrowserOnly : ScannedCode
    /** From a NoiseTrace whose protocol this app does not know. */
    data object NewerVersion : ScannedCode
    /** Points outside the local network. Sound must never go there, whoever made the code. */
    data object NotLocal : ScannedCode
}

/**
 * The content of the QR code: `https://<ip>:<port>/#<token>.<version>.<pin>`. The part after `#` never leaves the phone.
 * [token] is the one-time secret, [pin] the SHA-256 of the PC's public key (SubjectPublicKeyInfo).
 */
class PairingLink(val address: String, val port: Int, val token: ByteArray, val pin: ByteArray) {
    companion object {
        private val FORMAT = Regex(
            "https://([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3})(?::([0-9]{1,5}))?/#([A-Za-z0-9_-]{22})(?:\\.([0-9]{1,4})\\.(.*))?"
        )

        fun parse(text: String): ScannedCode {
            val match = FORMAT.matchEntire(text.trim()) ?: return ScannedCode.Foreign
            val parts = match.groupValues
            val octets = parts.subList(1, 5).map { it.toInt() }
            val port = if (parts[5].isEmpty()) 443 else parts[5].toInt()
            if (octets.any { it > 255 } || port !in 1..65535) return ScannedCode.Foreign
            if (!isLocal(octets[0], octets[1])) return ScannedCode.NotLocal
            if (parts[7].isEmpty()) return ScannedCode.BrowserOnly
            if (parts[7].toInt() != Protocol.VERSION) return ScannedCode.NewerVersion
            val token = Base64Url.decode(parts[6], Protocol.TOKEN_BYTES) ?: return ScannedCode.Foreign
            val pin = Base64Url.decode(parts[8], 32) ?: return ScannedCode.Foreign
            return ScannedCode.Pairing(PairingLink(octets.joinToString("."), port, token, pin))
        }

        /** Private, link-local and loopback (USB forwarding) addresses. */
        private fun isLocal(a: Int, b: Int) =
            a == 10 || a == 127 || (a == 172 && b in 16..31) || (a == 192 && b == 168) || (a == 169 && b == 254)
    }
}

object Protocol {
    const val VERSION = 2
    const val SUB_PROTOCOL = "noisetrace-probe.v2"
    const val TOKEN_BYTES = 16
    const val NONCE_BYTES = 16
    const val MAX_CHUNK_FRAMES = 8192
    const val FILE_CHUNK_BYTES = 32 * 1024
    /** Version of the messages for a validation. Either side may lack them. */
    const val CHECK_VERSION = 1
    /** The most test data a PC may ask for at once. */
    const val MAX_TEST_BYTES = 16L * 1024 * 1024
    /** What is kept for sending after a short interruption. The PC can take this much at once. */
    const val BUFFER_SECONDS = 10.0
}

/** base64url without padding, as used everywhere in the protocol. */
object Base64Url {
    fun encode(bytes: ByteArray): String = Base64.getUrlEncoder().withoutPadding().encodeToString(bytes)

    /** Null unless [text] is the encoding of exactly [length] bytes. */
    fun decode(text: String?, length: Int): ByteArray? = try {
        Base64.getUrlDecoder().decode(text.orEmpty()).takeIf { it.size == length && encode(it) == text }
    } catch (_: IllegalArgumentException) {
        null
    }
}

fun sha256(vararg parts: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").run {
    parts.forEach(::update)
    digest()
}

fun randomBytes(count: Int): ByteArray = ByteArray(count).also { SecureRandom().nextBytes(it) }

/**
 * The key pair that identifies this phone to its PC: ECDSA P-256. In the app it lives in the Android Keystore and cannot be
 * read out, not even by the app.
 */
interface DeviceKey {
    /** SubjectPublicKeyInfo, DER. */
    val publicKey: ByteArray

    /** SHA256withECDSA, DER. */
    fun sign(data: ByteArray): ByteArray
}

/**
 * The computations of one handshake. Everything is bound to both nonces, to the key of the certificate this connection really
 * has ([pin]) and to the key of this phone.
 */
class Handshake(private val key: DeviceKey, private val pin: ByteArray, private val serverNonce: ByteArray, private val clientNonce: ByteArray) {
    private val keyHash = sha256(key.publicKey)

    private fun transcript(label: String) =
        "noisetrace-probe/2 $label".toByteArray() + byteArrayOf(0) + serverNonce + clientNonce + pin + keyHash

    private fun mac(token: ByteArray, label: String): ByteArray = Mac.getInstance("HmacSHA256").run {
        init(SecretKeySpec(token, "HmacSHA256"))
        doFinal(transcript(label))
    }

    /** Proves that this phone read the code. */
    fun tokenProof(token: ByteArray) = mac(token, "pair")

    /** Proves that this phone has the key it was paired with. */
    fun signature() = key.sign(transcript("device"))

    /** Checks that the PC knows the one-time secret. */
    fun isServerProof(token: ByteArray, proof: ByteArray?) = proof != null && MessageDigest.isEqual(mac(token, "server"), proof)

    /** The four digits both sides show. */
    fun confirmCode(token: ByteArray): String {
        val m = mac(token, "confirm")
        val value = (m[0].toLong() and 0xff shl 24) or (m[1].toLong() and 0xff shl 16) or (m[2].toLong() and 0xff shl 8) or (m[3].toLong() and 0xff)
        return (value % 10000).toString().padStart(4, '0')
    }
}
