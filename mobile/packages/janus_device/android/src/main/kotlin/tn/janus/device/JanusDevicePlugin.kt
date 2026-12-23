package tn.janus.device

import android.app.Activity
import android.app.Application
import android.content.Context
import android.content.Intent
import android.nfc.NfcAdapter
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.WindowManager
import io.flutter.embedding.engine.plugins.FlutterPlugin
import io.flutter.embedding.engine.plugins.activity.ActivityAware
import io.flutter.embedding.engine.plugins.activity.ActivityPluginBinding
import io.flutter.plugin.common.EventChannel
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.StandardMethodCodec
import java.util.Locale

/** Porte entre l'application et le téléphone : coffre, lecteur sans contact et protection de l'écran. */
class JanusDevicePlugin : FlutterPlugin, ActivityAware {
    private lateinit var context: Context
    private lateinit var crypto: MethodChannel
    private lateinit var phone: MethodChannel
    private lateinit var cards: EventChannel
    private val reader = CardReader()
    private val key by lazy { DeviceKey() }
    private val vault by lazy { Vault.of(context) }
    private var activity: Activity? = null
    private var protectedScreen = false

    override fun onAttachedToEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        context = binding.applicationContext
        val messenger = binding.binaryMessenger
        // Une signature prend quelques dizaines de millisecondes dans le coffre : jamais sur le fil de l'écran.
        crypto = MethodChannel(messenger, "janus/crypto", StandardMethodCodec.INSTANCE, messenger.makeBackgroundTaskQueue())
        crypto.setMethodCallHandler { call, result -> answer(result) { onCrypto(call) } }
        phone = MethodChannel(messenger, "janus/phone")
        phone.setMethodCallHandler { call, result -> answer(result) { onPhone(call) } }
        cards = EventChannel(messenger, "janus/cards")
        cards.setStreamHandler(reader)
    }

    override fun onDetachedFromEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        crypto.setMethodCallHandler(null)
        phone.setMethodCallHandler(null)
        cards.setStreamHandler(null)
    }

    private fun onCrypto(call: MethodCall): Any? = when (call.method) {
        "publicPoint" -> key.publicPoint()
        "sign" -> key.sign(requireNotNull(call.arguments<ByteArray>()))
        "destroyKey" -> key.destroy().let { null }
        "seal" -> vault.seal(call.bytes("data"), call.bytes("context"))
        "open" -> vault.open(call.bytes("data"), call.bytes("context"))
        else -> throw NotImplementedError()
    }

    private fun onPhone(call: MethodCall): Any? = when (call.method) {
        "name" -> name()
        "readerState" -> readerState()
        "openReaderSettings" -> openReaderSettings()
        "protectScreen" -> protectScreen(requireNotNull(call.arguments<Boolean>()))
        else -> throw NotImplementedError()
    }

    /** Constructeur et modèle : assez pour reconnaître son téléphone, sans le nom que la personne lui a donné. */
    private fun name(): String {
        val maker = Build.MANUFACTURER.replaceFirstChar { it.titlecase(Locale.ROOT) }
        return if (Build.MODEL.startsWith(maker, ignoreCase = true)) Build.MODEL else "$maker ${Build.MODEL}"
    }

    private fun readerState(): String = when (NfcAdapter.getDefaultAdapter(context)?.isEnabled) {
        null -> "missing"
        false -> "off"
        true -> "ready"
    }

    private fun openReaderSettings() {
        activity?.startActivity(Intent(Settings.ACTION_NFC_SETTINGS))
    }

    /** Sans capture d'écran, sans enregistrement, et sans aperçu dans la liste des applications récentes. */
    private fun protectScreen(enabled: Boolean) {
        protectedScreen = enabled
        applyProtection()
    }

    private fun applyProtection() {
        val window = activity?.window ?: return
        if (protectedScreen) {
            window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        } else {
            window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
        }
    }

    private fun answer(result: MethodChannel.Result, work: () -> Any?) {
        try {
            result.success(work().takeUnless { it is Unit })
        } catch (_: NotImplementedError) {
            result.notImplemented()
        } catch (failure: Exception) {
            // Le type suffit au diagnostic ; le message pourrait contenir un détail de la clé.
            result.error("device", failure.javaClass.simpleName, null)
        }
    }

    // ---------------------------------------------------------------- activité

    private val lifecycle = object : Application.ActivityLifecycleCallbacks {
        override fun onActivityResumed(resumed: Activity) {
            if (resumed === activity) reader.activity = resumed
        }

        override fun onActivityPaused(paused: Activity) {
            if (paused === activity) reader.activity = null
        }

        override fun onActivityCreated(created: Activity, state: Bundle?) = Unit
        override fun onActivityStarted(started: Activity) = Unit
        override fun onActivityStopped(stopped: Activity) = Unit
        override fun onActivitySaveInstanceState(saved: Activity, state: Bundle) = Unit
        override fun onActivityDestroyed(destroyed: Activity) = Unit
    }

    override fun onAttachedToActivity(binding: ActivityPluginBinding) {
        activity = binding.activity
        applyProtection()
        binding.activity.application.registerActivityLifecycleCallbacks(lifecycle)
    }

    override fun onDetachedFromActivity() {
        activity?.application?.unregisterActivityLifecycleCallbacks(lifecycle)
        reader.activity = null
        activity = null
    }

    override fun onReattachedToActivityForConfigChanges(binding: ActivityPluginBinding) = onAttachedToActivity(binding)

    override fun onDetachedFromActivityForConfigChanges() = onDetachedFromActivity()

    private fun MethodCall.bytes(name: String): ByteArray = requireNotNull(argument(name))
}
