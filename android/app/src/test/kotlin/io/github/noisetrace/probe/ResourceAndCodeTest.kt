package io.github.noisetrace.probe

import com.google.zxing.BarcodeFormat
import com.google.zxing.EncodeHintType
import com.google.zxing.qrcode.QRCodeWriter
import com.google.zxing.qrcode.decoder.ErrorCorrectionLevel
import io.github.noisetrace.probe.core.Base64Url
import io.github.noisetrace.probe.core.PairingLink
import io.github.noisetrace.probe.core.ScannedCode
import io.github.noisetrace.probe.ui.QrDecoder
import java.io.File
import java.util.Random
import javax.xml.parsers.DocumentBuilderFactory
import kotlin.math.cos
import kotlin.math.roundToInt
import kotlin.math.sin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element

class CodeTest {
    private val link = "https://192.168.100.100:65535/#${Base64Url.encode(ByteArray(16) { 7 })}.2.${Base64Url.encode(ByteArray(32) { (it * 11).toByte() })}"

    /** A camera picture: the code turned by [degrees], uneven light, noise, wider rows than the picture. */
    private fun photo(degrees: Double, inverted: Boolean = false): Pair<ByteArray, Int> {
        val matrix = QRCodeWriter().encode(link, BarcodeFormat.QR_CODE, 0, 0, mapOf(EncodeHintType.ERROR_CORRECTION to ErrorCorrectionLevel.M))
        val stride = WIDTH + 32
        val pixels = ByteArray(stride * HEIGHT)
        val random = Random(degrees.toLong())
        val a = Math.toRadians(degrees)
        val pitch = 6.3
        for (y in 0 until HEIGHT) for (x in 0 until WIDTH) {
            val dx = (x - WIDTH / 2) / pitch
            val dy = (y - HEIGHT / 2) / pitch
            val column = (dx * cos(a) + dy * sin(a) + matrix.width / 2.0).toInt()
            val row = (-dx * sin(a) + dy * cos(a) + matrix.height / 2.0).toInt()
            val dark = column in 0 until matrix.width && row in 0 until matrix.height && matrix[column, row]
            val light = 0.6 + 0.4 * x / WIDTH
            val value = (if (dark != inverted) 50 else 200) * light + random.nextGaussian() * 8
            pixels[y * stride + x] = value.roundToInt().coerceIn(0, 255).toByte()
        }
        return pixels to stride
    }

    @Test
    fun `the code of a PC is read in any orientation, also light on dark`() {
        val decoder = QrDecoder()
        for (degrees in listOf(0.0, 12.0, 90.0, 200.0)) {
            val (pixels, stride) = photo(degrees)
            val text = decoder.decode(pixels, stride, WIDTH, HEIGHT)
            assertEquals("at $degrees degrees", link, text)
            assertTrue(PairingLink.parse(text!!) is ScannedCode.Pairing)
        }
        val (dark, stride) = photo(3.0, inverted = true)
        assertEquals(link, decoder.decode(dark, stride, WIDTH, HEIGHT))
        assertNull(decoder.decode(ByteArray(WIDTH * HEIGHT) { 90 }, WIDTH, WIDTH, HEIGHT))
    }

    private companion object {
        const val WIDTH = 640
        const val HEIGHT = 480
    }
}

class TextTest {
    private fun texts(folder: String): Map<String, String> {
        val document = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(File("src/main/res/$folder/strings.xml"))
        val nodes = document.getElementsByTagName("string")
        return (0 until nodes.length).map { nodes.item(it) as Element }.filter { it.getAttribute("translatable") != "false" }.associate { it.getAttribute("name") to it.textContent }
    }

    @Test
    fun `both languages have the same texts with the same gaps to fill`() {
        val english = texts("values")
        val chinese = texts("values-zh")
        assertEquals(english.keys, chinese.keys)
        val gap = Regex("%[0-9]\\$[sd]")
        for ((name, text) in english) {
            assertEquals(name, gap.findAll(text).map { it.value }.sorted().toList(), gap.findAll(chinese.getValue(name)).map { it.value }.sorted().toList())
            assertTrue(name, text.isNotBlank() && chinese.getValue(name).isNotBlank())
        }
    }
}
