package tn.janus.device

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import java.io.File
import java.io.FileOutputStream
import java.security.KeyStore
import java.security.SecureRandom
import javax.crypto.AEADBadTagException
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Chiffrement de la mémoire de l'application. Une clé de données au hasard chiffre les documents ; elle-même est enveloppée par une clé
 * de l'Android Keystore, qui ne sort pas du matériel. Une copie des fichiers sur un autre appareil est donc illisible.
 *
 * La clé enveloppée est dans `noBackupFilesDir` : une sauvegarde d'Android ne l'emporte pas.
 */
internal class Vault(private val file: File, private val wrapper: KeyWrapper, private val random: SecureRandom = SecureRandom()) {
    private var dataKey: SecretKey? = null

    @Synchronized
    fun seal(plain: ByteArray, context: ByteArray): ByteArray = Aead.seal(key(), plain, context, random)

    /** Null si le contenu n'est pas lisible avec cette clé : fichier abîmé, déplacé, ou clé perdue. */
    @Synchronized
    fun open(sealed: ByteArray, context: ByteArray): ByteArray? = try {
        Aead.open(key(), sealed, context)
    } catch (_: AEADBadTagException) {
        null
    } catch (_: IllegalArgumentException) {
        null
    }

    /** Oublie la clé : tout ce qu'elle a scellé devient illisible, même retrouvé dans la mémoire effacée du téléphone. */
    @Synchronized
    fun renew() {
        check(!file.exists() || file.delete()) { "vault not erased" }
        dataKey = null
    }

    private fun key(): SecretKey = dataKey ?: (unwrap() ?: create()).also { dataKey = it }

    /**
     * Null seulement si la clé est perdue pour de bon. Un Keystore momentanément indisponible lève une exception : recréer la clé à ce
     * moment-là effacerait les contrôles pas encore envoyés.
     */
    private fun unwrap(): SecretKey? {
        if (!file.exists()) {
            return null
        }
        return try {
            SecretKeySpec(wrapper.unwrap(file.readBytes()), "AES")
        } catch (_: AEADBadTagException) {
            null
        } catch (_: KeyPermanentlyInvalidatedException) {
            null
        } catch (_: LostWrappingKey) {
            null
        } catch (_: IllegalArgumentException) {
            null
        }
    }

    private fun create(): SecretKey {
        val bytes = ByteArray(32).also(random::nextBytes)
        val fresh = File(file.path + ".new")
        FileOutputStream(fresh).use {
            it.write(wrapper.wrap(bytes))
            it.fd.sync()
        }
        check(fresh.renameTo(file)) { "vault not written" }
        return SecretKeySpec(bytes, "AES")
    }

    companion object {
        fun of(context: Context): Vault = Vault(File(context.noBackupFilesDir, "janus.vault"), KeystoreWrapper())
    }
}

/** La clé d'enveloppe n'existe plus. */
internal class LostWrappingKey : Exception()

/** Enveloppe la clé de données. */
internal interface KeyWrapper {
    fun wrap(key: ByteArray): ByteArray
    fun unwrap(wrapped: ByteArray): ByteArray
}

/** Enveloppe par une clé AES de l'Android Keystore. */
internal class KeystoreWrapper : KeyWrapper {
    private val store: KeyStore = KeyStore.getInstance(PROVIDER).apply { load(null) }

    override fun wrap(key: ByteArray): ByteArray {
        val cipher = Cipher.getInstance(Aead.TRANSFORMATION)
        // Le Keystore choisit lui-même le nombre unique : il refuse celui de l'application.
        cipher.init(Cipher.ENCRYPT_MODE, current() ?: create())
        return cipher.iv + cipher.doFinal(key)
    }

    override fun unwrap(wrapped: ByteArray): ByteArray = Aead.open(current() ?: throw LostWrappingKey(), wrapped, ByteArray(0))

    private fun current(): SecretKey? = store.getKey(ALIAS, null) as SecretKey?

    private fun create(): SecretKey = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, PROVIDER).run {
        init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        generateKey()
    }

    private companion object {
        const val PROVIDER = "AndroidKeyStore"
        const val ALIAS = "janus.vault"
    }
}

/** AES-256-GCM : nombre unique de 12 octets, puis contenu et sceau. Le contexte lie le contenu à sa place. */
internal object Aead {
    const val TRANSFORMATION = "AES/GCM/NoPadding"
    private const val NONCE = 12
    private const val TAG_BITS = 128

    fun seal(key: SecretKey, plain: ByteArray, context: ByteArray, random: SecureRandom): ByteArray {
        val nonce = ByteArray(NONCE).also(random::nextBytes)
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, key, GCMParameterSpec(TAG_BITS, nonce))
        cipher.updateAAD(context)
        return nonce + cipher.doFinal(plain)
    }

    fun open(key: SecretKey, sealed: ByteArray, context: ByteArray): ByteArray {
        require(sealed.size >= NONCE + TAG_BITS / 8) { "too short" }
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(TAG_BITS, sealed, 0, NONCE))
        cipher.updateAAD(context)
        return cipher.doFinal(sealed, NONCE, sealed.size - NONCE)
    }
}
