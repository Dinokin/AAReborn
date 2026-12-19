package net.areab7r.aareborn.hardlinker

import android.Manifest.permission.POST_NOTIFICATIONS
import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.app.job.JobInfo
import android.app.job.JobScheduler
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.content.pm.PackageManager.PERMISSION_GRANTED
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PersistableBundle
import android.os.SystemClock
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

internal enum class Phase {
    CHECKING, DOWNLOADING, WAITING, CANCELLING, COMPLETE, CANCELLED, FAILED
}

class TransferService : Service() {
    companion object {
        internal const val ID = 7842
        internal const val TREE = "tree"
        private const val CHANNEL = "hardlinker"
        private const val STATUS = "status"
        private const val UPDATE_MS = 500L
        private val waiting = "${Phase.WAITING}|Waiting for Android"
        private val cancelledStatus = "${Phase.CANCELLED}|Download cancelled"
        private val main = Handler(Looper.getMainLooper())
        // A replacement job must wait for the old writer to close its partial file.
        private val worker = Executors.newSingleThreadExecutor()
        private var current: Transfer? = null
        @Volatile private var status = ""
        private var installation = ""

        private fun prefs(context: Context): SharedPreferences {
            return context.getSharedPreferences(CHANNEL, MODE_PRIVATE)
        }

        private fun notificationsAllowed(context: Context): Boolean {
            return Build.VERSION.SDK_INT < 33 || context.checkSelfPermission(POST_NOTIFICATIONS) == PERMISSION_GRANTED
        }

        @JvmStatic
        fun inspect(activity: Activity, tree: String): String {
            return try {
                TextureSync(Transfer(activity.applicationContext, tree)).inspect()
            } catch (error: Exception) {
                "Could not check textures. ${error.message}"
            }
        }

        @JvmStatic
        @Synchronized
        fun progress(activity: Activity, tree: String): String {
            if (tree == installation)
                return status

            val saved = prefs(activity)
            if (tree != saved.getString(TREE, ""))
                return ""

            if (Build.VERSION.SDK_INT >= 34 && activity.getSystemService(JobScheduler::class.java)?.getPendingJob(ID) != null)
                return waiting

            return saved.getString(STATUS, "").orEmpty()
        }

        @JvmStatic
        @Synchronized
        fun begin(activity: Activity, tree: String): String {
            val running = current
            if (running != null)
                return if (running.tree == tree) status else "${Phase.FAILED}|Another installation is downloading."

            if (!notificationsAllowed(activity)) {
                activity.runOnUiThread { activity.requestPermissions(arrayOf(POST_NOTIFICATIONS), ID) }
            }

            installation = tree
            status = waiting
            prefs(activity).edit().putString(TREE, tree).remove(STATUS).apply()
            try {
                if (Build.VERSION.SDK_INT >= 34) {
                    val extras = PersistableBundle()
                    extras.putString(TREE, tree)
                    val network = NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build()
                    val job = JobInfo.Builder(ID, ComponentName(activity, TransferJob::class.java))
                        .setUserInitiated(true)
                        .setRequiredNetwork(network)
                        .setExtras(extras).build()
                    if (activity.getSystemService(JobScheduler::class.java)?.schedule(job) != JobScheduler.RESULT_SUCCESS)
                        status = "${Phase.FAILED}|Android could not schedule the download."
                } else {
                    val intent = Intent(activity, TransferService::class.java).putExtra(TREE, tree)
                    if (Build.VERSION.SDK_INT >= 26)
                        activity.startForegroundService(intent)
                    else
                        activity.startService(intent)
                }
            } catch (error: RuntimeException) {
                status = "${Phase.FAILED}|Android could not start the download."
            }

            return status
        }

        @JvmStatic
        fun cancel(activity: Activity) {
            requestCancel(activity)
        }

        @Synchronized
        private fun requestCancel(context: Context) {
            val running = current
            if (running != null) {
                running.cancelled.set(true)
                status = "${Phase.CANCELLING}|Cancelling…"
                return
            }

            if (Build.VERSION.SDK_INT >= 34)
                context.getSystemService(JobScheduler::class.java)?.cancel(ID)
            else
                context.stopService(Intent(context, TransferService::class.java))

            status = cancelledStatus
            prefs(context).edit().putString(STATUS, status).apply()
        }

        @Synchronized
        internal fun start(owner: Service, tree: String, finished: () -> Unit): Transfer {
            val transfer = Transfer(owner, tree)
            installation = tree
            current = transfer
            status = "${Phase.CHECKING}|Checking textures…"
            worker.execute { transfer.execute(finished) }

            return transfer
        }

        @Synchronized
        private fun finish(transfer: Transfer, outcome: String, finished: () -> Unit) {
            if (current !== transfer)
                return

            current = null
            status = if (transfer.cancelled.get()) cancelledStatus else outcome
            prefs(transfer.owner).edit().putString(STATUS, status).apply()
            finished()
        }

        @Synchronized
        internal fun stopped(transfer: Transfer?, user: Boolean): Boolean {
            if (transfer == null || current !== transfer)
                return false

            val cancelled = transfer.cancelled.getAndSet(true)
            val retry = !user && !cancelled
            current = null
            status = if (retry) waiting else cancelledStatus

            return retry
        }

        @Suppress("DEPRECATION")
        internal fun notification(context: Context, message: String, percent: Int): Notification {
            val builder = if (Build.VERSION.SDK_INT >= 26) {
                val channel = NotificationChannel(CHANNEL, "Hardlinker", NotificationManager.IMPORTANCE_LOW)
                context.getSystemService(NotificationManager::class.java)?.createNotificationChannel(channel)
                Notification.Builder(context, CHANNEL)
            } else {
                Notification.Builder(context)
            }

            val cancel = PendingIntent.getBroadcast(context, ID, Intent(context, Cancel::class.java), PendingIntent.FLAG_IMMUTABLE)
            return builder.setSmallIcon(android.R.drawable.stat_sys_download).setContentTitle("Hardlinker")
                .setContentText(message).setProgress(100, percent.coerceAtLeast(0), percent < 0).setOngoing(true)
                .addAction(Notification.Action.Builder(null, "Cancel", cancel).build()).build()
        }
    }

    class Cancel : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            requestCancel(context)
        }
    }

    internal class Transfer(val owner: Context, val tree: String) {
        val cancelled = AtomicBoolean()
        private var lastUpdate = 0L
        private var lastPhase: Phase? = null

        fun check() {
            if (cancelled.get())
                throw InterruptedException()
        }

        fun report(phase: Phase, message: String, percent: Int = -1) {
            check()
            val now = SystemClock.elapsedRealtime()
            if (phase == lastPhase && now - lastUpdate < UPDATE_MS && percent != 100)
                return

            lastPhase = phase
            lastUpdate = now
            status = "$phase|$message|$percent"
            if (notificationsAllowed(owner))
                owner.getSystemService(NotificationManager::class.java)?.notify(ID, notification(owner, message, percent))
        }

        fun execute(finished: () -> Unit) {
            val outcome = try {
                "${Phase.COMPLETE}|${TextureSync(this).sync()}"
            } catch (stopped: InterruptedException) {
                cancelledStatus
            } catch (error: Exception) {
                "${Phase.FAILED}|${error.message ?: "Could not update textures."}"
            }

            main.post { finish(this, outcome, finished) }
        }
    }

    override fun onStartCommand(intent: Intent, flags: Int, startId: Int): Int {
        startForeground(ID, notification(this, "Checking textures…", -1))
        start(this, intent.getStringExtra(TREE)!!) { stopSelf(startId) }

        return START_REDELIVER_INTENT
    }

    override fun onBind(intent: Intent): IBinder? {
        return null
    }
}
