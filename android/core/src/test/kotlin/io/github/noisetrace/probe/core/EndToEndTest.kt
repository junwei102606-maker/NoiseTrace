package io.github.noisetrace.probe.core

import java.io.ByteArrayInputStream
import java.net.Socket
import kotlin.math.PI
import kotlin.math.sin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeNotNull
import org.junit.Test

/** The control channel of android/tools/ProbeBench, which runs the real server of the desktop application. */
class Bench(port: Int) {
    private val socket = Socket("127.0.0.1", port)
    private val reader = socket.getInputStream().bufferedReader()

    fun ask(command: String): String {
        socket.getOutputStream().write("$command\n".toByteArray())
        return reader.readLine()
    }

    fun json(command: String) = Json.parseObject(ask(command))
}

/**
 * This client against the real server (NoiseTrace.Probe on .NET, Kestrel TLS). Skipped unless build/android.ps1 has started the
 * bench and set NOISETRACE_PROBE_BENCH to its control port.
 */
class EndToEndTest {
    private val events = Recorder()
    private val client = ProbeClient(TestKey(), "Test phone", "NoiseTraceProbe/0.0 (Android 0; test)", events)
    private var frame = 0L

    private fun play(chunks: Int) = repeat(chunks) {
        val samples = FloatArray(2048) { (0.25 * sin(2 * PI * 997.0 * (frame + it) / 48000)).toFloat() }
        client.offer(AudioChunk(1, frame, 48000, System.nanoTime() / 1e6, false, samples))
        frame += 2048
        Thread.sleep(42)
    }

    private fun last(state: LinkState) = eventually("$state") { events.links.lastOrNull() == state }

    @Test
    fun `pairing, sound, interruption, recording, wrong certificate and revocation`() {
        val port = System.getenv("NOISETRACE_PROBE_BENCH")
        assumeNotNull(port)
        val bench = Bench(port.toInt())
        val old = (PairingLink.parse(bench.ask("link")) as ScannedCode.Pairing).link
        val link = (PairingLink.parse(bench.ask("link")) as ScannedCode.Pairing).link
        val pc = PcAddress(link.address, link.port, link.pin)

        // A code that was replaced is dead.
        client.connect(pc, old.token, known = false)
        last(LinkState.Ended(EndReason.AuthFailed))

        client.connect(pc, link.token, known = false)
        eventually("the code") { events.links.last() is LinkState.Awaiting }
        val shown = (events.links.last() as LinkState.Awaiting).code
        assertEquals(shown, bench.ask("confirm"))
        last(LinkState.Connected)
        bench.ask("clear")
        client.setCapture(CaptureInfo(48000, "test-signal", null, null, null))
        play(40)
        assertEquals("ok", bench.ask("drop"))
        play(60)
        val tone = bench.json("tone")
        println("sound through an interruption: $tone, ${bench.ask("status")}")
        assertEquals(997.0, tone.double("hz")!!, 0.3)
        assertEquals(0.25, tone.double("amplitude")!!, 0.005)
        assertEquals(0L, tone.long("breaks"))
        assertEquals(0L, tone.long("seams"))
        assertTrue(tone.double("seconds")!! > 4)
        assertEquals("Simulated", bench.json("status").text("origin")) // the test signal is declared as such
        assertEquals(1, client.stats.reconnects)

        val wav = java.io.File.createTempFile("noisetrace", ".wav")
        val content = try {
            WavWriter(wav, 48000).use { w -> repeat(100) { w.write(FloatArray(2048) { 0.1f }) } }
            wav.readBytes()
        } finally {
            wav.delete()
        }
        val info = RecordingInfo("e2e", "声音 1", 1_798_000_000_000, 48000, 4.27, "tower", "gpu", source = "unprocessed", gaps = listOf(Gap(1.0, 0.5)))
        assertTrue(client.send(Upload("e2e", content.size.toLong(), info.toOffer(content.size.toLong(), sha256(content))) { ByteArrayInputStream(content) }))
        eventually("the recording") { events.uploads.lastOrNull() == UploadState.Done("e2e") }
        assertTrue(bench.ask("recordings").contains("\"PositionId\":\"gpu\""))

        // The PC side is restarted with the same key: the phone finds back by itself, as a known phone.
                client.leave()
        last(LinkState.Ended(EndReason.Left))
        assertEquals("ok", bench.ask("restart"))
        client.connect(pc, null, known = true)
        last(LinkState.Connected)
        assertEquals(2, events.accepted.size)

        // Another PC (another key) at the same address: refused, before anything is sent.
        assertEquals("ok", bench.ask("restart new"))
        eventually("the end") { events.links.last() is LinkState.Ended }
        client.connect(pc, null, known = true)
        last(LinkState.Ended(EndReason.WrongPc))

        // Pair again with the new key, then the PC user removes the phone.
        val fresh = (PairingLink.parse(bench.ask("link")) as ScannedCode.Pairing).link
        val again = PcAddress(fresh.address, fresh.port, fresh.pin)
        client.connect(again, fresh.token, known = false)
        eventually("the code") { events.links.last() is LinkState.Awaiting }
        bench.ask("confirm")
        last(LinkState.Connected)
        assertEquals("1", bench.ask("forget"))
        last(LinkState.Ended(EndReason.UnknownDevice))
        client.connect(again, null, known = true)
        eventually("still refused") { events.links.count { it == LinkState.Ended(EndReason.UnknownDevice) } == 2 }
    }
}
