package tn.janus.device

import java.math.BigInteger
import java.security.AlgorithmParameters
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec

/** Vérifie une signature P-256 avec une clé publique : celle du serveur, puis celle du téléphone qui montre son titre (ADR-017). */
internal object SignatureCheck {
    private val curve: ECParameterSpec by lazy {
        AlgorithmParameters.getInstance("EC").run {
            init(ECGenParameterSpec("secp256r1"))
            getParameterSpec(ECParameterSpec::class.java)
        }
    }

    /** Faux aussi pour une clé hors de la courbe ou une signature mal formée : ce texte vient d'un code que n'importe qui peut écrire. */
    fun verify(point: ByteArray, message: ByteArray, signature: ByteArray): Boolean {
        if (point.size != 64 || signature.size != 64) {
            return false
        }
        return try {
            val place = ECPoint(BigInteger(1, point.copyOfRange(0, 32)), BigInteger(1, point.copyOfRange(32, 64)))
            val key = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(place, curve))
            Signature.getInstance("SHA256withECDSA").run {
                initVerify(key)
                update(message)
                verify(EcFormat.derFromRaw(signature))
            }
        } catch (_: GeneralSecurityException) {
            false
        } catch (_: IllegalArgumentException) {
            false
        }
    }
}
