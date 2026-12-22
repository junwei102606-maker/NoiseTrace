package io.github.noisetrace.probe.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextMeasurer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.core.graphics.createBitmap
import io.github.noisetrace.probe.Engine
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.DeviceLayout
import io.github.noisetrace.probe.core.LiveSpectrum
import io.github.noisetrace.probe.core.MapPosition
import kotlin.math.ceil
import kotlin.math.hypot

/**
 * What the charts draw. New sound arrives about 23 times a second; only then is something drawn, and only the charts, not the rest
 * of the screen. The history lives in a small ring bitmap: one row per spectrum.
 */
@Stable
class LiveView(private val engine: Engine) {
    val levels = FloatArray(Engine.SPECTRUM_COLUMNS) { LiveSpectrum.FLOOR_DB }
    private val bitmap = createBitmap(Engine.SPECTRUM_COLUMNS, ROWS)
    private val row = IntArray(Engine.SPECTRUM_COLUMNS)
    val history: ImageBitmap = bitmap.asImageBitmap()
    var newest = 0
        private set
    var filled = 0
        private set
    /** Upper end of the scale in dBFS. Rises at once and falls slowly, in steps of 10. */
    var top = -40f
        private set
    private var topSince = 0L
    private var seen = 0L
    private var source: LiveSpectrum? = null

    /** Changes with every new spectrum; reading it while drawing makes the chart follow. */
    var tick by mutableLongStateOf(0)
        private set

    fun update(nowNs: Long) {
        val spectrum = engine.spectrum ?: return
        if (spectrum !== source) {
            source = spectrum
            seen = 0
            filled = 0
        }
        val count = spectrum.read(levels)
        if (count == seen) return
        seen = count
        val wanted = (ceil((levels.max() + 6) / 10) * 10).coerceIn(-70f, 0f)
        if (wanted >= top) { top = wanted; topSince = nowNs } else if (nowNs - topSince > 4_000_000_000) { top -= 10; topSince = nowNs }
        for (i in row.indices) row[i] = magma((levels[i] - (top - SPAN_DB)) / SPAN_DB)
        newest = (newest + ROWS - 1) % ROWS
        bitmap.setPixels(row, 0, row.size, 0, newest, row.size, 1)
        filled = minOf(ROWS, filled + 1)
        tick++
    }

    companion object {
        const val ROWS = 200
        const val SPAN_DB = 80f

        private val anchors = intArrayOf(0x000004, 0x1C1044, 0x4F127B, 0x812581, 0xB5367A, 0xE55064, 0xFB8761, 0xFEC287, 0xFCFDBF)
        private val table = IntArray(256) { i ->
            val p = i / 255f * (anchors.size - 1)
            val k = minOf(p.toInt(), anchors.size - 2)
            fun mix(shift: Int) = ((anchors[k] shr shift and 255) * (1 - (p - k)) + (anchors[k + 1] shr shift and 255) * (p - k)).toInt() shl shift
            0xFF shl 24 or mix(16) or mix(8) or mix(0)
        }

        private fun magma(value: Float) = table[(value * 255).toInt().coerceIn(0, 255)]
    }
}

@Composable
fun rememberLiveView(engine: Engine, active: Boolean): LiveView {
    val view = remember { LiveView(engine) }
    if (active) LaunchedEffect(view) { while (true) withFrameNanos(view::update) }
    return view
}

private val frequencyMarks = listOf(100 to "100 Hz", 1000 to "1 kHz", 10_000 to "10 kHz")

private fun DrawScope.frequencyGrid(color: Color, labels: TextMeasurer?, style: TextStyle) {
    for ((hz, text) in frequencyMarks) {
        val x = (LiveSpectrum.positionOf(hz.toDouble()) * size.width).toFloat()
        drawLine(color, Offset(x, 0f), Offset(x, size.height), 1.dp.toPx())
        val label = labels?.measure(text, style, maxLines = 1) ?: continue
        val gap = 4.dp.toPx()
        val left = if (x + gap + label.size.width > size.width) x - gap - label.size.width else x + gap
        drawText(label, topLeft = Offset(left, size.height - label.size.height - gap))
    }
}

@Composable
fun SpectrumChart(view: LiveView, description: String) {
    val c = colors
    val measurer = rememberTextMeasurer()
    val style = MaterialTheme.typography.labelSmall.copy(color = c.textMuted)
    val line = remember { Path() }
    val area = remember { Path() }
    Canvas(
        Modifier.fillMaxWidth().height(150.dp).clip(MaterialTheme.shapes.small).background(c.sunken).semantics { contentDescription = description }
    ) {
        view.tick
        for (i in 1..3) drawLine(c.gridLine, Offset(0f, size.height * i / 4), Offset(size.width, size.height * i / 4), 1.dp.toPx())
        frequencyGrid(c.gridLine, measurer, style)
        if (view.filled == 0) return@Canvas
        line.rewind()
        val n = view.levels.size
        for (i in 0 until n) {
            val x = (i + 0.5f) / n * size.width
            val y = ((view.top - view.levels[i]) / LiveView.SPAN_DB).coerceIn(0f, 1f) * size.height
            if (i == 0) line.moveTo(x, y) else line.lineTo(x, y)
        }
        area.rewind()
        area.addPath(line)
        area.lineTo(size.width, size.height)
        area.lineTo(0f, size.height)
        area.close()
        drawPath(area, c.accent.copy(alpha = 0.16f))
        drawPath(line, c.accent, style = Stroke(1.6.dp.toPx()))
    }
}

@Composable
fun WaterfallChart(view: LiveView, modifier: Modifier = Modifier) {
    val description = stringResource(R.string.waterfall_description)
    Canvas(
        modifier.fillMaxWidth().heightIn(min = 120.dp).clip(MaterialTheme.shapes.small).background(Color(0xFF000004)).semantics { contentDescription = description }
    ) {
        view.tick
        // The ring in two parts: from the newest row to the end of the bitmap, then from its beginning.
        val rowHeight = size.height / LiveView.ROWS
        val first = minOf(LiveView.ROWS - view.newest, view.filled)
        val second = view.filled - first
        fun part(from: Int, rows: Int, at: Float) {
            if (rows > 0) drawImage(
                view.history, IntOffset(0, from), IntSize(view.levels.size, rows), IntOffset(0, at.toInt()),
                IntSize(size.width.toInt(), ceil(rows * rowHeight).toInt()), filterQuality = FilterQuality.Low,
            )
        }
        part(view.newest, first, 0f)
        part(0, second, first * rowHeight)
        frequencyGrid(Color.White.copy(alpha = 0.12f), null, TextStyle.Default)
    }
}

/** Bar with the level and a mark for the highest value. */
@Composable
fun LevelBar(engine: Engine, view: LiveView) {
    val c = colors
    Canvas(Modifier.fillMaxWidth().height(10.dp).clip(MaterialTheme.shapes.extraSmall).background(c.sunken)) {
        view.tick
        val meter = engine.meter ?: return@Canvas
        if (view.filled == 0 || meter.levelDb.isNaN()) return@Canvas
        fun x(db: Double) = ((db + 90) / 90).coerceIn(0.0, 1.0).toFloat() * size.width
        drawRect(c.accent, size = Size(x(meter.levelDb), size.height))
        drawRect(c.text, Offset(x(meter.peakDb) - 1.dp.toPx(), 0f), Size(2.dp.toPx(), size.height))
    }
}

/** The drawing of a device with its positions. A tap chooses the nearest position, or any place when [onPlace] is set. */
@Composable
fun DeviceDrawing(
    layout: DeviceLayout, positions: List<MapPosition>, selected: String?, wanted: String?,
    description: String, onPlace: ((Double, Double) -> Unit)?, onSelect: (String) -> Unit,
) {
    val c = colors
    val outline = remember(layout) { PathParser().parsePathString(layout.outline).toPath() }
    val details = remember(layout) { layout.details?.let { PathParser().parsePathString(it).toPath() } }
    var box by remember { mutableStateOf(Size.Zero) }
    val ratio = layout.width / layout.height
    Canvas(
        Modifier.fillMaxWidth().wrapContentWidth().widthIn(max = DRAWING_HEIGHT * ratio).aspectRatio(ratio).semantics { contentDescription = description }
            .pointerInput(layout, positions, onPlace) {
                detectTapGestures { tap ->
                    val margin = MARGIN.toPx()
                    val x = ((tap.x - margin) / (box.width - 2 * margin)).toDouble().coerceIn(0.0, 1.0)
                    val y = ((tap.y - margin) / (box.height - 2 * margin)).toDouble().coerceIn(0.0, 1.0)
                    if (onPlace != null) onPlace(x, y)
                    else positions.filter { it.x != null && it.y != null }.minByOrNull { hypot(it.x!! - x, it.y!! - y) }
                        ?.takeIf { hypot(it.x!! - x, it.y!! - y) < 0.2 }?.let { onSelect(it.id) }
                }
            }
    ) {
        box = size
        val margin = MARGIN.toPx()
        val inner = Size(size.width - 2 * margin, size.height - 2 * margin)
        val scale = inner.width / layout.width
        withTransform({ translate(margin, margin); scale(scale, scale, Offset.Zero) }) {
            drawPath(outline, c.raised)
            drawPath(outline, c.borderStrong, style = Stroke(1.5.dp.toPx() / scale))
            details?.let { drawPath(it, c.border, style = Stroke(1.5.dp.toPx() / scale)) }
        }
        for (p in positions) {
            val center = Offset(margin + (p.x ?: continue).toFloat() * inner.width, margin + (p.y ?: continue).toFloat() * inner.height)
            val chosen = p.id == selected
            if (p.id == wanted && !chosen) drawCircle(c.attention, 15.dp.toPx(), center, style = Stroke(2.5.dp.toPx()))
            drawCircle(if (chosen) c.accent else c.surface, 9.dp.toPx(), center)
            drawCircle(if (chosen || p.measured) c.accent else c.textSecondary, 9.dp.toPx(), center, style = Stroke(2.dp.toPx()))
            if (p.measured) { // a tick, so that the colour is not the only sign
                val ink = if (chosen) c.onAccent else c.accent
                drawLine(ink, center + Offset(-4.dp.toPx(), 0f), center + Offset(-1.dp.toPx(), 3.dp.toPx()), 2.dp.toPx())
                drawLine(ink, center + Offset(-1.dp.toPx(), 3.dp.toPx()), center + Offset(4.dp.toPx(), -3.5.dp.toPx()), 2.dp.toPx())
            }
        }
    }
}

private val MARGIN = 14.dp
private val DRAWING_HEIGHT = 250.dp
