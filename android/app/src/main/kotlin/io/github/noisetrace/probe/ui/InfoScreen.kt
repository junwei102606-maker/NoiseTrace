package io.github.noisetrace.probe.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import io.github.noisetrace.probe.BuildConfig
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.MicState
import io.github.noisetrace.probe.R
import kotlinx.coroutines.delay

@Composable
fun InfoScreen(engine: Engine) {
    Panel {
        Heading(stringResource(R.string.info_phone))
        val on = engine.mic as? MicState.On
        if (on == null) {
            Body(stringResource(R.string.info_phone_text))
        } else {
            val info = on.info
            Fact(stringResource(R.string.info_source), stringResource(sourceName(info.source)))
            Fact(stringResource(R.string.info_rate), "%,d Hz".format(info.sampleRate))
            Fact(stringResource(R.string.info_echo), onOff(info.echoCancellation))
            Fact(stringResource(R.string.info_noise), onOff(info.noiseSuppression))
            Fact(stringResource(R.string.info_gain), onOff(info.autoGainControl))
            if (info.echoCancellation == true || info.noiseSuppression == true || info.autoGainControl == true) Note(stringResource(R.string.info_processed), null, Tone.Attention)
            if (engine.isLinked) {
                val stats by produceState(engine.stats) { while (true) { delay(500); value = engine.stats } }
                Fact(stringResource(R.string.info_sent), "${formatDuration(stats.sentSeconds)} · ${if (stats.int16) 16 else 32} bit")
                Fact(stringResource(R.string.info_lost), "%.1f s".format(stats.lostSeconds))
                Fact(stringResource(R.string.info_reconnects), "${stats.reconnects}")
            }
        }
    }
    Panel {
        var asking by remember { mutableStateOf(false) }
        Heading(stringResource(R.string.info_pc))
        val pc = engine.pc
        Body(if (pc != null) stringResource(R.string.info_pc_text, pc.address) else stringResource(R.string.info_pc_none))
        if (pc != null) SecondaryButton(stringResource(R.string.info_forget), danger = true) { asking = true }
        if (asking) Question(stringResource(R.string.info_forget_question), stringResource(R.string.info_forget), danger = true, { asking = false }, engine::forgetPc)
    }
    Section(R.string.info_tips, R.string.info_tips_text)
    Section(R.string.info_privacy, R.string.info_privacy_text)
    Panel {
        val resources = LocalResources.current
        var texts by remember { mutableStateOf<String?>(null) }
        Heading(stringResource(R.string.info_licences))
        Body(stringResource(R.string.info_licences_text))
        if (texts == null) SecondaryButton(stringResource(R.string.info_licences_show)) { texts = resources.openRawResource(R.raw.licences).bufferedReader().readText() }
        texts?.let { Hint(it) }
    }
    Hint(stringResource(R.string.info_version, BuildConfig.VERSION_NAME))
}

@Composable
private fun Section(title: Int, text: Int) = Panel {
    Heading(stringResource(title))
    Body(stringResource(text))
}

@Composable
private fun Fact(name: String, value: String) = Row(Modifier.fillMaxWidth().semantics(mergeDescendants = true) { }, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
    Text(name, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium, color = colors.textSecondary)
    Text(value, style = MaterialTheme.typography.bodyMedium.tabular, color = colors.text)
}

@Composable
private fun onOff(value: Boolean?) = stringResource(if (value == null) R.string.info_unknown else if (value) R.string.info_on else R.string.info_off)

private fun sourceName(source: String) = when (source) {
    "unprocessed" -> R.string.source_unprocessed
    "voice-recognition" -> R.string.source_voice
    "test-signal" -> R.string.source_test
    else -> R.string.source_mic
}
