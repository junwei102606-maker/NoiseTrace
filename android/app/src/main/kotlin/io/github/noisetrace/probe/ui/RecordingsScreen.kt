package io.github.noisetrace.probe.ui

import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.MediaPlayer
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.MicState
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.LinkState
import io.github.noisetrace.probe.core.MapPosition
import io.github.noisetrace.probe.core.RecordingInfo
import io.github.noisetrace.probe.core.UploadState
import java.io.File
import java.io.IOException
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import kotlinx.coroutines.delay

fun formatDuration(seconds: Double): String {
    val s = seconds.toLong()
    return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
}

@Composable
private fun displayName(info: RecordingInfo): String = info.name.ifEmpty {
    val time = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).format(Instant.ofEpochMilli(info.startedAt).atZone(ZoneId.systemDefault()))
    stringResource(R.string.recording_name, time)
}

@Composable
fun RecordingsScreen(engine: Engine) {
    val player = remember { Player() }
    DisposableEffect(player) { onDispose(player::stop) }
    var open by remember { mutableStateOf<String?>(null) }
    val list = engine.list
    if (list.isEmpty()) {
        Panel {
            Heading(stringResource(R.string.recordings_none))
            Body(stringResource(R.string.recordings_none_text))
        }
        return
    }
    for (info in list) RecordingPanel(engine, info, player, open == info.id) { open = if (open == info.id) null else info.id }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun RecordingPanel(engine: Engine, info: RecordingInfo, player: Player, open: Boolean, onToggle: () -> Unit) = Panel {
    val context = LocalContext.current
    val name = displayName(info)
    var renaming by remember { mutableStateOf(false) }
    var deleting by remember { mutableStateOf(false) }
    val exported = stringResource(R.string.recording_exported)
    val exportFailed = stringResource(R.string.recording_export_failed)
    val export = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("audio/x-wav")) { target ->
        if (target != null) engine.export(info.id, target) { ok -> Toast.makeText(context, if (ok) exported else exportFailed, Toast.LENGTH_LONG).show() }
    }

    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(onClick = onToggle), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(name, style = MaterialTheme.typography.titleMedium, color = colors.text)
            val place = info.position?.let { placeName(MapPosition(it, null, null, info.positionLabel)) }
            Hint(listOfNotNull(formatDuration(info.seconds), place).joinToString(" · "))
        }
        Icon(painterResource(if (open) R.drawable.ic_up else R.drawable.ic_down), null, tint = colors.textMuted)
    }
    if (info.source == "test-signal") Hint(stringResource(R.string.recording_test_signal))
    if (info.gaps.isNotEmpty()) Hint(pluralStringResource(R.plurals.recording_gaps, info.gaps.size, info.gaps.size))

    engine.upload?.takeIf { it.id == info.id }?.let { state ->
        when (state) {
            is UploadState.Sending -> {
                Body(stringResource(R.string.recording_sending, (state.fraction * 100).toInt()))
                ProgressBar { state.fraction }
            }
            is UploadState.Done -> Note(stringResource(R.string.recording_sent), null, Tone.Accent)
            is UploadState.Failed -> Note(stringResource(R.string.upload_failed, stringResource(uploadReason(state.reason))), null, Tone.Attention)
        }
    }
    if (!open) return@Panel

    val playing = player.id == info.id
    if (playing) ProgressBar { player.progress }
    if (playing) LaunchedEffect(Unit) { while (true) { player.update(); delay(100) } }
    val micOff = engine.mic == MicState.Off
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        if (playing) PrimaryButton(stringResource(R.string.recording_pause), onClick = player::stop)
        else PrimaryButton(stringResource(R.string.recording_play), enabled = micOff) { player.play(info.id, engine.recordings.wav(info.id)) }
        if (engine.link == LinkState.Connected) {
            SecondaryButton(stringResource(R.string.recording_to_pc), enabled = engine.upload !is UploadState.Sending) { engine.sendToPc(info, name) }
        }
        SecondaryButton(stringResource(R.string.recording_share)) { share(context, engine.recordings.wav(info.id), name) }
        SecondaryButton(stringResource(R.string.recording_export)) { export.launch("${info.id}.wav") }
        SecondaryButton(stringResource(R.string.recording_rename)) { renaming = true }
        SecondaryButton(stringResource(R.string.recording_delete), danger = true) { deleting = true }
    }
    if (!micOff) Hint(stringResource(R.string.recording_play_blocked))

    if (deleting) Question(stringResource(R.string.recording_delete_question, name), stringResource(R.string.recording_delete), danger = true, { deleting = false }) {
        if (playing) player.stop()
        engine.delete(info.id)
    }
    if (renaming) {
        var text by remember { mutableStateOf(name) }
        AlertDialog(
            onDismissRequest = { renaming = false },
            title = { Text(stringResource(R.string.recording_rename), style = MaterialTheme.typography.titleLarge) },
            text = { OutlinedTextField(text, { text = it.take(80) }, singleLine = true) },
            confirmButton = { TextButton({ engine.rename(info.id, text); renaming = false }, enabled = text.isNotBlank()) { Text(stringResource(R.string.save)) } },
            dismissButton = { TextButton({ renaming = false }) { Text(stringResource(R.string.cancel), color = colors.textSecondary) } },
        )
    }
}

private fun uploadReason(reason: String) = when (reason) {
    "disabled" -> R.string.upload_disabled
    "no-space" -> R.string.upload_no_space
    "connection" -> R.string.upload_connection
    else -> R.string.upload_other
}

private fun share(context: Context, file: File, name: String) {
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)
    val send = Intent(Intent.ACTION_SEND).setType("audio/x-wav").putExtra(Intent.EXTRA_STREAM, uri).putExtra(Intent.EXTRA_TITLE, name)
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    send.clipData = ClipData.newRawUri(name, uri) // carries the permission to the app the user picks
    context.startActivity(Intent.createChooser(send, null))
}

/** Plays one recording at a time. */
private class Player {
    var id by mutableStateOf<String?>(null)
        private set
    var progress by mutableFloatStateOf(0f)
        private set
    private var media: MediaPlayer? = null

    fun play(id: String, file: File) {
        stop()
        val player = MediaPlayer()
        try {
            player.setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
            player.setDataSource(file.path)
            player.prepare() // a local file
        } catch (_: IOException) {
            player.release()
            return
        }
        player.setOnCompletionListener { stop() }
        player.start()
        media = player
        progress = 0f
        this.id = id
    }

    fun update() {
        media?.let { if (it.duration > 0) progress = it.currentPosition / it.duration.toFloat() }
    }

    fun stop() {
        media?.release()
        media = null
        id = null
    }
}
