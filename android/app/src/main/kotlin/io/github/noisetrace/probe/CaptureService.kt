package io.github.noisetrace.probe

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat

/**
 * Keeps the microphone and the connection alive while sound is recorded or sent, also with the screen off. It does nothing itself:
 * it is the visible sign, with a stop button, that Android and the user are entitled to. [Engine] starts and stops it.
 */
class CaptureService : Service() {
    private var awake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        running = this
        val channel = NotificationChannel(CHANNEL, getString(R.string.notification_channel), NotificationManager.IMPORTANCE_LOW)
        getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        awake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "noisetrace:capture").apply { acquire(MAX_HOURS * 3_600_000L) }
        @Suppress("DEPRECATION") // its replacement only works with the screen on
        wifi = applicationContext.getSystemService(WifiManager::class.java).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "noisetrace:capture").apply { acquire() }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == STOP) {
            engine.stopMicrophone()
            return START_NOT_STICKY
        }
        ServiceCompat.startForeground(this, ID, notification(), if (Build.VERSION.SDK_INT >= 30) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0)
        if (!engine.needsService) stopSelf() // stopped again before the service was up
        return START_NOT_STICKY
    }

    private val engine get() = (application as ProbeApp).engine

    private fun notification(): Notification {
        val recording = engine.recording != null
        val text = when {
            recording && engine.isLinked -> R.string.notification_both
            recording -> R.string.notification_recording
            else -> R.string.notification_sending
        }
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, CaptureService::class.java).setAction(STOP), PendingIntent.FLAG_IMMUTABLE)
        return NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_mark)
            .setContentTitle(getString(R.string.app_name))
            .setContentText(getString(text))
            .setContentIntent(open)
            .setOngoing(true)
            .setSilent(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .addAction(0, getString(R.string.notification_stop), stop)
            .build()
    }

    override fun onDestroy() {
        running = null
        awake?.let { if (it.isHeld) it.release() }
        wifi?.let { if (it.isHeld) it.release() }
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL = "capture"
        private const val STOP = "io.github.noisetrace.probe.STOP"
        /** A recording cannot be longer than the WAV format allows (about 8 hours); this only guards against a forgotten lock. */
        private const val MAX_HOURS = 12

        private const val ID = 1
        private var running: CaptureService? = null

        /** Main thread. Starts the service when it is needed and brings its notification up to date, or ends it. */
        fun settle(context: Context, needed: Boolean, visible: Boolean) {
            val service = running
            val intent = Intent(context, CaptureService::class.java)
            when {
                !needed -> if (service != null) context.stopService(intent)
                service != null -> context.getSystemService(NotificationManager::class.java).notify(ID, service.notification())
                visible -> ContextCompat.startForegroundService(context, intent) // always follows a tap of the user
            }
        }
    }
}
