package tn.janus.scanner

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import io.flutter.embedding.engine.plugins.FlutterPlugin
import io.flutter.embedding.engine.plugins.activity.ActivityAware
import io.flutter.embedding.engine.plugins.activity.ActivityPluginBinding
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.PluginRegistry

/** Ouvre l'écran de lecture et rend ce qu'il a lu, une demande à la fois. */
class JanusScannerPlugin : FlutterPlugin, ActivityAware, MethodChannel.MethodCallHandler, PluginRegistry.ActivityResultListener {
    private lateinit var channel: MethodChannel
    private var binding: ActivityPluginBinding? = null
    private var waiting: MethodChannel.Result? = null

    override fun onAttachedToEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        channel = MethodChannel(binding.binaryMessenger, "janus/scanner").also { it.setMethodCallHandler(this) }
    }

    override fun onDetachedFromEngine(binding: FlutterPlugin.FlutterPluginBinding) = channel.setMethodCallHandler(null)

    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        if (call.method != "scan") {
            return result.notImplemented()
        }
        val activity = binding?.activity
        if (activity == null || waiting != null || !activity.packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY)) {
            return result.error("camera", "unavailable", null)
        }
        waiting = result
        val intent = Intent(activity, ScanActivity::class.java)
        for (name in ScanActivity.TEXTS) {
            intent.putExtra(name, call.argument<String>(name))
        }
        @Suppress("DEPRECATION") // Un greffon Flutter reçoit ses résultats par cette voie.
        activity.startActivityForResult(intent, REQUEST)
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?): Boolean {
        if (requestCode != REQUEST) {
            return false
        }
        val result = waiting ?: return true
        waiting = null
        when (resultCode) {
            Activity.RESULT_OK -> result.success(data?.getStringExtra(ScanActivity.VALUE))
            ScanActivity.REFUSED -> result.error("camera", "refused", null)
            ScanActivity.NO_CAMERA -> result.error("camera", "unavailable", null)
            else -> result.success(null)
        }
        return true
    }

    override fun onAttachedToActivity(binding: ActivityPluginBinding) {
        this.binding = binding
        binding.addActivityResultListener(this)
    }

    override fun onDetachedFromActivity() {
        binding?.removeActivityResultListener(this)
        binding = null
        // Personne n'attend plus : la demande se termine comme un abandon.
        waiting?.success(null)
        waiting = null
    }

    override fun onReattachedToActivityForConfigChanges(binding: ActivityPluginBinding) = onAttachedToActivity(binding)

    override fun onDetachedFromActivityForConfigChanges() {
        binding?.removeActivityResultListener(this)
        binding = null
    }

    private companion object {
        const val REQUEST = 0x4A51
    }
}
