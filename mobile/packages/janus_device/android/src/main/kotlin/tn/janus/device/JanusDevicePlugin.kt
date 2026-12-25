package tn.janus.device

import android.app.Activity
import android.app.Application
import android.app.KeyguardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.nfc.NfcAdapter
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.Window
import android.view.WindowManager
import android.view.WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_FULL
import android.view.WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
import io.flutter.embedding.engine.plugins.FlutterPlugin
import io.flutter.embedding.engine.plugins.activity.ActivityAware
import io.flutter.embedding.engine.plugins.activity.ActivityPluginBinding
import io.flutter.plugin.common.EventChannel
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.StandardMethodCodec
import java.util.Locale

/** Porte entre l'application et le téléphone : coffre, lecteur sans contact, signaux, réseau et protection de l'écran. */
class JanusDevicePlugin : FlutterPlugin, ActivityAware {
    private lateinit var context: Context
    private lateinit var crypto: MethodChannel
    private lateinit var phone: MethodChannel
    private lateinit var cards: EventChannel
    private lateinit var network: EventChannel
    private val reader = CardReader()
    private val key by lazy { DeviceKey() }
    private val vault by lazy { Vault.of(context) }
    private var activity: Activity? = null
    private var protectedScreen = false
    private var litScreen = false
    private var shinyScreen = false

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
        network = EventChannel(messenger, "janus/network")
        network.setStreamHandler(NetworkWatcher(context))
    }

    override fun onDetachedFromEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        crypto.setMethodCallHandler(null)
        phone.setMethodCallHandler(null)
        cards.setStreamHandler(null)
        network.setStreamHandler(null)
    }

    private fun onCrypto(call: MethodCall): Any? = when (call.method) {
        "publicPoint" -> key.publicPoint()
        "sign" -> key.sign(requireNotNull(call.arguments<ByteArray>()))
        "verify" -> SignatureCheck.verify(call.bytes("point"), call.bytes("message"), call.bytes("signature"))
        "destroyKey" -> key.destroy().let { null }
        "seal" -> vault.seal(call.bytes("data"), call.bytes("context"))
        "open" -> vault.open(call.bytes("data"), call.bytes("context"))
        "renewVault" -> vault.renew()
        else -> throw NotImplementedError()
    }

    private fun onPhone(call: MethodCall): Any? = when (call.method) {
        "name" -> name()
        "readerState" -> readerState()
        "isLocked" -> context.getSystemService(KeyguardManager::class.java).isDeviceSecure
        "bootCount" -> Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, 0)
        "openSettings" -> openSettings(requireNotNull(call.arguments<String>()))
        "dial" -> start(Intent(Intent.ACTION_DIAL, Uri.fromParts("tel", requireNotNull(call.arguments<String>()), null)))
        "signal" -> Signals.play(context, requireNotNull(call.argument<List<Int>>("pattern")), call.argument<String>("tone"))
        "protectScreen" -> protectScreen(requireNotNull(call.arguments<Boolean>()))
        "keepScreenOn" -> keepScreenOn(requireNotNull(call.arguments<Boolean>()))
        "showCode" -> showCode(requireNotNull(call.arguments<Boolean>()))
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

    private fun openSettings(name: String) = start(
        when (name) {
            "reader" -> Intent(Settings.ACTION_NFC_SETTINGS)
            "lock" -> Intent(Settings.ACTION_SECURITY_SETTINGS)
            "notifications" -> Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
            "application" -> Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null))
            else -> throw NotImplementedError()
        },
    )

    private fun start(intent: Intent) = checkNotNull(activity) { "no activity" }.startActivity(intent)

    /** Sans capture d'écran, sans enregistrement, et sans aperçu dans la liste des applications récentes. */
    private fun protectScreen(enabled: Boolean) {
        protectedScreen = enabled
        applyToWindow()
    }

    /** L'écran reste allumé pendant un contrôle : le lecteur s'arrête avec lui. */
    private fun keepScreenOn(enabled: Boolean) {
        litScreen = enabled
        applyToWindow()
    }

    /** Pleine lumière et écran allumé, le temps de montrer un code ; ensuite, le réglage de la personne revient. */
    private fun showCode(enabled: Boolean) {
        shinyScreen = enabled
        keepScreenOn(enabled)
    }

    private fun applyToWindow() {
        val window = activity?.window ?: return
        window.flag(WindowManager.LayoutParams.FLAG_SECURE, protectedScreen)
        window.flag(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON, litScreen)
        window.attributes = window.attributes.apply {
            screenBrightness = if (shinyScreen) BRIGHTNESS_OVERRIDE_FULL else BRIGHTNESS_OVERRIDE_NONE
        }
        // Une autre application ne peut ni recouvrir un bouton, ni faire toucher à travers son image.
        window.decorView.filterTouchesWhenObscured = true
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            window.setHideOverlayWindows(true)
        }
    }

    private fun Window.flag(flag: Int, on: Boolean) = if (on) addFlags(flag) else clearFlags(flag)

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
        applyToWindow()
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
