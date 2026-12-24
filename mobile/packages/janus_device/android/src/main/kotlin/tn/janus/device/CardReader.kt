package tn.janus.device

import android.app.Activity
import android.nfc.NfcAdapter
import android.nfc.Tag
import android.nfc.tech.NfcA
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import io.flutter.plugin.common.EventChannel

/**
 * Lecteur sans contact du téléphone. Il lit le numéro d'une carte, et rien d'autre : ce numéro se copie, il ne prouve pas que la carte
 * est authentique.
 *
 * Actif seulement quand un écran écoute et que l'application est devant : Android l'arrête à chaque mise en pause.
 */
internal class CardReader : EventChannel.StreamHandler {
    private val main = Handler(Looper.getMainLooper())
    private var sink: EventChannel.EventSink? = null
    private var active: Activity? = null

    /** Activité au premier plan ; null quand l'application n'est pas devant. */
    var activity: Activity? = null
        set(value) {
            field = value
            update()
        }

    override fun onListen(arguments: Any?, events: EventChannel.EventSink?) {
        sink = events
        update()
    }

    override fun onCancel(arguments: Any?) {
        sink = null
        update()
    }

    private fun update() {
        val wanted = activity.takeIf { sink != null }
        if (wanted === active) {
            return
        }
        active?.let { old -> NfcAdapter.getDefaultAdapter(old)?.takeUnless { old.isDestroyed }?.disableReaderMode(old) }
        active = wanted
        wanted?.let { current ->
            val options = Bundle().apply { putInt(NfcAdapter.EXTRA_READER_PRESENCE_CHECK_DELAY, PRESENCE_DELAY_MS) }
            NfcAdapter.getDefaultAdapter(current)?.enableReaderMode(current, ::onTag, FLAGS, options)
        }
    }

    private fun onTag(tag: Tag) {
        // Une carte Janus est de type A. Le type B (passeports, cartes d'identité) tire son numéro au hasard : l'envoyer au serveur
        // compterait une carte inconnue à chaque passage.
        val number = if (NfcA::class.java.name in tag.techList) CardNumber.of(tag.id) else ""
        main.post { sink?.success(number) }
    }

    private companion object {
        const val PRESENCE_DELAY_MS = 500
        const val FLAGS = NfcAdapter.FLAG_READER_NFC_A or NfcAdapter.FLAG_READER_NFC_B or
            NfcAdapter.FLAG_READER_SKIP_NDEF_CHECK or NfcAdapter.FLAG_READER_NO_PLATFORM_SOUNDS
    }
}

/** Numéro d'une carte, écrit comme le guichet l'a enregistré. */
internal object CardNumber {
    /** Vide pour un numéro tiré au hasard à chaque lecture (téléphone, carte bancaire, passeport) : ce n'est pas une carte Janus. */
    fun of(id: ByteArray): String =
        if (id.isEmpty() || id.size == 4 && id[0] == RANDOM) "" else id.joinToString("") { "%02X".format(it) }

    /** ISO/IEC 14443-3 : un numéro de quatre octets commençant par 08 est aléatoire. */
    private const val RANDOM: Byte = 0x08
}
