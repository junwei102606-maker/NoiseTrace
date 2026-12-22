package io.github.noisetrace.probe.ui

import androidx.activity.compose.LocalActivity
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleResumeEffect
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.MicState
import io.github.noisetrace.probe.Phone
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.CheckStep
import io.github.noisetrace.probe.core.LinkState
import io.github.noisetrace.probe.core.MeasureState
import io.github.noisetrace.probe.core.PcCheck
import kotlin.math.ceil
import kotlinx.coroutines.delay

/**
 * Leads through a validation that runs on the PC: one step at a time, in plain words, with what is left. It opens by itself when the PC begins and
 * tells how to begin when nothing is going on.
 */
@Composable
fun CheckScreen(engine: Engine, onClose: () -> Unit) {
    when (val check = engine.check) {
        null -> Panel {
            Heading(stringResource(R.string.check_idle_title))
            Body(stringResource(if (engine.isLinked) R.string.check_idle_text else R.string.check_idle_unlinked))
        }
        is PcCheck.Running -> StepPanel(engine, check)
        is PcCheck.Done -> Panel {
            StatusLine(stringResource(R.string.check_done), if (check.failed + check.attention > 0) Tone.Attention else Tone.Accent)
            Body(stringResource(R.string.check_done_text))
            Count(R.string.check_passed, check.passed)
            Count(R.string.check_attention, check.attention)
            Count(R.string.check_failed, check.failed)
            Count(R.string.check_open, check.open)
            PrimaryButton(stringResource(R.string.check_close)) { engine.closeCheck(); onClose() }
        }
        PcCheck.Cancelled -> Panel {
            StatusLine(stringResource(R.string.check_cancelled), Tone.Neutral)
            Body(stringResource(R.string.check_cancelled_text))
            SecondaryButton(stringResource(R.string.check_close)) { engine.closeCheck(); onClose() }
        }
    }
    val mic = engine.mic as? MicState.On
    if (mic?.info?.source == "test-signal") Note(stringResource(R.string.mic_test_signal), null, Tone.Simulated)
    if (Phone.isEmulator) Note(stringResource(R.string.check_emulator), null, Tone.Simulated)
    engine.problem?.let { ProblemNote(it) }
    if (engine.link == LinkState.Reconnecting) Note(stringResource(R.string.pc_reconnecting), stringResource(R.string.pc_reconnecting_text), Tone.Attention)
    val step = (engine.check as? PcCheck.Running)?.step
    if (step == null || step == CheckStep.ScreenOff || step == CheckStep.Background || step == CheckStep.Return) BatteryPanel()
}

@Composable
private fun Count(name: Int, value: Int) = Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
    Text(stringResource(name), Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium, color = colors.textSecondary)
    Text("$value", style = MaterialTheme.typography.bodyMedium.tabular, color = colors.text)
}

private fun CheckStep.texts(): Pair<Int, Int> = when (this) {
    CheckStep.Connect, CheckStep.Device -> R.string.step_device to R.string.step_nothing
    CheckStep.Microphone -> R.string.step_microphone to R.string.step_microphone_text
    CheckStep.Listen -> R.string.step_listen to R.string.step_listen_text
    CheckStep.Network -> R.string.step_network to R.string.step_nothing
    CheckStep.Still -> R.string.step_still to R.string.step_still_text
    CheckStep.ScreenOff -> R.string.step_screen_off to R.string.step_screen_off_text
    CheckStep.Background -> R.string.step_background to R.string.step_background_text
    CheckStep.Return -> R.string.step_return to R.string.step_return_text
    CheckStep.Reconnect -> R.string.step_reconnect to R.string.step_reconnect_text
    CheckStep.Wifi -> R.string.step_wifi to R.string.step_wifi_text
    CheckStep.Recording -> R.string.step_recording to R.string.step_recording_text
    CheckStep.Positions -> R.string.step_positions to R.string.step_positions_text
    CheckStep.Unknown -> R.string.step_unknown to R.string.step_unknown_text
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun StepPanel(engine: Engine, check: PcCheck.Running) = Panel {
    val step = check.step
    val (title, text) = step.texts()
    // The PC says how long a step takes; the phone counts by itself. It begins again when the PC begins a new one.
    var passed by remember(check) { mutableDoubleStateOf(0.0) }
    LaunchedEffect(check) {
        val start = System.nanoTime()
        while (check.seconds > 0 && passed < check.seconds) {
            passed = (System.nanoTime() - start) / 1e9
            delay(200)
        }
    }
    val inside = if (check.seconds > 0) (passed / check.seconds).coerceIn(0.0, 1.0) else 0.0
    Hint(stringResource(R.string.check_step, check.number, check.count))
    ProgressBar { ((check.number - 1 + inside) / check.count).toFloat() }
    StatusLine(stringResource(title), if (step.canSkip) Tone.Attention else Tone.Accent)
    Body(stringResource(text))

    if (step == CheckStep.Positions) Place(engine)
    // For the steps in which the phone has to be left alone. Where the user acts first, the PC only measures once that has happened.
    else if (check.seconds > 0 && step != CheckStep.ScreenOff && step != CheckStep.Background) {
        val left = ceil(check.seconds - passed).coerceAtLeast(0.0).toInt()
        Text("%d:%02d".format(left / 60, left % 60), style = MaterialTheme.typography.displaySmall.copy(fontSize = 44.sp, lineHeight = 52.sp).tabular, fontWeight = FontWeight.SemiBold, color = colors.accent)
    }
    if (engine.mic is MicState.On) LevelBar(engine, rememberLiveView(engine, active = true))

    if (!step.canSkip) return@Panel
    val microphone = rememberPermission(Permission.Microphone)
    val notifications = rememberPermission(Permission.Notifications, optional = true)
    val activity = LocalActivity.current!!
    FlowRow(Modifier.padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (step == CheckStep.Microphone) when (engine.mic) {
            MicState.Off -> PrimaryButton(stringResource(R.string.mic_start)) { microphone { notifications(engine::startForCheck) } }
            else -> PrimaryButton(stringResource(R.string.mic_starting), enabled = false) { }
        }
        SecondaryButton(stringResource(R.string.check_skip)) {
            engine.skipStep(step, if (step == CheckStep.Microphone && !Permission.Microphone.isGranted(activity)) "denied" else "user")
        }
    }
}

/** The next place, and the button that starts the measurement there. */
@Composable
private fun Place(engine: Engine) {
    val map = engine.map ?: return
    val active = map.measure == MeasureState.Settling || map.measure == MeasureState.Measuring
    val place = map.positions.firstOrNull { it.id == if (active) map.measuring else map.wanted } ?: return
    engine.drawing?.let { DeviceDrawing(it, map.positions, map.measuring.takeIf { active }, map.wanted, stringResource(R.string.step_positions), onPlace = null, onSelect = { }) }
    Text(placeName(place), style = MaterialTheme.typography.titleLarge, color = colors.text)
    if (active) {
        Row(verticalAlignment = Alignment.CenterVertically) { StatusLine(stringResource(if (map.measure == MeasureState.Settling) R.string.measure_settling else R.string.measure_running), Tone.Accent) }
        MeasureProgress(map)
    } else {
        PrimaryButton(stringResource(R.string.measure_here), enabled = map.measure == MeasureState.Ready) { engine.measure(place.id) }
    }
}

/** Makers save battery in their own ways. The app says what helps and opens the page of the system; it changes nothing by itself. */
@Composable
private fun BatteryPanel() = Panel {
    val activity = LocalActivity.current!!
    var state by remember { mutableStateOf(Phone.battery(activity)) }
    LifecycleResumeEffect(Unit) { // the user may come back from the settings
        state = Phone.battery(activity)
        onPauseOrDispose { }
    }
    Heading(stringResource(R.string.battery_title))
    if (state == "restricted") Note(stringResource(R.string.battery_restricted), null, Tone.Attention)
    Body(stringResource(if (state == "unrestricted") R.string.battery_free else R.string.battery_text))
    if (state != "unrestricted") Body(stringResource(Phone.batteryHint))
    SecondaryButton(stringResource(R.string.battery_open)) { Phone.openBatterySettings(activity) }
}
