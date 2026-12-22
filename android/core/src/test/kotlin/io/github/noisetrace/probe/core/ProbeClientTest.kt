package io.github.noisetrace.probe.core

import java.io.ByteArrayInputStream
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class Recorder : ProbeListener {
    val links = CopyOnWriteArrayList<LinkState>()
    val maps = CopyOnWriteArrayList<PcMap?>()
    val accepted = CopyOnWriteArrayList<PcAddress>()
    val uploads = CopyOnWriteArrayList<UploadState>()
    val checks = CopyOnWriteArrayList<PcCheck>()
    override fun onLink(state: LinkState) { links += state }
    override fun onMap(map: PcMap?) { maps += map }
    override fun onAccepted(pc: PcAddress) { accepted += pc }
    override fun onUpload(state: UploadState) { uploads += state }
    override fun onCheck(check: PcCheck) { checks += check }
}

fun eventually(what: String, seconds: Int = 10, condition: () -> Boolean) {
    val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(seconds.toLong())
    while (!condition()) {
        if (System.nanoTime() > until) throw AssertionError("timed out waiting for: $what")
        Thread.sleep(10)
    }
}

fun chunk(index: Int, epoch: Int = 1, gap: Boolean = false, frames: Int = 2048) =
    AudioChunk(epoch, index.toLong() * frames, 48000, 1000.0 + index * frames / 48.0, gap, FloatArray(frames) { index + it / 10000f })

class ProbeClientTest {
    private val identity = TestIdentity.create()
    private val pc = FakePc(identity)
    private val events = Recorder()
    private val client = ProbeClient(TestKey(), "Test phone", "NoiseTraceProbe/0.0 (test)", events)

    @After
    fun close() {
        client.leave()
        pc.close()
    }

    private fun ended(): EndReason {
        eventually("the end") { events.links.lastOrNull() is LinkState.Ended }
        return (events.links.last() as LinkState.Ended).reason
    }

    private fun pair(): FakePc.Connection {
        client.connect(pc.address, pc.token, known = false)
        eventually("the code") { events.links.lastOrNull() is LinkState.Awaiting && pc.connections.isNotEmpty() }
        val connection = pc.connections.last()
        assertEquals(connection.code, (events.links.last() as LinkState.Awaiting).code)
        connection.confirm()
        eventually("connected") { events.links.last() == LinkState.Connected }
        return connection
    }

    private fun reconnected(count: Int) {
        eventually("connection $count") { pc.connections.size == count && events.links.last() == LinkState.Connected }
    }

    private fun frames() = pc.audio.map { it.getLong(8) / 2048 }

    @Test
    fun `pairing shows the same code, and nothing is sent before the PC agrees`() {
        client.connect(pc.address, pc.token, known = false)
        eventually("the code") { events.links.lastOrNull() is LinkState.Awaiting }
        client.offer(chunk(0))
        Thread.sleep(100)
        assertTrue(pc.audio.isEmpty())
        assertTrue(events.accepted.isEmpty())

        pc.connections.last().confirm()
        eventually("connected") { events.links.last() == LinkState.Connected }
        assertEquals(1, events.accepted.size)
        client.setCapture(CaptureInfo(48000, "unprocessed", false, null, false))
        val capture = generateSequence { pc.expect("capture") }.first()
        assertEquals("unprocessed" to false, capture.text("source") to capture.containsKey("noiseSuppression"))
        client.offer(chunk(1))
        eventually("sound") { pc.audio.size == 1 }
        val received = pc.audio[0]
        assertEquals(listOf(1, 2, 1, 0), (0..3).map { received.get(it).toInt() })
        assertEquals(listOf(1, 2048, 48000), listOf(received.getInt(4), received.getInt(16), received.getInt(20)))
        assertEquals(1000.0 + 2048 / 48.0, received.getDouble(24), 1e-9)
        assertEquals(1 + 5 / 10000f, received.getFloat(32 + 5 * 4), 0f)
        assertEquals("gpu", events.maps.last()!!.positions.single().id)

        client.leave()
        pc.expect("bye")
        assertEquals(EndReason.Left, ended())
    }

    @Test
    fun `a PC that does not know the secret is refused even with the right key`() {
        pc.wrongProof = true
        client.connect(pc.address, pc.token, known = false)
        assertEquals(EndReason.WrongPc, ended())
    }

    @Test
    fun `another certificate is refused when pairing and after pairing`() {
        val other = PcAddress("127.0.0.1", pc.port, TestIdentity.create().pin)
        client.connect(other, pc.token, known = false)
        assertEquals(EndReason.WrongPc, ended())
        assertEquals(0, pc.requests)
        assertNotNull(pc.token) // the secret was not used up

        pair()
        client.setCapture(CaptureInfo(48000, "mic", null, null, null))
        val before = pc.requests
        pc.restartAs(TestIdentity.create()) // somebody else takes over the address of the PC
        eventually("the refusal") { events.links.last() == LinkState.Ended(EndReason.WrongPc) }
        assertEquals(before, pc.requests)
        client.offer(chunk(1))
        Thread.sleep(100)
        assertTrue(pc.audio.isEmpty())
    }

    @Test
    fun `an outage loses nothing that fits into the buffer`() {
        val first = pair()
        for (i in 0 until 10) client.offer(chunk(i))
        eventually("ten chunks") { pc.audio.size == 10 }
        pc.nextFrame = 8L * 2048 // two chunks were still on their way
        first.drop()
        eventually("the loss") { LinkState.Reconnecting in events.links }
        for (i in 10 until 20) client.offer(chunk(i))
        reconnected(2)
        eventually("the rest") { pc.audio.size == 22 }
        assertEquals((0L until 10) + (8L until 20), frames())
        assertTrue(pc.audio.all { it.get(3).toInt() and 1 == 0 }) // no gap, nothing pretended
        assertEquals(1, client.stats.reconnects)
        assertEquals(0.0, client.stats.lostSeconds, 0.0)
        assertEquals(1, events.accepted.size)
    }

    @Test
    fun `a longer outage loses the oldest sound and says so`() {
        val first = pair()
        client.offer(chunk(0))
        eventually("first chunk") { pc.audio.size == 1 }
        pc.nextFrame = 2048
        pc.refuseWith = "expired" // the PC is not ready yet: keep trying
        first.drop()
        eventually("the loss") { LinkState.Reconnecting in events.links }
        for (i in 1..300) client.offer(chunk(i)) // 12.8 s
        pc.refuseWith = null
        reconnected(2)
        eventually("the buffer") { pc.audio.size == 235 }
        val gap = pc.expect("gap")
        val firstKept = frames()[1]
        assertEquals((firstKept - 1) * 2048, gap.long("frames"))
        assertEquals(1, pc.audio[1].get(3).toInt() and 1)
        assertEquals((firstKept..300L).toList(), frames().drop(1))
        assertEquals((firstKept - 1) * 2048 / 48000.0, client.stats.lostSeconds, 0.001)
    }

    @Test
    fun `a new session of the PC starts with sound of now`() {
        val first = pair()
        for (i in 0 until 5) client.offer(chunk(i))
        eventually("five chunks") { pc.audio.size == 5 }
        pc.session = "session-2"
        first.drop()
        reconnected(2)
        client.offer(chunk(6))
        eventually("the next chunk") { pc.audio.size == 6 }
        assertEquals(6L, frames().last())
    }

    @Test
    fun `an app that was restarted continues above the counter of the PC`() {
        pair()
        client.leave()
        ended()
        pc.nextFrame = 4096
        client.connect(pc.address, null, known = true)
        reconnected(2)
        client.offer(chunk(0))
        eventually("sound") { pc.audio.size == 1 }
        assertEquals(2, pc.audio[0].getInt(4))
    }

    @Test
    fun `a phone the PC has forgotten needs a new code`() {
        val first = pair()
        pc.devices.clear()
        first.bye("revoked")
        assertEquals(EndReason.UnknownDevice, ended())
        client.connect(pc.address, null, known = true)
        eventually("the refusal") { events.links.count { it == LinkState.Ended(EndReason.UnknownDevice) } == 2 }

        // Scanning a new code is enough, although the phone still believes it is known.
        pc.token = randomBytes(16)
        client.connect(pc.address, pc.token, known = true)
        eventually("the code") { events.links.last() is LinkState.Awaiting }
    }

    @Test
    fun `used and expired codes, a refusal and an unreachable PC end with their reason`() {
        val old = pc.token
        pair()
        client.leave()
        ended()
        pc.token = randomBytes(16)
        client.connect(pc.address, old, known = false)
        eventually("replay refused") { events.links.last() == LinkState.Ended(EndReason.AuthFailed) }
        for ((bye, reason) in listOf("expired" to EndReason.Expired, "busy" to EndReason.Busy, "locked" to EndReason.Locked, "nonsense" to EndReason.Protocol)) {
            pc.refuseWith = bye
            client.connect(pc.address, pc.token, known = false)
            eventually(bye) { events.links.last() == LinkState.Ended(reason) }
        }
        pc.refuseWith = null
        pc.hangUp = true // reached, but it ends the connection without a word
        client.connect(pc.address, pc.token, known = false)
        eventually("hung up") { events.links.last() == LinkState.Ended(EndReason.Protocol) }
        val port = pc.port
        pc.close()
        client.connect(PcAddress("127.0.0.1", port, identity.pin), pc.token, known = false)
        eventually("unreachable") { events.links.last() == LinkState.Ended(EndReason.Unreachable) }
        assertTrue((events.links.last() as LinkState.Ended).detail!!.startsWith("ConnectException"))
    }

    @Test
    fun `a connection lost before the PC agreed is not continued`() {
        client.connect(pc.address, pc.token, known = false)
        eventually("the code") { events.links.lastOrNull() is LinkState.Awaiting && pc.connections.isNotEmpty() }
        pc.connections.last().drop()
        assertEquals(EndReason.Expired, ended())
    }

    @Test
    fun `pings are answered with two times and positions travel both ways`() {
        val connection = pair()
        connection.send(mapOf("type" to "ping", "id" to 7))
        val pong = pc.expect("pong")
        assertEquals(7L, pong.long("id"))
        assertTrue(pong.double("t3")!! >= pong.double("t2")!!)
        client.sendPosition("gpu")
        assertEquals("gpu", pc.expect("position").text("id"))
        connection.send(mapOf("type" to "position", "id" to "gpu"))
        eventually("the position") { events.maps.last()?.active == "gpu" }
        client.startMeasurement("gpu")
        assertEquals(true, pc.expect("measure").flag("start"))
        connection.send(mapOf("type" to "positions", "positions" to emptyList<Any>(), "measure" to mapOf("state" to "measuring", "id" to "gpu", "seconds" to 8)))
        eventually("the state") { events.maps.last()?.measure == MeasureState.Measuring }
        assertEquals(8.0, events.maps.last()!!.phaseSeconds, 0.0)
        client.cancelMeasurement()
        assertEquals(false, pc.expect("measure").flag("start"))
        client.leave()
        ended()
        assertNull(events.maps.last())
    }

    @Test
    fun `a recording is sent between the sound and again after an interruption`() {
        val first = pair()
        val content = ByteArray(100_000) { (it * 31).toByte() }
        val upload = Upload("rec-1", content.size.toLong(), mapOf("type" to "file-offer", "id" to "rec-1", "bytes" to content.size)) { ByteArrayInputStream(content) }
        assertTrue(client.send(upload))
        assertFalse(client.send(upload)) // one at a time
        pc.expect("file-offer")
        first.send(mapOf("type" to "file-accept", "id" to "rec-1"))
        eventually("four parts") { pc.files.size == 4 }
        assertEquals(listOf(0L, 32768L, 65536L, 98304L), pc.files.map { it.getLong(8) })
        val joined = pc.files.flatMap { it.array().drop(16) }.toByteArray()
        assertArrayEquals(content, joined)

        first.drop() // before the PC said "done"
        reconnected(2)
        pc.expect("file-offer")
        val second = pc.connections.last()
        second.send(mapOf("type" to "file-accept", "id" to "rec-1"))
        client.offer(chunk(0))
        eventually("all of it again") { pc.files.size == 8 && pc.audio.size == 1 }
        second.send(mapOf("type" to "file-done", "id" to "rec-1"))
        eventually("done") { events.uploads.last() == UploadState.Done("rec-1") }

        assertTrue(client.send(upload))
        pc.expect("file-offer")
        second.send(mapOf("type" to "file-refuse", "id" to "rec-1", "reason" to "no-space"))
        eventually("refused") { events.uploads.last() == UploadState.Failed("rec-1", "no-space") }
    }

    private val facts = PhoneFacts(
        "Google", "Pixel 9", "17", 37, "0.12.0", emulator = false, microphoneAllowed = false, listOf("built-in"), listOf(CapturePath("unprocessed", listOf(48000, 44100))), null, "optimised", false,
    )

    @Test
    fun `a PC with a validation gets to know the phone, and the phone shows its steps`() {
        client.setFacts(facts)
        client.connect(pc.address, pc.token, known = false)
        eventually("the code") { events.links.lastOrNull() is LinkState.Awaiting && pc.connections.isNotEmpty() }
        client.setPresence(screenOn = true, visible = true)
        Thread.sleep(100)
        assertFalse(pc.messages.any { it.text("type") == "device" || "screen" in it }) // not before the PC has agreed
        val first = pc.connections.last()
        first.confirm()
        val device = pc.expect("device")
        assertEquals(listOf("Google", "Pixel 9", "17", "0.12.0", "optimised"), listOf("maker", "model", "android", "app", "battery").map(device::text))
        assertEquals(listOf(48000L, 44100L), (device["sources"] as List<*>).map { (it as Map<*, *>)["rates"] }.single())
        assertFalse("microphone" in device || "bufferMs" in device) // unknown is left out
        assertEquals(true to true, pc.expect("status").let { it.flag("screen") to it.flag("visible") })

        client.setPresence(screenOn = false, visible = false)
        assertEquals(false to false, pc.expect("status").let { it.flag("screen") to it.flag("visible") })
        client.setFacts(facts) // nothing new
        client.setFacts(facts.copy(microphoneAllowed = true, bufferMs = 2000))
        assertEquals("allowed" to 2000L, pc.expect("device").let { it.text("microphone") to it.long("bufferMs") })

        first.send(mapOf("type" to "check", "state" to "running", "step" to "screen-off", "number" to 8, "count" to 11, "seconds" to 45))
        first.send(mapOf("type" to "check", "state" to "running", "step" to "dance", "number" to 500, "count" to 0, "seconds" to -1))
        first.send(mapOf("type" to "check", "state" to "somersault"))
        first.send(mapOf("type" to "check", "state" to "done", "passed" to 9, "attention" to 1, "failed" to -4, "open" to 1e9))
        first.send(mapOf("type" to "check", "state" to "cancelled"))
        eventually("four states") { events.checks.size == 4 }
        assertEquals(
            listOf(PcCheck.Running(CheckStep.ScreenOff, 8, 11, 45.0), PcCheck.Running(CheckStep.Unknown, 1, 1, 0.0), PcCheck.Done(9, 1, 0, 99), PcCheck.Cancelled), events.checks.toList(),
        )
        client.skipStep(CheckStep.ScreenOff, "user")
        assertEquals("screen-off" to "user", pc.expect("check-skip").let { it.text("step") to it.text("reason") })

        first.drop() // after an interruption it introduces itself again
        reconnected(2)
        pc.expect("device")
        assertEquals(false, pc.expect("status").flag("screen"))
    }

    @Test
    fun `a PC from before validations hears nothing of them`() {
        pc.checkVersion = null
        client.setFacts(facts)
        val connection = pair()
        client.setPresence(screenOn = false, visible = false)
        client.sendPosition("gpu")
        pc.expect("position")
        assertFalse(pc.messages.any { it.text("type") == "device" || "screen" in it })
        connection.send(mapOf("type" to "ping", "id" to 1))
        pc.expect("pong")
    }

    @Test
    fun `test data is sent as asked, after the sound and never more than allowed`() {
        val connection = pair()
        connection.send(mapOf("type" to "check-data", "bytes" to 100_000))
        eventually("all of it") { pc.testData.sumOf { it.first } == 100_000 }
        assertEquals(listOf(32768, 32768, 32768, 1696), pc.testData.map { it.first })
        for (i in 0 until 20) client.offer(chunk(i))
        eventually("sound") { pc.audio.size == 20 }

        pc.testData.clear()
        connection.send(mapOf("type" to "check-data", "bytes" to (1L shl 40))) // no PC may keep the phone busy for ever
        eventually("a part") { pc.testData.size > 3 }
        connection.send(mapOf("type" to "check-data", "bytes" to 0))
        val before = pc.testData.size
        for (i in 20 until 40) client.offer(chunk(i))
        eventually("the sound in between") { pc.audio.size == 40 }
        Thread.sleep(200)
        val sent = pc.testData.sumOf { it.first.toLong() }
        Thread.sleep(200)
        assertEquals("it has stopped", sent, pc.testData.sumOf { it.first.toLong() })
        assertTrue(before > 0 && sent <= Protocol.MAX_TEST_BYTES)
        assertTrue(LinkState.Reconnecting !in events.links)
    }

    @Test
    fun `the description of a phone fits into one message, however long its names are`() {
        val rates = (8000..192000 step 8000).toList().take(16)
        val long = facts.copy(maker = "x".repeat(999), model = "长".repeat(999), android = "1".repeat(999), app = "2".repeat(999), inputs = List(6) { "bluetooth" }, paths = List(8) { CapturePath("voice-recognition", rates) })
        assertTrue(Json.write(long.toJson()).toByteArray().size < 8 * 1024)
    }

    @Test
    fun `a PC that takes no files is not asked`() {
        pc.acceptsFiles = false
        pair()
        client.leave()
        ended()
        client.connect(pc.address, null, known = true)
        reconnected(2)
        assertTrue(client.send(Upload("a", 1, mapOf("type" to "file-offer")) { ByteArrayInputStream(ByteArray(1)) }))
        eventually("refused") { events.uploads.lastOrNull() == UploadState.Failed("a", "disabled") }
    }
}
