package io.github.noisetrace.probe.ui

import android.content.pm.PackageManager
import androidx.activity.compose.LocalActivity
import androidx.camera.compose.CameraXViewfinder
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.core.SurfaceRequest
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.lifecycle.awaitInstance
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.ReaderException
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import io.github.noisetrace.probe.R
import io.github.noisetrace.probe.core.PairingLink
import io.github.noisetrace.probe.core.ScannedCode
import java.util.concurrent.Executors
import kotlinx.coroutines.awaitCancellation

/** Reads the code from the screen of the PC, with the camera or as pasted text. */
@Composable
fun ScanScreen(onFound: (PairingLink) -> Unit) {
    val activity = LocalActivity.current!!
    val hasCamera = remember { activity.packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY) }
    var camera by remember { mutableStateOf(hasCamera && Permission.Camera.isGranted(activity)) }
    var pasting by remember { mutableStateOf(!hasCamera) }
    var mistake by remember { mutableStateOf<Int?>(null) }
    var done by remember { mutableStateOf(false) }
    val permission = rememberPermission(Permission.Camera)
    fun check(text: String) {
        if (done) return
        when (val code = PairingLink.parse(text)) {
            is ScannedCode.Pairing -> { done = true; onFound(code.link) }
            ScannedCode.Foreign -> mistake = R.string.scan_foreign
            ScannedCode.BrowserOnly -> mistake = R.string.scan_browser_only
            ScannedCode.NewerVersion -> mistake = R.string.scan_newer
            ScannedCode.NotLocal -> mistake = R.string.scan_not_local
        }
    }

    Panel {
        Body(stringResource(R.string.scan_step))
        if (camera && !pasting) {
            Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) {
                Box(Modifier.widthIn(max = 420.dp).fillMaxWidth().aspectRatio(1f).clip(MaterialTheme.shapes.medium).border(2.dp, colors.accent, MaterialTheme.shapes.medium)) {
                    CameraPreview(Modifier.fillMaxSize()) { check(it) }
                }
            }
        }
        if (!pasting) Mistake(mistake)
        if (pasting) {
            var text by remember { mutableStateOf("") }
            Body(stringResource(R.string.scan_no_camera))
            OutlinedTextField(
                text, { text = it.take(400); mistake = null }, Modifier.fillMaxWidth().testTag("link"), singleLine = true, label = { Text(stringResource(R.string.scan_link)) },
                keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, keyboardType = KeyboardType.Uri, imeAction = ImeAction.Done),
                keyboardActions = KeyboardActions(onDone = { check(text) }),
            )
            PrimaryButton(stringResource(R.string.pc_connect), enabled = text.isNotBlank()) { check(text) }
            Mistake(mistake) // below the button, which must not move under the finger when the note comes or goes
        }
        if (hasCamera && (pasting || !camera)) {
            val open = { permission { camera = true; pasting = false; mistake = null } }
            if (pasting) SecondaryButton(stringResource(R.string.scan_allow_camera), onClick = open)
            else PrimaryButton(stringResource(R.string.scan_allow_camera), onClick = open)
        }
        if (!pasting) SecondaryButton(stringResource(R.string.scan_paste)) { pasting = true; mistake = null }
        Hint(stringResource(R.string.scan_trust))
    }
}

@Composable
private fun Mistake(text: Int?) {
    if (text != null) Note(stringResource(text), null, Tone.Attention)
}

@Composable
private fun CameraPreview(modifier: Modifier, onText: (String) -> Unit) {
    val context = LocalActivity.current!!
    val owner = LocalLifecycleOwner.current
    var surface by remember { mutableStateOf<SurfaceRequest?>(null) }
    LaunchedEffect(owner) {
        val provider = ProcessCameraProvider.awaitInstance(context)
        val executor = Executors.newSingleThreadExecutor()
        val preview = Preview.Builder().build().apply { setSurfaceProvider { surface = it } }
        val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
        analysis.setAnalyzer(executor, CodeReader { text -> context.runOnUiThread { onText(text) } })
        try {
            val selector = if (provider.hasCamera(CameraSelector.DEFAULT_BACK_CAMERA)) CameraSelector.DEFAULT_BACK_CAMERA else CameraSelector.DEFAULT_FRONT_CAMERA
            provider.bindToLifecycle(owner, selector, preview, analysis)
            awaitCancellation()
        } catch (_: IllegalArgumentException) {
            // No usable camera: the picture stays empty, pasting remains.
        } finally {
            provider.unbindAll()
            executor.shutdown()
        }
    }
    surface?.let { CameraXViewfinder(it, modifier) }
}

/** Looks for a code in the brightness of each picture. The pictures are not kept. */
private class CodeReader(private val onText: (String) -> Unit) : ImageAnalysis.Analyzer {
    private val decoder = QrDecoder()
    private var pixels = ByteArray(0)

    override fun analyze(image: ImageProxy) {
        image.use {
            val plane = it.planes[0]
            val size = plane.buffer.remaining()
            if (pixels.size < size) pixels = ByteArray(size)
            plane.buffer.get(pixels, 0, size)
            decoder.decode(pixels, plane.rowStride, it.width, it.height)?.let(onText)
        }
    }
}

/** Reads a QR code of any orientation out of a grey picture, one byte per pixel. */
class QrDecoder {
    private val reader = QRCodeReader()
    private val hints = mapOf(DecodeHintType.TRY_HARDER to true)

    fun decode(pixels: ByteArray, rowStride: Int, width: Int, height: Int): String? {
        val source = PlanarYUVLuminanceSource(pixels, rowStride, height, 0, 0, width, height, false)
        // Dark on light as printed, and light on dark as some screens in dark mode show it.
        for (s in listOf(source, source.invert())) {
            try {
                return reader.decode(BinaryBitmap(HybridBinarizer(s)), hints).text
            } catch (_: ReaderException) {
            } finally {
                reader.reset()
            }
        }
        return null
    }
}
