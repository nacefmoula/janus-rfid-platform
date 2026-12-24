package tn.janus.device

import android.os.Build
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.ProviderException
import java.security.Signature
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec

/**
 * Clé P-256 du téléphone (ADR-014). Elle naît dans l'Android Keystore, dans une puce dédiée si le téléphone en a une, et n'en sort
 * jamais : l'application lui demande seulement de signer.
 */
internal class DeviceKey {
    private val store: KeyStore = KeyStore.getInstance(PROVIDER).apply { load(null) }

    /** Coordonnées x puis y, 64 octets. */
    @Synchronized
    fun publicPoint(): ByteArray {
        val certificate = store.getCertificate(ALIAS) ?: run {
            // Présente mais illisible à cet instant : en créer une autre fermerait la session de la personne pour rien.
            check(!store.containsAlias(ALIAS)) { "key busy" }
            create()
            store.getCertificate(ALIAS)
        }
        val point = (certificate.publicKey as ECPublicKey).w
        return EcFormat.fixed(point.affineX) + EcFormat.fixed(point.affineY)
    }

    /** Signature r puis s, 64 octets. */
    @Synchronized
    fun sign(message: ByteArray): ByteArray {
        val key = store.getKey(ALIAS, null) as? PrivateKey ?: throw IllegalStateException("no key")
        val signature = Signature.getInstance("SHA256withECDSA").run {
            initSign(key)
            update(message)
            sign()
        }
        return EcFormat.rawFromDer(signature)
    }

    @Synchronized
    fun destroy() {
        store.deleteEntry(ALIAS)
    }

    private fun create() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            try {
                return generate(strongBox = true)
            } catch (_: ProviderException) {
                // Pas de puce dédiée, ou une puce en panne (certains téléphones ne le disent qu'ainsi) : l'environnement sécurisé du
                // processeur garde la clé.
            }
        }
        generate(strongBox = false)
    }

    private fun generate(strongBox: Boolean) {
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
            .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
            .setDigests(KeyProperties.DIGEST_SHA256)
        if (strongBox && Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            spec.setIsStrongBoxBacked(true)
        }
        KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, PROVIDER).run {
            initialize(spec.build())
            generateKeyPair()
        }
    }

    private companion object {
        const val PROVIDER = "AndroidKeyStore"
        const val ALIAS = "janus.device"
    }
}
