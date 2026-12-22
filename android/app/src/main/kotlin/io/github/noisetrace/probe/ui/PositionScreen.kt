package io.github.noisetrace.probe.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.MicState
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.DeviceLayout
import io.github.noisetrace.probe.core.MapPosition
import io.github.noisetrace.probe.core.MeasureState
import io.github.noisetrace.probe.core.PcMap

@Composable
fun placeName(position: MapPosition): String = position.label ?: when (position.id) {
    "front" -> R.string.place_front
    "top" -> R.string.place_top
    "rear" -> R.string.place_rear
    "side" -> R.string.place_side
    "cpu" -> R.string.place_cpu
    "gpu" -> R.string.place_gpu
    "psu" -> R.string.place_psu
    "hingeLeft" -> R.string.place_hingeLeft
    "hingeRight" -> R.string.place_hingeRight
    "keyboard" -> R.string.place_keyboard
    "left" -> R.string.place_left
    "right" -> R.string.place_right
    "frontEdge" -> R.string.place_frontEdge
    "charger" -> R.string.place_charger
    else -> null
}?.let { stringResource(it) } ?: position.id

private fun layoutName(id: String) = when (id) {
    "tower" -> R.string.layout_tower
    "sff" -> R.string.layout_sff
    "laptop" -> R.string.layout_laptop
    else -> R.string.layout_custom
}

@Composable
fun PositionScreen(engine: Engine) {
    val map = engine.map?.takeIf { it.positions.isNotEmpty() }
    val positions = engine.positions
    val current = engine.currentPosition?.id
    var placing by remember { mutableStateOf(false) }
    var naming by remember { mutableStateOf<Pair<Double, Double>?>(null) }
    val fixed = engine.recording != null // a recording belongs to one position

    Panel {
        Heading(stringResource(R.string.position_title))
        Body(stringResource(if (map != null) R.string.position_text_pc else R.string.position_text))
        if (fixed) Note(stringResource(R.string.position_locked), null, Tone.Attention)
        if (map == null) LayoutChoice(engine.layout, !fixed) { engine.chooseLayout(it); placing = false }
        val own = map == null && engine.layout == "custom"
        engine.drawing?.let { drawing ->
            DeviceDrawing(
                drawing, positions, current, map?.wanted, stringResource(layoutName(drawing.id)),
                onPlace = if (placing && own) { x, y -> naming = x to y; placing = false } else null,
                onSelect = { if (!fixed) engine.choosePosition(it) },
            )
        }
        if (own) {
            if (placing) Note(stringResource(R.string.position_add_hint), null, Tone.Accent)
            else SecondaryButton(stringResource(R.string.position_add), enabled = !fixed) { placing = true }
        }
        PlaceList(positions, current, map?.wanted, !fixed, onRemove = if (own) engine::removeOwnPosition else null) { engine.choosePosition(it) }
    }

    naming?.let { (x, y) ->
        var name by remember { mutableStateOf("") }
        val fallback = stringResource(R.string.position_default_name, engine.ownPositions.size + 1)
        AlertDialog(
            onDismissRequest = { naming = null },
            title = { Text(stringResource(R.string.position_name), style = MaterialTheme.typography.titleLarge) },
            text = { OutlinedTextField(name, { name = it.take(60) }, singleLine = true, placeholder = { Text(fallback) }) },
            confirmButton = { TextButton({ engine.addOwnPosition(x, y, name.trim().ifEmpty { fallback }); naming = null }) { Text(stringResource(R.string.save)) } },
            dismissButton = { TextButton({ naming = null }) { Text(stringResource(R.string.cancel), color = colors.textSecondary) } },
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LayoutChoice(selected: String, enabled: Boolean, onSelect: (String) -> Unit) =
    FlowRow(Modifier.selectableGroup(), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        for (layout in DeviceLayout.all) {
            val on = layout.id == selected
            Row(
                Modifier.heightIn(min = 48.dp)
                    .border(1.dp, if (on) colors.accent else colors.borderStrong, MaterialTheme.shapes.small)
                    .background(if (on) colors.accentSubtle else colors.surface, MaterialTheme.shapes.small)
                    .selectable(on, enabled, Role.RadioButton) { onSelect(layout.id) }.padding(horizontal = 14.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) { Text(stringResource(layoutName(layout.id)), style = MaterialTheme.typography.labelLarge, color = if (on) colors.accent else colors.text) }
        }
    }

@Composable
private fun PlaceList(
    positions: List<MapPosition>, current: String?, wanted: String?, enabled: Boolean, onRemove: ((String) -> Unit)?, onSelect: (String?) -> Unit,
) = Column(Modifier.selectableGroup()) {
    for (p in positions) {
        val detail = when {
            p.measured -> stringResource(R.string.position_measured)
            p.id == wanted -> stringResource(R.string.position_next)
            else -> null
        }
        Choice(placeName(p), detail, p.id == current, enabled, onRemove?.let { { it(p.id) } }) { onSelect(p.id) }
    }
    if (positions.isNotEmpty()) Choice(stringResource(R.string.position_somewhere), null, current == null, enabled, null) { onSelect(null) }
}

@Composable
private fun Choice(name: String, detail: String?, selected: Boolean, enabled: Boolean, onRemove: (() -> Unit)?, onSelect: () -> Unit) = Row(
    Modifier.fillMaxWidth().heightIn(min = 48.dp).selectable(selected, enabled, Role.RadioButton) { onSelect() }, verticalAlignment = Alignment.CenterVertically,
) {
    RadioButton(selected, onClick = null, enabled = enabled, modifier = Modifier.padding(end = 12.dp))
    Text(name, Modifier.weight(1f), style = MaterialTheme.typography.bodyLarge, color = colors.text)
    if (detail != null) Text(detail, style = MaterialTheme.typography.labelMedium, color = colors.accent)
    if (onRemove != null) TextButton(onRemove, enabled = enabled) { Text(stringResource(R.string.position_remove), color = colors.critical) }
}

/**
 * Starting a measurement of the acoustic map from the phone, so that nobody has to walk back to the PC. Stays in view below the
 * list of positions while a PC is connected.
 */
@Composable
fun MeasurementBar(engine: Engine) {
    val map = engine.map?.takeIf { it.positions.isNotEmpty() } ?: return
    val current = map.positions.firstOrNull { it.id == engine.currentPosition?.id }
    HorizontalDivider(color = colors.border)
    Column(Modifier.fillMaxWidth().background(colors.surface).padding(horizontal = 16.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        val active = map.measure == MeasureState.Settling || map.measure == MeasureState.Measuring
        val next = map.positions.firstOrNull { it.id == map.wanted }
        val obstacle = when {
            map.measure == MeasureState.Unavailable -> R.string.measure_unavailable
            engine.mic !is MicState.On -> R.string.measure_need_microphone
            current == null -> R.string.measure_choose
            else -> null
        }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Column(Modifier.weight(1f)) {
                if (active) {
                    StatusLine(stringResource(if (map.measure == MeasureState.Settling) R.string.measure_settling else R.string.measure_running), Tone.Accent)
                    map.positions.firstOrNull { it.id == map.measuring }?.let { Hint(placeName(it)) }
                } else {
                    Text(if (obstacle != null) stringResource(obstacle) else placeName(current!!), style = MaterialTheme.typography.bodyMedium, color = colors.text)
                    if (next != null && next.id != current?.id) Hint(stringResource(R.string.position_wanted, placeName(next)))
                }
            }
            if (active) SecondaryButton(stringResource(R.string.cancel), onClick = engine::cancelMeasurement)
            else if (map.measure != MeasureState.Unavailable) PrimaryButton(stringResource(R.string.measure_here), enabled = obstacle == null) { current?.let { engine.measure(it.id) } }
        }
        if (active) MeasureProgress(map)
    }
}

/** The PC says how long a phase takes; the phone counts by itself. */
@Composable
fun MeasureProgress(map: PcMap) {
    var fraction by remember(map.measure, map.measuring) { mutableFloatStateOf(0f) }
    LaunchedEffect(map.measure, map.measuring) {
        val start = withFrameNanos { it }
        while (map.phaseSeconds > 0) withFrameNanos { fraction = ((it - start) / 1e9 / map.phaseSeconds).toFloat().coerceAtMost(1f) }
    }
    ProgressBar { fraction }
}
