package io.github.noisetrace.probe

import android.content.Context
import android.content.Intent
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.StaleObjectException
import androidx.test.uiautomator.UiDevice
import androidx.test.uiautomator.UiObject2
import androidx.test.uiautomator.Until
import io.github.noisetrace.probe.core.CheckStep
import io.github.noisetrace.probe.core.Handshake
import io.github.noisetrace.probe.core.Json
import io.github.noisetrace.probe.core.JsonObject
import io.github.noisetrace.probe.core.MeasureState
import io.github.noisetrace.probe.core.PcCheck
import io.github.noisetrace.probe.core.double
import io.github.noisetrace.probe.core.flag
import io.github.noisetrace.probe.core.long
import io.github.noisetrace.probe.core.obj
import io.github.noisetrace.probe.core.objects
import io.github.noisetrace.probe.core.sha256
import io.github.noisetrace.probe.core.text
import java.io.File
import java.net.Socket
import java.security.KeyFactory
import java.security.KeyStore
import java.security.Signature
import java.security.spec.X509EncodedKeySpec
import kotlin.math.abs
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

private val instrumentation = InstrumentationRegistry.getInstrumentation()
private val target: Context get() = instrumentation.targetContext
private val device: UiDevice = UiDevice.getInstance(instrumentation)

private fun waitFor(what: String, seconds: Int = 15, condition: () -> Boolean) {
    val until = System.nanoTime() + seconds * 1_000_000_000L
    while (!condition()) {
        if (System.nanoTime() > until) throw AssertionError("timed out waiting for: $what")
        Thread.sleep(100)
    }
}

/** The control channel of android/tools/ProbeBench on the PC, reached with `adb reverse`. */
private class Bench private constructor(private val socket: Socket) {
    private val reader = socket.getInputStream().bufferedReader()

    fun ask(command: String): String {
        socket.getOutputStream().write("$command\n".toByteArray())
        return reader.readLine()
    }

    fun json(command: String): JsonObject = Json.parseObject(ask(command))

    companion object {
        fun open(argument: String = "bench"): Bench? = InstrumentationRegistry.getArguments().getString(argument)?.let { Bench(Socket("127.0.0.1", it.toInt())) }
    }
}

/** Finds things on the screen by the words the user sees, in the language that is set. */
private object Screen {
    fun text(id: Int, vararg values: Any): String = target.getString(id, *values)

    fun launch() {
        target.startActivity(target.packageManager.getLaunchIntentForPackage(target.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_CLEAR_TASK or Intent.FLAG_ACTIVITY_NEW_TASK))
        assertTrue("the app is on the screen", device.wait(Until.hasObject(By.pkg(target.packageName).depth(0)), 20_000))
    }

    /** Scrolls the page if the text is not visible. */
    fun find(selector: BySelector, seconds: Int = 30): UiObject2 {
        val until = System.nanoTime() + seconds * 1_000_000_000L
        var attempt = 0
        while (true) {
            device.wait(Until.findObject(selector), 1200)?.let { return it }
            if (System.nanoTime() > until) {
                device.takeScreenshot(File(target.getExternalFilesDir(null), "failure.png"))
                throw AssertionError("not on the screen: $selector")
            }
            if (++attempt % 7 == 0) top() else swipe(0.75, 0.35)
        }
    }

    /** Along the right edge, where nothing reacts to a tap. */
    private fun swipe(from: Double, to: Double) {
        val page = try {
            device.findObject(By.scrollable(true))?.visibleBounds ?: return
        } catch (_: StaleObjectException) { // the page has just changed
            return
        }
        device.swipe(page.right - 12, page.top + (page.height() * from).toInt(), page.right - 12, page.top + (page.height() * to).toInt(), 20)
        Thread.sleep(500) // a tap would only stop the gliding page
    }

    /** The button becomes active a moment after the text has arrived; a tap before that does nothing. */
    fun pasteLink(link: String) {
        val field = By.clazz("android.widget.EditText")
        find(field).text = link
        repeat(5) {
            tap(R.string.pc_connect)
            if (device.wait(Until.gone(field), 3000)) return
        }
        throw AssertionError("the link was not accepted")
    }

    /** The same for a link that is not accepted; [reason] has to appear. */
    fun pasteWrongLink(link: String, reason: Int) {
        find(By.clazz("android.widget.EditText")).text = link
        repeat(5) {
            tap(R.string.pc_connect)
            if (device.wait(Until.hasObject(By.text(text(reason))), 3000) == true) return
        }
        see(reason)
    }

    fun top() { repeat(4) { swipe(0.1, 0.95) }; Thread.sleep(600) }
    fun bottom() { repeat(5) { swipe(0.95, 0.1) }; Thread.sleep(600) }

    /** The button to scan a code, which has another name after a failed connection. */
    fun scan() {
        tap(By.text(java.util.regex.Pattern.compile("${text(R.string.pc_scan)}|${text(R.string.pc_new_code)}")))
        allow()
    }

    fun see(id: Int, vararg values: Any, seconds: Int = 30) = find(By.text(text(id, *values)), seconds)
    fun tap(id: Int, vararg values: Any) = tap(By.text(text(id, *values)))

    /** Texts with running numbers may change between finding and clicking. */
    fun tap(selector: BySelector) {
        while (true) {
            try {
                return find(selector).click()
            } catch (_: StaleObjectException) {
            }
        }
    }
    fun has(id: Int) = device.hasObject(By.text(text(id)))

    /** Our explanation, then the question of the system. */
    fun allow() {
        if (device.wait(Until.hasObject(By.text(text(R.string.permission_continue))), 1500) != true) return
        tap(R.string.permission_continue)
        val button = By.res(java.util.regex.Pattern.compile(".*:id/permission_allow(_foreground_only)?_button"))
        device.wait(Until.findObject(button), 5000)?.click()
        device.wait(Until.gone(button), 3000)
    }

    fun picture(name: String) {
        val folder = InstrumentationRegistry.getArguments().getString("pictures") ?: return
        Thread.sleep(700)
        assertTrue(device.takeScreenshot(File(target.getExternalFilesDir(null), "$folder-$name.png").also { it.parentFile!!.mkdirs() }))
    }
}

private fun signal(kind: String?) {
    device.executeShellCommand(if (kind == null) "settings delete global noisetrace_test_signal" else "settings put global noisetrace_test_signal $kind")
}

@RunWith(AndroidJUnit4::class)
class AppTest {
    private val engine get() = (target.applicationContext as ProbeApp).engine

    @Before
    fun start() {
        device.wakeUp()
        device.pressHome()
        instrumentation.runOnMainSync {
            engine.stopMicrophone()
            engine.forgetPc()
            engine.list.forEach { engine.delete(it.id) }
        }
    }

    /** With the complete desktop application at the other end (android/tools/DesktopBench): what the user of both sees and gets. */
    @Test
    fun with_the_desktop_application() {
        val desktop = Bench.open("desktop")
        assumeTrue("needs the desktop application on the PC", desktop != null)
        desktop!!
        signal("demo")
        Screen.launch()
        Screen.scan()
        Screen.tap(R.string.scan_paste)
        Screen.pasteLink(desktop.ask("link"))
        Screen.see(R.string.pc_code_title)
        waitFor("the code on the PC") { desktop.json("status").text("code") != null }
        Screen.find(By.text(desktop.json("status").text("code")!!))
        desktop.ask("confirm")
        Screen.see(R.string.pc_connected)

        // Live: the application listens to the phone and records it. An artificial signal is marked as such.
        Screen.tap(R.string.mic_start)
        Screen.allow()
        Screen.allow()
        Screen.see(R.string.pc_sending)
        assertEquals("ok", desktop.ask("listen"))
        waitFor("sound in the application", 30) { (desktop.json("status").double("seconds") ?: 0.0) > 3 }
        val recorded = desktop.json("record 6")
        println("recorded by the desktop application: $recorded")
        assertEquals("Simulated", recorded.text("origin"))
        assertEquals("PhoneProbe", recorded.text("kind"))
        assertEquals(6.0, recorded.double("seconds")!!, 1.0)
        assertTrue("there was sound", recorded.double("level")!! > -70)

        // The acoustic map of the application, measured from the phone.
        desktop.ask("map")
        Screen.tap(R.string.tab_position)
        Screen.tap(By.text("Outside, at the graphics card"))
        Screen.tap(R.string.measure_here)
        waitFor("measured", 40) { "\"gpu\"" in desktop.ask("status") }

        // A recording of the phone becomes an analysed file on the PC, and its sound does not stay behind.
        Screen.tap(R.string.tab_measure)
        Screen.tap(R.string.record)
        Thread.sleep(5000)
        Screen.tap(By.textStartsWith(Screen.text(R.string.record_stop)))
        waitFor("the recording") { engine.list.size == 1 }
        Screen.tap(R.string.tab_recordings)
        Screen.tap(By.textContains("Outside, at the graphics card"))
        Screen.tap(R.string.recording_to_pc)
        Screen.see(R.string.recording_sent)
        waitFor("analysed", 30) { desktop.json("status").long("files") == 1L }
        val file = desktop.json("file")
        println("received by the desktop application: $file")
        assertEquals("Simulated", file.text("origin"))
        assertTrue("the position came along", "graphics card" in file.text("notes")!!)
        assertEquals(0L, file.long("left"))
        assertEquals(1L, desktop.json("status").long("phones"))
    }

    /** The whole way as a user goes it, with the PC side of the desktop application at the other end. */
    @Test
    fun pairing_streaming_reconnecting_recording_and_a_foreign_certificate() {
        val bench = Bench.open()
        assumeTrue("needs the bench on the PC", bench != null)
        bench!!
        bench.ask("map reset")
        signal("pure")
        Screen.launch()

        // Wrong codes are explained.
        Screen.scan()
        Screen.tap(R.string.scan_paste)
        Screen.pasteWrongLink("https://example.org", R.string.scan_foreign)
        Screen.pasteWrongLink(bench.ask("link").replace("127.0.0.1", "93.184.216.34"), R.string.scan_not_local)

        // Pairing: both sides show the same four digits, and no sound leaves before the PC agrees.
        Screen.pasteLink(bench.ask("link"))
        Screen.see(R.string.pc_code_title)
        val code = bench.json("status").text("code")!!
        Screen.find(By.text(code))
        bench.ask("clear")
        assertEquals(code, bench.ask("confirm"))
        Screen.see(R.string.pc_connected)

        Screen.tap(R.string.mic_start)
        Screen.allow()
        Screen.allow() // notifications
        Screen.see(R.string.pc_sending)
        Screen.see(R.string.mic_test_signal)
        waitFor("sound on the PC", 30) { (bench.json("status").double("seconds") ?: 0.0) > 3 }
        assertTrue("a notification shows it", device.executeShellCommand("dumpsys activity services ${target.packageName}").contains("isForeground=true"))

        // The connection is cut, twice; not a sample is missing or repeated.
        repeat(2) {
            assertEquals("ok", bench.ask("drop"))
            waitFor("reconnected") { bench.json("status").long("reconnects") == it + 1L }
            Thread.sleep(2500)
        }
        val tone = bench.json("tone")
        println("sound through two interruptions: $tone")
        assertEquals(997.0, tone.double("hz")!!, 0.5)
        assertEquals(0.25, tone.double("amplitude")!!, 0.01)
        assertEquals(0L, tone.long("breaks"))
        assertEquals(0L, tone.long("seams"))
        assertEquals("Simulated", bench.json("status").text("origin"))

        // With the screen off it goes on.
        device.sleep()
        val before = bench.json("status").double("seconds")!!
        Thread.sleep(5000)
        assertEquals(5.0, bench.json("status").double("seconds")!! - before, 1.0)
        assertEquals(0L, bench.json("status").long("gaps"))
        device.wakeUp()
        device.executeShellCommand("wm dismiss-keyguard")
        Screen.launch()

        // Positions and a measurement started from the phone.
        bench.ask("map on")
        Screen.tap(R.string.tab_position)
        Screen.tap(By.text("Outside, at the graphics card"))
        waitFor("the position on the PC") { bench.json("status").text("position") == "gpu" }
        Screen.tap(R.string.measure_here)
        Screen.see(R.string.measure_running)
        waitFor("measured") { engine.map?.positions?.any { it.id == "gpu" && it.measured } == true }
        assertTrue("\"measure gpu\"" in bench.ask("requests"))

        // A recording, then sending it to the PC.
        Screen.tap(R.string.tab_measure)
        Screen.tap(R.string.record)
        Thread.sleep(4000)
        Screen.tap(By.textStartsWith(Screen.text(R.string.record_stop)))
        waitFor("the recording") { engine.list.size == 1 }
        val recording = engine.list.single()
        assertEquals("gpu" to "test-signal", recording.position to recording.source)
        assertEquals(4.0, recording.seconds, 1.0)
        assertEquals(44L + (recording.seconds * 48000 + 0.5).toLong() * 3, engine.recordings.wav(recording.id).length())
        Screen.tap(R.string.tab_recordings)
        Screen.tap(By.textContains("Outside, at the graphics card"))
        Screen.tap(R.string.recording_to_pc)
        Screen.see(R.string.recording_sent)
        assertTrue("\"PositionId\":\"gpu\"" in bench.ask("recordings"))

        // Another machine with another key takes over the address of the PC: refused, and nothing is sent to it.
        Screen.tap(R.string.tab_measure)
        val failed = bench.json("status").long("failed")
        bench.ask("restart new")
        Screen.see(R.string.end_stopping)
        Screen.tap(R.string.pc_retry)
        Screen.see(R.string.end_wrong_pc)
        assertEquals("Listening", bench.json("status").text("state"))
        assertEquals(failed, bench.json("status").long("failed"))
    }

    /**
     * A validation from the first step to the end, with the real checks and the real runner of the PC at the other end. This test does what the phone
     * tells its user; the PC has to notice it. On an emulator and with the test signal nothing may pass for a real phone.
     */
    @Test
    fun validation_with_the_PC() {
        val bench = Bench.open()
        assumeTrue("needs the bench on the PC", bench != null)
        signal("demo")
        val result = validate(bench!!, "validate short", 1)
        assertEquals("Simulated", result.text("origin"))
        val checks = result.objects("checks")
        for (check in checks) {
            assertFalse("${check.text("id")} passes for a phone", check.text("outcome") == "Passed")
            assertEquals("yes", check.obj("facts")!!.text("emulator"))
        }
        for (name in listOf("connect", "device", "microphone", "network", "continuity", "latency", "background", "reconnect", "recording", "positions")) {
            val check = checks.first { it.text("id") == "phone.$name" }
            assertEquals("$check", "Attention", check.text("outcome"))
        }
    }

    /**
     * The same in full length and with the microphone of the device, for a phone on a cable or an emulator: `-e full yes`. What comes out depends on
     * the device; the test only checks that every step is reached, and prints the result.
     */
    @Test
    fun validation_in_full_length() {
        val bench = Bench.open()
        assumeTrue("only when asked for", bench != null && InstrumentationRegistry.getArguments().getString("full") != null)
        signal(null)
        validate(bench!!, "validate", 4)
    }

    private fun validate(bench: Bench, command: String, patience: Int): JsonObject = try {
        followSteps(bench, command, patience)
    } finally {
        bench.ask("cancel") // after a failure: a validation that goes on would take over the phone of the next test
        bench.ask("forget")
    }

    private fun followSteps(bench: Bench, command: String, patience: Int): JsonObject {
        Screen.launch()
        Screen.scan()
        Screen.tap(R.string.scan_paste)
        Screen.pasteLink(bench.ask("link"))
        Screen.see(R.string.pc_code_title)
        bench.ask("confirm")
        Screen.see(R.string.pc_connected)
        Screen.tap(R.string.check_title)
        Screen.see(R.string.check_idle_title)
        Screen.picture("16-check-idle")
        device.pressBack()

        fun state() = bench.json("validation")
        fun asked(prompt: String, seconds: Int = 60) = waitFor("the PC asks $prompt", seconds * patience) { state().text("prompt") == prompt }
        assertEquals("ok", bench.ask(command))
        // The page opens by itself and says what to do.
        Screen.see(R.string.step_microphone, seconds = 40)
        Screen.picture("17-check-microphone")
        Screen.tap(R.string.mic_start)
        Screen.allow()
        Screen.allow()
        waitFor("the long measurement", 60) { (engine.check as? PcCheck.Running)?.step == CheckStep.Still }
        Screen.see(R.string.step_still)
        Screen.picture("18-check-still")
        asked("phone.screenOff", 90)
        Screen.see(R.string.step_screen_off)
        Screen.picture("19-check-screen-off")
        device.sleep()
        asked("phone.home")
        device.wakeUp()
        device.executeShellCommand("wm dismiss-keyguard")
        waitFor("the app has left the screen", 30) { // a press while the lock screen is still closing is lost
            device.pressHome()
            Thread.sleep(1500)
            !device.hasObject(By.pkg(target.packageName).depth(0))
        }
        asked("phone.return")
        Screen.launch()
        asked("phone.place", 90)
        repeat(3) { count ->
            if (count == 1) Screen.picture("20-check-places")
            waitFor("place ${count + 1}", 40) { engine.map.let { it != null && it.measure == MeasureState.Ready && it.positions.count { p -> p.measured } == count } }
            Screen.tap(R.string.measure_here)
        }
        Screen.see(R.string.check_done, seconds = 60)
        Screen.picture("21-check-done")
        waitFor("the end on the PC") { state().flag("running") == false }
        val result = state()
        for (check in result.objects("checks")) println("validation: ${Json.write(check)}")
        println("validation: ${Json.write(result - "checks")}")
        assertEquals(11, result.objects("checks").size)
        // The microphone was started for this and stops with it; nothing of the recording stays.
        waitFor("the microphone") { engine.mic == MicState.Off }
        Screen.tap(R.string.check_close)
        Screen.see(R.string.pc_connected)
        waitFor("the recording is deleted") { File(target.cacheDir, "check").list().orEmpty().isEmpty() }
        assertTrue(engine.list.none { it.id == "validation" })
        return result
    }

    @Test
    fun a_forgotten_phone_is_told_so_and_an_unreachable_PC_as_well() {
        val bench = Bench.open()
        assumeTrue("needs the bench on the PC", bench != null)
        bench!!
        Screen.launch()
        Screen.scan()
        Screen.tap(R.string.scan_paste)
        Screen.pasteLink(bench.ask("link"))
        Screen.see(R.string.pc_code_title)
        bench.ask("confirm")
        Screen.see(R.string.pc_connected)
        Screen.tap(R.string.pc_disconnect)
        Screen.see(R.string.end_left)
        Screen.tap(R.string.pc_connect) // no new code
        Screen.see(R.string.pc_connected)
        assertEquals("1", bench.ask("forget"))
        Screen.see(R.string.end_unknown)
        instrumentation.runOnMainSync {
            engine.connect(io.github.noisetrace.probe.core.PairingLink("127.0.0.1", 9, ByteArray(16), ByteArray(32)))
        }
        Screen.see(R.string.end_unreachable)
    }

    /** The app alone, without a PC: live picture, position, recording, playing, renaming, deleting. */
    @Test
    fun recording_without_a_PC() {
        signal("demo")
        Screen.launch()
        Screen.tap(R.string.tab_position)
        Screen.tap(R.string.layout_laptop)
        Screen.tap(R.string.place_charger)
        Screen.tap(R.string.tab_measure)
        Screen.tap(R.string.record)
        Screen.allow()
        Screen.allow()
        Screen.find(By.textStartsWith(Screen.text(R.string.record_stop)))
        Thread.sleep(3000)
        device.pressHome() // recording goes on in the background
        Thread.sleep(3000)
        Screen.launch()
        Screen.tap(By.textStartsWith(Screen.text(R.string.record_stop)))
        waitFor("the recording") { engine.list.size == 1 }
        assertTrue(engine.list.single().seconds > 6)
        assertEquals("laptop" to "charger", engine.list.single().let { it.layout to it.position })
        assertEquals(emptyList<Any>(), engine.list.single().gaps)
        Screen.tap(R.string.mic_stop)
        waitFor("the service has ended") { !engine.needsService && !device.executeShellCommand("dumpsys activity services ${target.packageName}").contains("CaptureService") }

        Screen.tap(R.string.tab_recordings)
        Screen.tap(By.textContains(Screen.text(R.string.place_charger)))
        Screen.tap(R.string.recording_play) // the media framework of Android accepts the file
        Screen.see(R.string.recording_pause)
        Screen.see(R.string.recording_play)
        Screen.tap(R.string.recording_rename)
        Screen.find(By.clazz("android.widget.EditText")).text = "Charger whine"
        Screen.tap(R.string.save)
        Screen.find(By.text("Charger whine"))
        Screen.tap(R.string.recording_delete)
        Screen.see(R.string.recording_delete_question, "Charger whine")
        // The dialog is a window of its own; the page below is not part of what can be found now.
        device.findObjects(By.text(Screen.text(R.string.recording_delete))).last().click()
        Screen.see(R.string.recordings_none)
        assertTrue(engine.list.isEmpty())
    }

    /** Pictures of every page, in the language and theme that build/android-emulator.ps1 has set. */
    @Test
    fun pictures() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("pictures") != null)
        val bench = Bench.open()!!
        bench.ask("map reset")
        signal("demo")
        Screen.launch()
        Screen.see(R.string.pc_none_title)
        Screen.picture("01-start")
        Screen.tap(R.string.pc_scan)
        if (device.wait(Until.hasObject(By.text(Screen.text(R.string.permission_continue))), 1500)) Screen.picture("02-permission")
        Screen.allow()
        if (Screen.has(R.string.scan_allow_camera)) Screen.tap(R.string.scan_allow_camera)
        Screen.allow()
        Screen.see(R.string.scan_paste)
        Thread.sleep(4000)
        Screen.picture("03-scan")
        Screen.tap(R.string.scan_paste)
        Screen.pasteWrongLink("https://example.org", R.string.scan_foreign)
        Screen.picture("04-paste")
        Screen.pasteLink(bench.ask("link"))
        Screen.see(R.string.pc_code_title)
        Screen.picture("05-code")
        bench.ask("confirm")
        Screen.see(R.string.pc_connected)
        Screen.tap(R.string.mic_start)
        Screen.allow()
        Screen.allow()
        Screen.see(R.string.pc_sending)
        Thread.sleep(9000)
        Screen.picture("06-sending")
        Screen.bottom()
        Screen.picture("07-sending-lower")
        bench.ask("map on")
        Screen.tap(R.string.tab_position)
        Screen.tap(By.text("Outside, at the graphics card"))
        Screen.top()
        Screen.picture("08-position-pc")
        Screen.tap(R.string.measure_here)
        Screen.see(R.string.measure_running)
        Screen.picture("09-measuring")
        Screen.tap(R.string.record)
        Thread.sleep(3000)
        Screen.picture("10-recording")
        Screen.tap(By.textStartsWith(Screen.text(R.string.record_stop)))
        waitFor("the recording") { engine.list.size == 1 }
        Screen.tap(By.desc(Screen.text(R.string.info)))
        Screen.picture("11-info")
        Screen.bottom()
        Screen.picture("12-info-lower")
        device.pressBack()
        Screen.tap(R.string.mic_stop)
        Screen.tap(R.string.tab_recordings)
        Screen.tap(By.textContains("Outside, at the graphics card"))
        Screen.picture("13-recordings")
        Screen.tap(R.string.tab_measure)
        bench.ask("restart new")
        Screen.see(R.string.end_stopping)
        Screen.tap(R.string.pc_retry)
        Screen.see(R.string.end_wrong_pc)
        Screen.picture("14-wrong-pc")
        Screen.tap(R.string.tab_position)
        Screen.tap(R.string.layout_laptop)
        Screen.tap(R.string.place_charger)
        Screen.top()
        Screen.picture("15-position-alone")
    }
}

/** What only a real Android can show: its Keystore and its audio system. */
@RunWith(AndroidJUnit4::class)
class PlatformTest {
    @Test
    fun the_key_of_the_phone_cannot_be_read_and_signs_correctly() {
        val key = KeystoreKey()
        val first = key.publicKey
        assertTrue(first.contentEquals(KeystoreKey().publicKey)) // the same after a restart of the app
        val pin = ByteArray(32) { 1 }
        val serverNonce = ByteArray(16) { 2 }
        val clientNonce = ByteArray(16) { 3 }
        val signature = Handshake(key, pin, serverNonce, clientNonce).signature()
        val public = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(first))
        val valid = Signature.getInstance("SHA256withECDSA").run {
            initVerify(public)
            update("noisetrace-probe/2 device".toByteArray() + 0 + serverNonce + clientNonce + pin + sha256(first))
            verify(signature)
        }
        assertTrue(valid)
        val entry = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }.getKey("noisetrace-phone", null)
        assertNull(entry.encoded)
        key.forget()
        val start = System.nanoTime()
        assertFalse(first.contentEquals(key.publicKey))
        val made = System.nanoTime()
        key.sign(ByteArray(100))
        println("keystore: new key in ${(made - start) / 1_000_000} ms, signature in ${(System.nanoTime() - made) / 1_000_000} ms")
    }

    /** The emulator has no host microphone; this checks opening, timing and what is reported, not sound. */
    @Test
    fun the_microphone_delivers_blocks_in_time() {
        device.executeShellCommand("pm grant ${target.packageName} android.permission.RECORD_AUDIO")
        signal(null)
        instrumentation.runOnMainSync { }
        Screen.launch() // the microphone is only for apps on the screen
        Microphone(target).use { mic ->
            assertTrue(mic.info.source in setOf("unprocessed", "voice-recognition", "mic"))
            val buffer = FloatArray(2048)
            assertTrue(mic.read(buffer))
            val start = System.nanoTime()
            repeat(50) { assertTrue(mic.read(buffer)) }
            val seconds = (System.nanoTime() - start) / 1e9
            println("microphone: ${mic.info}, 50 blocks in $seconds s, time stamp ${mic.timestamp()}, silenced ${mic.isSilenced}")
            assertEquals(50 * 2048.0 / mic.info.sampleRate, seconds, 0.3)
            mic.timestamp()?.let { (_, at) -> assertTrue(abs(System.nanoTime() - at) < 1_000_000_000) }
            mic.stop()
            assertFalse(mic.read(buffer))
        }
    }
}
