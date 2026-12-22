package io.github.noisetrace.probe.core

import java.io.File
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.security.cert.CertificateException
import java.security.cert.CertificateExpiredException
import java.security.cert.CertificateNotYetValidException
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class PairingLinkTest {
    private val pin = ByteArray(32) { it.toByte() }
    private val token = ByteArray(16) { (it * 7).toByte() }
    private fun link(origin: String = "https://192.168.1.23:51234", tail: String = ".2.${Base64Url.encode(pin)}") =
        "$origin/#${Base64Url.encode(token)}$tail"

    @Test
    fun `a link carries address, port, secret and key pin`() {
        val link = (PairingLink.parse("  ${link()}\n") as ScannedCode.Pairing).link
        assertEquals("192.168.1.23" to 51234, link.address to link.port)
        assertArrayEquals(token, link.token)
        assertArrayEquals(pin, link.pin)
        assertEquals(443, (PairingLink.parse(link("https://10.0.0.5")) as ScannedCode.Pairing).link.port)
    }

    @Test
    fun `other codes are told apart`() {
        assertEquals(ScannedCode.BrowserOnly, PairingLink.parse(link(tail = "")))
        assertEquals(ScannedCode.NewerVersion, PairingLink.parse(link(tail = ".3.whatever-comes")))
        for (foreign in listOf(
            "", "WIFI:S:home;;", "http://192.168.1.23:51234/#${Base64Url.encode(token)}.2.${Base64Url.encode(pin)}", "https://pc.local:51234/#x",
            link("https://192.168.1.999:1"), link("https://192.168.1.2:70000"), link(tail = ".2.short"), link(tail = ".2.${Base64Url.encode(pin)}x"),
            link("https://user@192.168.1.2:1"), link("https://192.168.1.2:1/path"),
        )) assertEquals(foreign, ScannedCode.Foreign, PairingLink.parse(foreign))
    }

    @Test
    fun `sound never goes to an address outside the local network`() {
        for (address in listOf("8.8.8.8", "172.32.0.1", "172.15.0.1", "192.169.0.1", "100.64.0.1", "0.0.0.0", "224.0.0.1"))
            assertEquals(address, ScannedCode.NotLocal, PairingLink.parse(link("https://$address:5000")))
        for (address in listOf("10.1.2.3", "172.16.0.1", "172.31.255.254", "192.168.0.2", "169.254.3.4", "127.0.0.1"))
            assertTrue(address, PairingLink.parse(link("https://$address:5000")) is ScannedCode.Pairing)
    }
}

/** Real TLS handshakes: which servers the phone accepts. */
class PinnedTlsTest {
    private fun connect(pc: FakePc, pin: ByteArray) {
        val tcp = Socket()
        tcp.soTimeout = 5000
        tcp.connect(InetSocketAddress("127.0.0.1", pc.port), 5000)
        tcp.use { PinnedTls.handshake(it, "127.0.0.1", pc.port, pin).close() }
    }

    private inline fun <reified T : Throwable> refusal(pc: FakePc, pin: ByteArray) {
        val e = assertThrows(IOException::class.java) { connect(pc, pin) }
        assertNotNull("${T::class.simpleName} expected, got $e", e.causes().firstOrNull { it is T })
        assertEquals(0, pc.requests) // not a byte of the protocol was sent
    }

    @Test
    fun `only the owner of the pinned key is accepted`() {
        FakePc(TestIdentity.create()).use { pc ->
            connect(pc, pc.identity.pin)
            // Any other self-signed server, also one with the same subject, is refused.
            refusal<PinMismatchException>(pc, TestIdentity.create().pin)
            refusal<PinMismatchException>(pc, ByteArray(32))
        }
    }

    @Test
    fun `a renewed certificate of the same key is accepted`() {
        val (old, renewed) = TestIdentity.createRenewed()
        assertTrue(old.certificate != renewed.certificate)
        FakePc(renewed).use { connect(it, old.pin) }
    }

    @Test
    fun `the dates of the certificate count`() {
        FakePc(TestIdentity.create(start = "-20d", days = 10)).use { refusal<CertificateExpiredException>(it, it.identity.pin) }
        FakePc(TestIdentity.create(start = "+5d")).use { refusal<CertificateNotYetValidException>(it, it.identity.pin) }
    }

    @Test
    fun `the trust manager has no opinion except the pin`() {
        val identity = TestIdentity.create()
        val manager = PinnedTrustManager(identity.pin)
        manager.checkServerTrusted(arrayOf(identity.certificate), "ECDHE_ECDSA")
        assertThrows(CertificateException::class.java) { manager.checkServerTrusted(null, "x") }
        assertThrows(CertificateException::class.java) { manager.checkServerTrusted(emptyArray(), "x") }
        assertThrows(CertificateException::class.java) { manager.checkClientTrusted(arrayOf(identity.certificate), "x") }
        // The right certificate further up in the chain is not enough.
        assertThrows(PinMismatchException::class.java) { manager.checkServerTrusted(arrayOf(TestIdentity.create().certificate, identity.certificate), "x") }
        assertEquals(0, manager.acceptedIssuers.size)
        assertThrows(IllegalArgumentException::class.java) { PinnedTrustManager(ByteArray(0)) }
    }

    /** Certificate checks happen in one place. This fails when somebody adds a second one, or a way around the first. */
    @Test
    fun `no other code of the app touches certificate validation`() {
        val android = generateSequence(File("").absoluteFile) { it.parentFile }.first { File(it, "settings.gradle.kts").exists() }
        val sources = listOf("core/src/main", "app/src").map { File(android, it) }.flatMap { root -> root.walkTopDown().filter { it.extension in setOf("kt", "java", "xml") } }
        assertTrue(sources.size > 5)
        val suspicious = Regex(
            "TrustManager|SSLContext|SSLSocketFactory|HostnameVerifier|checkServerTrusted|HttpsURLConnection|onReceivedSslError|" +
                "network-security-config|networkSecurityConfig|usesCleartextTraffic=\"true\"|WebView"
        )
        val found = sources.filter { suspicious.containsMatchIn(it.readText()) }.map { it.name }
        assertEquals(listOf("PinnedTls.kt"), found)
        val text = sources.single { it.name == "PinnedTls.kt" }.readText()
        assertEquals("one trust manager", 1, Regex(": X509TrustManager").findAll(text).count())
        assertTrue("init(null, arrayOf(PinnedTrustManager(pin)), null)" in text)
    }
}
