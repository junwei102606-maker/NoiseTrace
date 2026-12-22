package io.github.noisetrace.probe.core

import java.net.Socket
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLPeerUnverifiedException
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

/** The other side presented a certificate that does not belong to the PC this phone was paired with. */
class PinMismatchException : CertificateException("The certificate does not belong to the paired PC.")

/**
 * Accepts exactly one server: the one that owns the public key whose SHA-256 is [pin]. The pin was read from the PC's screen,
 * a channel nobody on the network can change, so it says more than a certificate authority could: there is no public
 * authority that vouches for a PC at a private address.
 *
 * - The chain is not looked at beyond the first certificate, and no system or user authority is consulted.
 * - The TLS handshake itself proves that the server has the private key to the pinned public key.
 * - The validity dates are checked. The PC renews its certificate with the same key long before they matter; a failure
 *   here nearly always means that the clock of the phone is wrong.
 * - There is no fallback and no way to accept another certificate except scanning a new code.
 */
class PinnedTrustManager(pin: ByteArray) : X509TrustManager {
    private val pin = pin.copyOf().also { require(it.size == 32) }

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("The server sent no certificate.")
        if (!MessageDigest.isEqual(pinOf(leaf), pin)) throw PinMismatchException()
        leaf.checkValidity()
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?): Unit =
        throw CertificateException("This app is never a server.")

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

    companion object {
        fun pinOf(certificate: X509Certificate): ByteArray = sha256(certificate.publicKey.encoded)
    }
}

object PinnedTls {
    /**
     * Runs the TLS handshake over a connected socket. Returns only when the server proved to own the pinned key; until then not a
     * single byte of the protocol is sent.
     *
     * The usual check of the host name is replaced by the pin: the PC has no name, its address may change, and the pin already
     * identifies the one machine that is meant.
     */
    fun handshake(tcp: Socket, address: String, port: Int, pin: ByteArray): SSLSocket {
        // A context of its own for every connection: no session of an earlier one can be resumed past the check.
        val context = SSLContext.getInstance("TLS")
        context.init(null, arrayOf(PinnedTrustManager(pin)), null)
        val socket = context.socketFactory.createSocket(tcp, address, port, true) as SSLSocket
        socket.enabledProtocols = socket.supportedProtocols.filter { it == "TLSv1.3" || it == "TLSv1.2" }.toTypedArray()
        socket.startHandshake()
        if (!MessageDigest.isEqual(presentedPin(socket), pin)) {
            socket.close()
            throw SSLPeerUnverifiedException("The session does not have the pinned key.")
        }
        return socket
    }

    /** SHA-256 of the public key in the certificate this connection really uses. */
    fun presentedPin(socket: SSLSocket): ByteArray =
        PinnedTrustManager.pinOf(socket.session.peerCertificates.first() as X509Certificate)
}

/** This exception and everything that caused it. */
fun Throwable.causes(): Sequence<Throwable> = generateSequence(this) { it.cause }.take(16)
