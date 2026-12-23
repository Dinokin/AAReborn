package net.areab7r.aareborn.hardlinker

import android.app.job.JobParameters
import android.app.job.JobService

class TransferJob : JobService() {
    private var transfer: TransferService.Transfer? = null

    override fun onStartJob(params: JobParameters): Boolean {
        setNotification(params, TransferService.ID, TransferService.notification(this, "Checking textures…", -1), JOB_END_NOTIFICATION_POLICY_REMOVE)
        transfer = TransferService.start(this, params.extras.getString(TransferService.TREE)!!, params.extras.getBoolean(TransferService.DOWNLOAD)) { jobFinished(params, false) }

        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        return TransferService.stopped(transfer, params.stopReason == JobParameters.STOP_REASON_USER)
    }
}
