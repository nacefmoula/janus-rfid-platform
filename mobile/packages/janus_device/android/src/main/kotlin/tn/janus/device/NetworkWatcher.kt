package tn.janus.device

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.os.Handler
import android.os.Looper
import io.flutter.plugin.common.EventChannel

/** Annonce qu'un réseau est revenu : ce qui attendait peut partir tout de suite, sans attendre le prochain essai. */
internal class NetworkWatcher(context: Context) : EventChannel.StreamHandler {
    private val manager = context.getSystemService(ConnectivityManager::class.java)
    private val main = Handler(Looper.getMainLooper())
    private var callback: ConnectivityManager.NetworkCallback? = null

    override fun onListen(arguments: Any?, events: EventChannel.EventSink?) {
        onCancel(null)
        val fresh = object : ConnectivityManager.NetworkCallback() {
            private var usable = false

            override fun onCapabilitiesChanged(network: Network, capabilities: NetworkCapabilities) {
                val now = capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
                if (now && !usable) {
                    main.post { events?.success(true) }
                }
                usable = now
            }

            override fun onLost(network: Network) {
                usable = false
            }
        }
        manager.registerDefaultNetworkCallback(fresh)
        callback = fresh
    }

    override fun onCancel(arguments: Any?) {
        callback?.let(manager::unregisterNetworkCallback)
        callback = null
    }
}
