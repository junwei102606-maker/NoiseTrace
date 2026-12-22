package io.github.noisetrace.probe.ui

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.LocalActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.content.edit
import io.github.noisetrace.probe.R

@Composable
fun Panel(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) = Column(
    modifier.fillMaxWidth().background(colors.surface, MaterialTheme.shapes.medium).border(1.dp, colors.border, MaterialTheme.shapes.medium).padding(16.dp),
    verticalArrangement = Arrangement.spacedBy(10.dp), content = content,
)

@Composable
fun Heading(text: String, modifier: Modifier = Modifier) =
    Text(text, modifier.semantics { heading() }, style = MaterialTheme.typography.titleMedium, color = colors.text)

@Composable
fun Body(text: String, modifier: Modifier = Modifier) = Text(text, modifier, style = MaterialTheme.typography.bodyMedium, color = colors.textSecondary)

@Composable
fun Hint(text: String, modifier: Modifier = Modifier) = Text(text, modifier, style = MaterialTheme.typography.bodySmall, color = colors.textMuted)

enum class Tone { Neutral, Accent, Simulated, Attention, Critical }

@Composable
fun Tone.color(): Color = when (this) {
    Tone.Neutral -> colors.textMuted
    Tone.Accent -> colors.accent
    Tone.Simulated -> colors.violet
    Tone.Attention -> colors.attention
    Tone.Critical -> colors.critical
}

/** A title with a coloured dot. The words carry the meaning, the colour only supports it. */
@Composable
fun StatusLine(text: String, tone: Tone) = Row(
    Modifier.semantics(mergeDescendants = true) { liveRegion = LiveRegionMode.Polite; heading() },
    horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically,
) {
    Box(Modifier.size(9.dp).background(tone.color(), CircleShape))
    Text(text, style = MaterialTheme.typography.titleMedium, color = colors.text)
}

/** Something the user should know now. */
@Composable
fun Note(title: String, text: String?, tone: Tone, action: (@Composable () -> Unit)? = null) = Column(
    Modifier.fillMaxWidth()
        .background(
            when (tone) {
                Tone.Critical -> colors.criticalSubtle
                Tone.Simulated -> colors.violetSubtle
                Tone.Attention -> colors.attentionSubtle
                else -> colors.accentSubtle
            },
            MaterialTheme.shapes.small,
        )
        .padding(12.dp).semantics { liveRegion = LiveRegionMode.Polite },
    verticalArrangement = Arrangement.spacedBy(4.dp),
) {
    Text(title, style = MaterialTheme.typography.labelLarge, color = tone.color())
    if (text != null) Text(text, style = MaterialTheme.typography.bodyMedium, color = colors.text)
    action?.invoke()
}

private val buttonPadding = PaddingValues(horizontal = 16.dp, vertical = 10.dp)

@Composable
fun PrimaryButton(text: String, modifier: Modifier = Modifier, enabled: Boolean = true, onClick: () -> Unit) = Button(
    onClick, modifier.heightIn(min = 48.dp), enabled, shape = MaterialTheme.shapes.small, contentPadding = buttonPadding,
    colors = ButtonDefaults.buttonColors(containerColor = colors.accent, contentColor = colors.onAccent, disabledContainerColor = colors.control, disabledContentColor = colors.textMuted),
) { Text(text, style = MaterialTheme.typography.labelLarge) }

@Composable
fun SecondaryButton(text: String, modifier: Modifier = Modifier, enabled: Boolean = true, danger: Boolean = false, onClick: () -> Unit) = OutlinedButton(
    onClick, modifier.heightIn(min = 48.dp), enabled, shape = MaterialTheme.shapes.small, contentPadding = buttonPadding,
    border = BorderStroke(1.dp, if (danger) colors.critical else colors.borderStrong),
    colors = ButtonDefaults.outlinedButtonColors(contentColor = if (danger) colors.critical else colors.text, disabledContentColor = colors.textMuted),
) { Text(text, style = MaterialTheme.typography.labelLarge) }

@Composable
fun ProgressBar(fraction: () -> Float) =
    LinearProgressIndicator(fraction, Modifier.fillMaxWidth(), color = colors.accent, trackColor = colors.control, gapSize = 0.dp, drawStopIndicator = { })

@Composable
fun Question(text: String, confirm: String, danger: Boolean = false, onDismiss: () -> Unit, onConfirm: () -> Unit) = AlertDialog(
    onDismissRequest = onDismiss,
    text = { Text(text, style = MaterialTheme.typography.bodyLarge, color = colors.text) },
    confirmButton = { TextButton({ onDismiss(); onConfirm() }) { Text(confirm, color = if (danger) colors.critical else colors.accent) } },
    dismissButton = { TextButton(onDismiss) { Text(stringResource(R.string.cancel), color = colors.textSecondary) } },
)

/** The permissions the app asks for, each at the moment it is needed and with the reason first. */
enum class Permission(val id: String, val title: Int, val text: Int, val since: Int) {
    Microphone(Manifest.permission.RECORD_AUDIO, R.string.permission_mic, R.string.permission_mic_text, 0),
    Camera(Manifest.permission.CAMERA, R.string.permission_camera, R.string.permission_camera_text, 0),
    Notifications("android.permission.POST_NOTIFICATIONS", R.string.permission_notifications, R.string.permission_notifications_text, 33),
    LocalNetwork("android.permission.ACCESS_LOCAL_NETWORK", R.string.permission_network, R.string.permission_network_text, 37);

    fun isGranted(activity: Activity) =
        Build.VERSION.SDK_INT < since || ContextCompat.checkSelfPermission(activity, id) == PackageManager.PERMISSION_GRANTED
}

/**
 * Returns a function that runs an action once [permission] is granted: at once, or after an explanation and the question of
 * the system. With [optional] the action also runs when the user says no (the app works without notifications).
 */
@Composable
fun rememberPermission(permission: Permission, optional: Boolean = false): (() -> Unit) -> Unit {
    val activity = LocalActivity.current!!
    var action by remember { mutableStateOf<(() -> Unit)?>(null) }
    var refused by remember { mutableStateOf(false) }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted || optional) {
            action?.invoke()
            action = null
        } else {
            // The system does not ask a third time; then only its settings help.
            refused = !activity.shouldShowRequestPermissionRationale(permission.id)
            if (!refused) action = null
        }
    }
    action?.let { pending ->
        AlertDialog(
            onDismissRequest = { action = null; refused = false; if (optional) pending() },
            title = { Text(stringResource(permission.title), style = MaterialTheme.typography.titleLarge) },
            text = { Text(stringResource(if (refused) R.string.permission_denied else permission.text), style = MaterialTheme.typography.bodyMedium, color = colors.textSecondary) },
            confirmButton = {
                TextButton({
                    if (refused) {
                        activity.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", activity.packageName, null)))
                        action = null
                        refused = false
                    } else {
                        launcher.launch(permission.id)
                    }
                }) { Text(stringResource(if (refused) R.string.permission_settings else R.string.permission_continue)) }
            },
            dismissButton = {
                TextButton({ action = null; refused = false; if (optional) pending() }) { Text(stringResource(R.string.cancel), color = colors.textSecondary) }
            },
        )
    }
    return { run ->
        val asked = activity.getSharedPreferences("asked", Context.MODE_PRIVATE)
        if (permission.isGranted(activity) || (optional && asked.getBoolean(permission.name, false))) {
            run()
        } else {
            action = run
            if (optional) asked.edit { putBoolean(permission.name, true) } // what the app can do without is asked for once
        }
    }
}
