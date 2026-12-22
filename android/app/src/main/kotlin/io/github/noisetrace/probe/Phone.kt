package io.github.noisetrace.probe

import android.Manifest
import android.annotation.SuppressLint
import android.app.ActivityManager
import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.net.Uri
import android.os.Build
import android.os.PowerManager
import android.provider.Settings
import androidx.core.content.ContextCompat
import io.github.noisetrace.probe.core.CapturePath
import io.github.noisetrace.probe.core.PhoneFacts

/** What a validation wants to know about this phone. Everything is read, nothing is changed, and nothing here needs a permission of its own. */
object Phone {
    fun facts(context: Context, paths: List<CapturePath>, bufferMs: Int?): PhoneFacts = PhoneFacts(
        maker = Build.MANUFACTURER, model = Build.MODEL, android = Build.VERSION.RELEASE, api = Build.VERSION.SDK_INT, app = BuildConfig.VERSION_NAME, emulator = isEmulator,
        microphoneAllowed = mayListen(context), inputs = inputs(context), paths = paths, bufferMs = bufferMs, battery = battery(context),
        powerSave = context.getSystemService(PowerManager::class.java).isPowerSaveMode,
    )

    fun mayListen(context: Context) = ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED

    /** Results from an emulator must never look like those of a phone. The build values are read here and go nowhere. */
    val isEmulator: Boolean = Build.HARDWARE.lowercase() in setOf("goldfish", "ranchu", "vbox86", "cutf_cvm", "nox", "ttvm_x86") ||
        listOf("sdk_gphone", "Android SDK built for", "Emulator").any { it in Build.MODEL } || listOf("sdk_", "google_sdk", "vbox", "cf_x86").any { Build.PRODUCT.startsWith(it) } ||
        "Genymotion" in Build.MANUFACTURER || Build.FINGERPRINT.startsWith("generic")

    /** Kinds only: the name of a headset is often the name of its owner. */
    @SuppressLint("InlinedApi") // the newer kinds are only compared with
    private fun inputs(context: Context): List<String> = context.getSystemService(AudioManager::class.java).getDevices(AudioManager.GET_DEVICES_INPUTS).mapNotNull {
        when (it.type) {
            AudioDeviceInfo.TYPE_BUILTIN_MIC -> "built-in"
            AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_USB_ACCESSORY -> "usb"
            AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_LINE_ANALOG, AudioDeviceInfo.TYPE_LINE_DIGITAL -> "wired"
            AudioDeviceInfo.TYPE_BLUETOOTH_SCO, AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_BLE_HEADSET -> "bluetooth"
            else -> null // the telephone line, the radio, and what else counts as an input to Android
        }
    }.distinct()

    /** `optimised` is the normal state and enough on most phones, because sending sound is a visible service. */
    fun battery(context: Context): String {
        val restricted = Build.VERSION.SDK_INT >= 28 && context.getSystemService(ActivityManager::class.java).isBackgroundRestricted
        return when {
            restricted -> "restricted"
            context.getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(context.packageName) -> "unrestricted"
            else -> "optimised"
        }
    }

    /** Opens the page of the system for this app, where its battery use is set. The user changes it there, or not. */
    fun openBatterySettings(context: Context) {
        val app = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null))
        for (intent in listOf(app, Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS), Intent(Settings.ACTION_SETTINGS))) {
            try {
                context.startActivity(intent)
                return
            } catch (_: ActivityNotFoundException) { // makers leave pages out
            }
        }
    }

    /** What the battery page of some makers calls it. Others follow Android. */
    val batteryHint: Int = when (Build.MANUFACTURER.lowercase()) {
        "xiaomi", "redmi", "poco" -> R.string.battery_xiaomi
        "huawei", "honor" -> R.string.battery_huawei
        "oppo", "realme", "oneplus" -> R.string.battery_oppo
        "vivo", "iqoo" -> R.string.battery_vivo
        "samsung" -> R.string.battery_samsung
        else -> R.string.battery_other
    }
}
