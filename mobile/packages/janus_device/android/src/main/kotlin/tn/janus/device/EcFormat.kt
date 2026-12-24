package tn.janus.device

import java.math.BigInteger

/** Passage du format de signature d'Android (DER) à celui des jetons (r puis s, longueur fixe). */
internal object EcFormat {
    private const val SIZE = 32

    /** Entier positif sur exactement 32 octets. */
    fun fixed(value: BigInteger): ByteArray {
        val bytes = value.toByteArray()
        val start = if (bytes.size > SIZE && bytes[0] == 0.toByte()) bytes.size - SIZE else 0
        val length = bytes.size - start
        require(value.signum() >= 0 && length <= SIZE) { "not a P-256 number" }
        return ByteArray(SIZE).also { bytes.copyInto(it, SIZE - length, start) }
    }

    /** `SEQUENCE { INTEGER r, INTEGER s }`, longueurs sur un octet : une signature P-256 tient dans 72 octets. */
    fun rawFromDer(der: ByteArray): ByteArray {
        require(der.size in 8..72 && der[0] == 0x30.toByte() && der[1].toInt() == der.size - 2) { "bad signature" }
        val (r, next) = integer(der, 2)
        val (s, end) = integer(der, next)
        require(end == der.size) { "bad signature" }
        return fixed(r) + fixed(s)
    }

    private fun integer(der: ByteArray, at: Int): Pair<BigInteger, Int> {
        require(at + 2 <= der.size && der[at] == 0x02.toByte()) { "bad signature" }
        val end = at + 2 + der[at + 1]
        require(der[at + 1] > 0 && end <= der.size) { "bad signature" }
        return BigInteger(der.copyOfRange(at + 2, end)) to end
    }
}
