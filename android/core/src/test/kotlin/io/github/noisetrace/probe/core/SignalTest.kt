package io.github.noisetrace.probe.core

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Random
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.log10
import kotlin.math.pow
import kotlin.math.sin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

private const val RATE = 48000

private fun tone(hz: Double, amplitude: Double, first: Int, count: Int = 2048) =
    FloatArray(count) { (amplitude * sin(2 * PI * hz * (first + it) / RATE)).toFloat() }

class SpectrumTest {
    private fun run(blocks: Int, signal: (Int) -> FloatArray) = LiveSpectrum(RATE, 240).also { s -> repeat(blocks) { s.process(signal(it * 2048)) } }

    @Test
    fun `the transform agrees with the definition`() {
        val random = Random(1)
        val size = 64
        val input = FloatArray(size) { random.nextGaussian().toFloat() }
        val power = DoubleArray(size / 2)
        PowerSpectrum(size).compute(input, 5, power)
        for (k in 1 until size / 2) {
            var re = 0.0
            var im = 0.0
            for (n in 0 until size) {
                val x = input[(5 + n) % size] * (0.5 - 0.5 * kotlin.math.cos(2 * PI * n / size))
                re += x * kotlin.math.cos(2 * PI * k * n / size)
                im -= x * sin(2 * PI * k * n / size)
            }
            assertEquals((re * re + im * im) * (2.0 / (size / 2)).pow(2), power[k], 1e-9)
        }
    }

    @Test
    fun `a tone is found at its frequency and level, also in noise`() {
        val random = Random(2)
        for (hz in listOf(120.3, 997.0, 7321.7, 15800.0)) {
            val s = run(40) { first -> tone(hz, 0.01, first).also { for (i in it.indices) it[i] += (random.nextGaussian() * 0.001).toFloat() } }
            val found = s.currentTone()!!
            assertEquals(hz, found.hz, 0.6)
            assertEquals(-40.0, found.db, 1.5) // up to 1.4 dB between two bins
            val levels = FloatArray(240)
            assertTrue(s.read(levels) > 0)
            assertEquals(LiveSpectrum.positionOf(hz) * 240, levels.indices.maxBy { levels[it] } + 0.5, 1.5)
        }
    }

    @Test
    fun `noise alone is not called a tone`() {
        val random = Random(3)
        val s = LiveSpectrum(RATE, 240)
        var claims = 0
        repeat(400) {
            s.process(FloatArray(2048) { (random.nextGaussian() * 0.02).toFloat() })
            if (it > 20 && s.currentTone() != null) claims++
        }
        assertEquals(0, claims)
        assertNull(run(20) { FloatArray(2048) }.currentTone())
    }
}

class LevelTest {
    @Test
    fun `a full-scale sine reads zero, an offset does not count`() {
        val meter = LevelMeter()
        assertTrue(meter.levelDb.isNaN())
        repeat(40) { b -> meter.process(tone(1000.0, 0.1, b * 2048).also { for (i in it.indices) it[i] += 0.2f }, RATE) }
        assertEquals(-20.0, meter.levelDb, 0.05)
        assertEquals(20 * log10(0.3), meter.peakDb, 0.05)
        assertFalse(meter.isClipping(RATE))
        meter.process(FloatArray(2048) { 1f }, RATE)
        assertTrue(meter.isClipping(RATE))
        repeat(36) { meter.process(FloatArray(2048), RATE) }
        assertFalse(meter.isClipping(RATE))
        assertEquals(36L * 2048, meter.silentFrames)
    }
}

class TimelineTest {
    private val ns = 1e9 / RATE

    /** A microphone that starts at 7 s, with a clock of its own, read with jitter. */
    private fun simulate(blocks: Int, ppm: Double = 0.0, stamps: Boolean = true, loseAt: Int = -1, lose: Long = 0, late: (Int) -> Double = { 0.0 }): List<Triple<CaptureTimeline.Place, Double, Long>> {
        val start = 7_000_000_000L
        val timeline = CaptureTimeline(RATE, start)
        val random = Random(4)
        var real = 0L // frames the converter has produced, also those nobody read
        return (0 until blocks).map { i ->
            if (i == loseAt) real += lose
            real += 2048
            val captured = start + real * ns * (1 - ppm * 1e-6)
            val now = (captured + 20e6 + random.nextDouble() * 8e6 + late(i) * 1e9).toLong()
            // The stamp describes an earlier frame.
            val stampFrame = maxOf(0, real - 700)
            val place = timeline.place(2048, now, if (stamps) stampFrame else null, (start + stampFrame * ns * (1 - ppm * 1e-6)).toLong())
            Triple(place, captured / 1e6, real)
        }
    }

    @Test
    fun `chunks follow each other and carry the time of capture`() {
        for (r in simulate(2000, ppm = 60.0, late = { if (it % 100 == 50) 0.4 else 0.0 })) {
            assertEquals(0, r.first.lostFrames)
            assertEquals(r.third - 2048, r.first.firstFrame)
            assertEquals(r.second, r.first.endTimeMs, 0.01)
        }
    }

    @Test
    fun `without time stamps the time of reading is used and drift is not mistaken for a loss`() {
        for (r in simulate(20_000, ppm = 80.0, stamps = false)) {
            assertEquals(0, r.first.lostFrames)
            assertEquals(r.second + 24, r.first.endTimeMs, 5.0)
        }
    }

    @Test
    fun `sound the system threw away is noticed and leaves a hole of the right length`() {
        val result = simulate(400, loseAt = 200, lose = 24_000)
        val lost = result.filter { it.first.lostFrames > 0 }
        assertEquals(24_000.0, lost.sumOf { it.first.lostFrames }.toDouble(), 800.0)
        val index = result.indexOf(lost.first())
        assertTrue("noticed after ${index - 200} blocks", index in 200..230)
        assertEquals(result.last().third - 2048.0, result.last().first.firstFrame.toDouble(), 800.0)
        assertEquals(result.last().second, result.last().first.endTimeMs, 20.0)
    }

    @Test
    fun `nonsense from the audio system is ignored`() {
        val timeline = CaptureTimeline(RATE, 0)
        for (i in 1..100) {
            val now = i * 42_666_667L
            val place = timeline.place(2048, now, if (i % 2 == 0) 1L shl 40 else 5, if (i % 3 == 0) 0 else Long.MAX_VALUE / 2)
            assertEquals(now / 1e6, place.endTimeMs, 45.0)
            assertEquals(0, place.lostFrames)
        }
    }
}

class QueueTest {
    @Test
    fun `16 bit samples are dithered, limited and marked`() {
        val chunk = AudioChunk(3, 5L shl 32, RATE, 12.5, true, floatArrayOf(0f, 0.5f, -2f, 2f))
        val bytes = ByteBuffer.wrap(chunk.encode(4, true, Random(1))).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(32 + 8, bytes.capacity())
        assertEquals(listOf(1, 1, 1, 3), (0..3).map { bytes.get(it).toInt() })
        assertEquals(7, bytes.getInt(4))
        assertEquals(5L shl 32, bytes.getLong(8))
        assertEquals(16384.0, bytes.getShort(34).toDouble(), 1.0)
        assertEquals(listOf<Short>(-32768, 32767), listOf(bytes.getShort(36), bytes.getShort(38)))
    }

    @Test
    fun `the data rate is halved only while the network falls behind`() {
        val policy = FormatPolicy()
        policy.update(0.9, 0.0); assertFalse(policy.int16)
        policy.update(3.0, 1000.0); assertTrue(policy.int16)
        policy.update(0.0, 5000.0); assertTrue(policy.int16)
        policy.update(0.0, 11_500.0); assertFalse(policy.int16)
        policy.update(4.0, 12_000.0); assertTrue(policy.int16)
        val draining = FormatPolicy()
        draining.update(9.0, 0.0) // right after an interruption
        assertTrue(draining.int16)
    }
}

class JsonTest {
    @Test
    fun `values survive a round trip`() {
        val value = mapOf("text" to "a\"\\\n\u0001声音😀", "n" to -12L, "x" to 0.125, "t" to true, "z" to null, "list" to listOf(1L, mapOf("k" to "v")))
        assertEquals(value, Json.parseObject(Json.write(value)))
        assertEquals(mapOf("a" to 1000.0, "b" to "é/"), Json.parseObject(" {\"a\" : 1E3 , \"b\":\"\\u00e9\\/\"} "))
        assertEquals("{\"nan\":null}", Json.write(mapOf("nan" to Double.NaN)))
    }

    @Test
    fun `broken input is refused`() {
        for (bad in listOf("", "[]", "1", "{", "{\"a\":}", "{\"a\":01}", "{\"a\":1}x", "{'a':1}", "{\"a\":\"\n\"}", "{\"a\":NaN}", "{\"a\":\"\\u12\"}", "{\"a\":" + "[".repeat(50)))
            assertThrows(bad, JsonException::class.java) { Json.parseObject(bad) }
    }
}

class RecordingTest {
    @get:Rule val folder = TemporaryFolder()

    private fun info(id: String, at: Long = 1000) = RecordingInfo(id, "Name", at, RATE, layout = "tower", position = "gpu", source = "unprocessed", device = "Phone")

    private fun samples(store: RecordingStore, id: String): List<Int> {
        val b = ByteBuffer.wrap(store.wav(id).readBytes()).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals("RIFF" to "WAVE", String(b.array(), 0, 4) to String(b.array(), 8, 4))
        assertEquals(b.capacity() - 8, b.getInt(4))
        assertEquals(listOf(1, 1, 3, 24), listOf(20, 22, 32, 34).map { b.getShort(it).toInt() })
        assertEquals(listOf(RATE, RATE * 3, b.capacity() - 44), listOf(24, 28, 40).map { b.getInt(it) })
        return (44 until b.capacity() step 3).map { (b.get(it).toInt() and 0xff) or (b.get(it + 1).toInt() and 0xff shl 8) or (b.get(it + 2).toInt() shl 16) }
    }

    @Test
    fun `a recording keeps its samples, its place and its gaps`() {
        val store = RecordingStore(folder.root)
        val writer = store.start(info("a"))
        writer.write(floatArrayOf(0f, 0.5f, -1f, 2f, 1e-6f))
        writer.write(FloatArray(RATE - 5))
        writer.writeGap(RATE / 2L)
        writer.writeGap(RATE / 2L)
        writer.write(FloatArray(RATE) { 0.25f })
        val done = writer.finish()
        assertEquals(3.0, done.seconds, 1e-9)
        assertEquals(listOf(Gap(1.0, 1.0)), done.gaps)
        val written = samples(store, "a")
        assertEquals(listOf(0, 4194304, -8388608, 8388607, 8), written.take(5))
        assertTrue(written.subList(RATE, 2 * RATE).all { it == 0 })
        assertEquals(2097152, written[2 * RATE])
        assertEquals(listOf(done), store.list())

        store.rename("a", "  Coil \"whine\"  ")
        assertEquals("Coil \"whine\"", store.list().single().name)
        val offer = done.toOffer(5, ByteArray(32))
        assertEquals("file-offer" to "gpu", offer["type"] to offer["position"])
        assertFalse("positionLabel" in offer)
        store.delete("a")
        assertTrue(folder.root.list()!!.isEmpty())
    }

    @Test
    fun `a recording cut off by the end of the process is saved`() {
        val store = RecordingStore(folder.root)
        store.start(info("old", at = 1)).finish()
        val writer = store.start(info("cut", at = 2))
        repeat(3) { writer.write(FloatArray(4 * RATE) { 0.5f }) }
        assertEquals(listOf("old"), store.list(running = "cut").map { it.id })
        store.wav("cut").appendBytes(byteArrayOf(1)) // half a sample
        val found = RecordingStore(folder.root).list()
        assertEquals(listOf("cut", "old"), found.map { it.id })
        assertEquals(12.0, found[0].seconds, 1e-9)
        assertEquals(12 * RATE, samples(store, "cut").size)
        folder.newFile("broken.json").writeText("{")
        assertEquals(2, store.list().size)
    }

    @Test
    fun `the drawings match those of the PC`() {
        val source = generateSequence(java.io.File("").absoluteFile) { it.parentFile }
            .map { java.io.File(it, "src/NoiseTrace.Engine/MapLayouts.cs") }.firstOrNull { it.exists() }
        org.junit.Assume.assumeNotNull(source)
        val text = source!!.readText()
        for (layout in DeviceLayout.all) {
            assertTrue(layout.id, "new(\"${layout.id}\", ${layout.width.toInt()}, ${layout.height.toInt()}, \"${layout.outline}\"" in text)
            layout.details?.let { assertTrue(it, "\"$it\"" in text) }
            for (p in layout.positions) assertTrue(p.id, "At(\"${p.id}\", ${number(p.x!!)}, ${number(p.y!!)})" in text)
        }
        assertNotNull(DeviceLayout.find("tower"))
    }

    private fun number(x: Double) = if (abs(x) < 1e-9) "0" else x.toString()
}
