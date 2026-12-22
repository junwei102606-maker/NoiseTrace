package io.github.noisetrace.probe.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.MicState
import io.github.noisetrace.probe.Problem
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.EndReason
import io.github.noisetrace.probe.core.LinkState
import io.github.noisetrace.probe.core.PcCheck
import io.github.noisetrace.probe.core.Tone as SoundTone
import java.util.Locale
import kotlin.math.roundToInt
import kotlinx.coroutines.delay

@Composable
fun MeasureScreen(engine: Engine, onScan: () -> Unit, onPosition: () -> Unit, onCheck: () -> Unit) {
    PcPanel(engine, onScan)
    if (engine.isLinked || engine.check != null) CheckPanel(engine, onCheck)
    engine.problem?.let { ProblemNote(it) }
    LivePanel(engine)
    PositionPanel(engine, onPosition)
}

/** The way to the validation, and back to it when somebody has left its page. */
@Composable
private fun CheckPanel(engine: Engine, onCheck: () -> Unit) = Panel(Modifier.clickable(onClickLabel = stringResource(R.string.check_title), onClick = onCheck)) {
    Heading(stringResource(R.string.check_title))
    Hint(stringResource(if (engine.check is PcCheck.Running) R.string.check_running_hint else R.string.check_hint))
}

/** State of the connection in one sentence, what to do in a second one, and the one or two things that can be done. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun PcPanel(engine: Engine, onScan: () -> Unit) {
    val network = rememberPermission(Permission.LocalNetwork)
    val connect: () -> Unit = { network(engine::connect) }
    val scan: () -> Unit = { network(onScan) }
    val pc = engine.pc
    Panel {
        when (val link = engine.link) {
            LinkState.Idle -> if (pc == null) {
                StatusLine(stringResource(R.string.pc_none_title), Tone.Neutral)
                Body(stringResource(R.string.pc_none_text))
                PrimaryButton(stringResource(R.string.pc_scan), onClick = scan)
            } else {
                StatusLine(stringResource(R.string.pc_known_title, pc.address), Tone.Neutral)
                Body(stringResource(R.string.pc_known_text))
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PrimaryButton(stringResource(R.string.pc_connect), onClick = connect)
                    SecondaryButton(stringResource(R.string.pc_new_code), onClick = scan)
                }
            }
            LinkState.Connecting -> {
                StatusLine(stringResource(R.string.pc_connecting), Tone.Neutral)
                SecondaryButton(stringResource(R.string.cancel), onClick = engine::disconnect)
            }
            is LinkState.Awaiting -> {
                StatusLine(stringResource(R.string.pc_code_title), Tone.Attention)
                val spoken = link.code.toList().joinToString(" ")
                Text(
                    link.code, Modifier.semantics { contentDescription = spoken }, color = colors.text, fontWeight = FontWeight.SemiBold,
                    style = MaterialTheme.typography.displaySmall.copy(fontSize = 52.sp, lineHeight = 60.sp, letterSpacing = 8.sp).tabular,
                )
                Body(stringResource(R.string.pc_code_text))
                SecondaryButton(stringResource(R.string.cancel), onClick = engine::disconnect)
            }
            LinkState.Connected -> {
                val sending = engine.mic is MicState.On
                StatusLine(stringResource(if (sending) R.string.pc_sending else R.string.pc_connected), Tone.Accent)
                Body(stringResource(if (sending) R.string.pc_sending_text else R.string.pc_connected_text))
                SecondaryButton(stringResource(R.string.pc_disconnect), onClick = engine::disconnect)
            }
            LinkState.Reconnecting -> {
                StatusLine(stringResource(R.string.pc_reconnecting), Tone.Attention)
                Body(stringResource(R.string.pc_reconnecting_text))
                SecondaryButton(stringResource(R.string.pc_disconnect), onClick = engine::disconnect)
            }
            is LinkState.Ended -> {
                val (title, text) = link.reason.texts()
                StatusLine(stringResource(title), if (link.reason == EndReason.Left) Tone.Neutral else Tone.Attention)
                Body(stringResource(text))
                val canReturn = pc != null && link.reason !in needsNewCode
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (canReturn) PrimaryButton(stringResource(if (link.reason == EndReason.Left) R.string.pc_connect else R.string.pc_retry), onClick = connect)
                    if (canReturn) SecondaryButton(stringResource(R.string.pc_new_code), onClick = scan)
                    else PrimaryButton(stringResource(R.string.pc_new_code), onClick = scan)
                }
                if (link.reason == EndReason.Unreachable || link.reason == EndReason.Protocol) link.detail?.let { Hint(it) }
            }
        }
    }
}

private val needsNewCode = setOf(EndReason.Rejected, EndReason.Timeout, EndReason.Expired, EndReason.AuthFailed, EndReason.UnknownDevice)

private fun EndReason.texts(): Pair<Int, Int> = when (this) {
    EndReason.Left -> R.string.end_left to R.string.end_left_text
    EndReason.Disconnected -> R.string.end_disconnected to R.string.end_disconnected_text
    EndReason.ServerStopping -> R.string.end_stopping to R.string.end_stopping_text
    EndReason.Rejected -> R.string.end_rejected to R.string.end_rejected_text
    EndReason.Timeout -> R.string.end_timeout to R.string.end_timeout_text
    EndReason.Expired -> R.string.end_expired to R.string.end_expired_text
    EndReason.AuthFailed -> R.string.end_auth to R.string.end_auth_text
    EndReason.Busy -> R.string.end_busy to R.string.end_busy_text
    EndReason.Locked -> R.string.end_locked to R.string.end_locked_text
    EndReason.Unsupported -> R.string.end_versions to R.string.end_versions_text
    EndReason.UnknownDevice -> R.string.end_unknown to R.string.end_unknown_text
    EndReason.WrongPc -> R.string.end_wrong_pc to R.string.end_wrong_pc_text
    EndReason.WrongDate -> R.string.end_wrong_date to R.string.end_wrong_date_text
    EndReason.Unreachable -> R.string.end_unreachable to R.string.end_unreachable_text
    EndReason.Superseded, EndReason.Protocol -> R.string.end_protocol to R.string.end_protocol_text
}

@Composable
fun ProblemNote(problem: Problem) = when (problem) {
    Problem.MicrophoneUnavailable -> Note(stringResource(R.string.problem_unavailable), stringResource(R.string.problem_unavailable_text), Tone.Critical)
    Problem.MicrophoneEnded -> Note(stringResource(R.string.problem_ended), stringResource(R.string.problem_ended_text), Tone.Critical)
    Problem.StorageFull -> Note(stringResource(R.string.problem_storage), stringResource(R.string.problem_storage_text), Tone.Critical)
}

private const val READING_MS = 300L
private const val NOTHING_DB = -140.0 // below that there is no microphone at work

/** Readings that change slowly enough to be read. */
private data class Reading(val level: Int?, val tone: SoundTone?, val clipping: Boolean, val silent: Boolean)

@Composable
private fun LivePanel(engine: Engine) = Panel {
    val mic = engine.mic
    if (mic !is MicState.On) {
        Heading(stringResource(if (mic == MicState.Starting) R.string.mic_starting else R.string.mic_off))
        Body(stringResource(R.string.mic_off_text))
        return@Panel
    }
    val view = rememberLiveView(engine, active = true)
    val rate = mic.info.sampleRate
    val reading by produceState(Reading(null, null, clipping = false, silent = false), rate) {
        while (true) {
            engine.meter?.let {
                value = Reading(it.levelDb.takeIf { db -> db > NOTHING_DB }?.roundToInt(), engine.spectrum?.currentTone(), it.isClipping(rate), it.silentFrames > 3L * rate)
            }
            delay(READING_MS)
        }
    }
    if (mic.info.source == "test-signal") Note(stringResource(R.string.mic_test_signal), null, Tone.Simulated)
    if (mic.interrupted) Note(stringResource(R.string.mic_interrupted), stringResource(R.string.mic_interrupted_text), Tone.Attention)
    else if (reading.silent) Note(stringResource(R.string.mic_silent), null, Tone.Attention)
    else if (reading.clipping) Note(stringResource(R.string.mic_clipping), null, Tone.Critical)

    val tone = reading.tone?.let { formatHz(it.hz) } ?: stringResource(R.string.tone_none)
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        Column(Modifier.weight(0.42f).semantics(mergeDescendants = true) { }) {
            Hint(stringResource(R.string.level))
            Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(reading.level?.toString()?.replace('-', '−') ?: "—", Modifier.alignByBaseline(), style = MaterialTheme.typography.displaySmall.tabular, color = colors.text)
                Text("dBFS", Modifier.alignByBaseline(), style = MaterialTheme.typography.bodySmall, color = colors.textMuted)
            }
        }
        Column(Modifier.weight(0.58f).semantics(mergeDescendants = true) { }) {
            Hint(stringResource(R.string.tone))
            if (reading.tone != null) Text(tone, style = MaterialTheme.typography.displaySmall.tabular, color = colors.text, maxLines = 1)
            else Text(tone, Modifier.padding(top = 8.dp), style = MaterialTheme.typography.bodyLarge, color = colors.textSecondary)
            reading.tone?.let {
                Hint(stringResource(if (it.hz < 400) R.string.tone_low else if (it.hz < 2500) R.string.tone_mid else R.string.tone_high))
            }
        }
    }
    LevelBar(engine, view)
    Hint(stringResource(R.string.level_hint))

    Heading(stringResource(R.string.spectrum), Modifier.padding(top = 6.dp))
    SpectrumChart(view, stringResource(R.string.spectrum_description, tone))
    Hint(stringResource(R.string.spectrum_hint))
    Heading(stringResource(R.string.waterfall), Modifier.padding(top = 6.dp))
    WaterfallChart(view, Modifier.height(170.dp))
    Hint(stringResource(R.string.waterfall_hint))
}

fun formatHz(hz: Double): String =
    if (hz < 1000) String.format(Locale.getDefault(), "%.0f Hz", hz) else String.format(Locale.getDefault(), "%.2f kHz", hz / 1000)

@Composable
private fun PositionPanel(engine: Engine, onPosition: () -> Unit) = Panel(Modifier.clickable(onClickLabel = stringResource(R.string.position_title), onClick = onPosition)) {
    Hint(stringResource(R.string.position_title))
    Heading(engine.currentPosition?.let { placeName(it) } ?: stringResource(R.string.position_none))
}
