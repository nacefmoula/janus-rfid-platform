package tn.janus.device

import java.io.File
import java.math.BigInteger
import java.security.KeyPairGenerator
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import javax.crypto.AEADBadTagException
import kotlin.io.path.createTempDirectory
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Ce qui se vérifie sans téléphone ; le Keystore et le lecteur le sont sur l'émulateur de la CI. */
class DeviceTest {
    private val folder: File = createTempDirectory("vault").toFile()
    private val file = File(folder, "janus.vault")

    /** Enveloppe d'essai : le vrai Keystore n'existe que sur Android. */
    private class PaperWrapper(var failure: Exception? = null) : KeyWrapper {
        override fun wrap(key: ByteArray): ByteArray = key.reversedArray()
        override fun unwrap(wrapped: ByteArray): ByteArray = failure?.let { throw it } ?: wrapped.reversedArray()
    }

    @Test
    fun `a signature becomes two fixed numbers, whatever their size`() {
        val pair = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()
        val message = "janus".toByteArray()
        // Une signature sur 256 a un nombre court : cinq cents essais couvrent les formes possibles.
        repeat(500) {
            val der = Signature.getInstance("SHA256withECDSA").run {
                initSign(pair.private)
                update(message)
                sign()
            }
            val raw = EcFormat.rawFromDer(der)
            assertEquals(64, raw.size)
            val accepted = Signature.getInstance("SHA256withECDSAinP1363Format").run {
                initVerify(pair.public)
                update(message)
                verify(raw)
            }
            assertTrue(accepted)
        }
    }

    /** Titres signés par le serveur, les mêmes que dans les tests du serveur et de l'application. */
    @Test
    fun `a server signature is recognised, and nothing close to it`() {
        val cases = File("../../../../tests/data/pass-cases.json").readText()
        val key = bytes(Regex("\"serverKey\": \"([^\"]+)\"").find(cases)!!.groupValues[1])
        val codes = Regex("\"code\": \"(JP1[^\"]+)\",[^}]*\"reason\": \"VALID\"").findAll(cases).map { it.groupValues[1].split('|') }.toList()
        assertTrue(codes.size > 1)
        for (fields in codes) {
            val text = fields.take(14).joinToString("|").toByteArray()
            val signature = bytes(fields[14])
            assertTrue(SignatureCheck.verify(key, text, signature))
            assertFalse(SignatureCheck.verify(key, text + 1, signature))
            assertFalse(SignatureCheck.verify(key, text, signature.copyOf().also { it[40] = (it[40] + 1).toByte() }))
            assertFalse(SignatureCheck.verify(ByteArray(64) { 1 }, text, signature))
            assertFalse(SignatureCheck.verify(key, text, ByteArray(64)))
            assertFalse(SignatureCheck.verify(key, text, ByteArray(12)))
        }
    }

    private fun bytes(text: String): ByteArray = java.util.Base64.getUrlDecoder().decode(text)

    @Test
    fun `short and long numbers take exactly 32 bytes`() {
        assertContentEquals(ByteArray(32).also { it[31] = 1 }, EcFormat.fixed(BigInteger.ONE))
        assertContentEquals(ByteArray(32) { -1 }, EcFormat.fixed(BigInteger.TWO.pow(256) - BigInteger.ONE))
        assertFailsWith<IllegalArgumentException> { EcFormat.fixed(BigInteger.TWO.pow(256)) }
        assertFailsWith<IllegalArgumentException> { EcFormat.fixed(-BigInteger.ONE) }
    }

    @Test
    fun `a broken signature is refused`() {
        val good = byteArrayOf(0x30, 6, 2, 1, 5, 2, 1, 7)
        assertEquals(64, EcFormat.rawFromDer(good).size)
        for (bad in listOf(byteArrayOf(), good.copyOf(7), good + 0, good.copyOf().also { it[0] = 0x31 }, good.copyOf().also { it[2] = 3 }, good.copyOf().also { it[3] = 9 }, good.copyOf().also { it[6] = 0 }, good.copyOf().also { it[3] = -1 })) {
            assertFailsWith<IllegalArgumentException> { EcFormat.rawFromDer(bad) }
        }
    }

    @Test
    fun `a sealed document opens with its key, in its place only`() {
        val vault = Vault(file, PaperWrapper())
        val sealed = vault.seal("secret".toByteArray(), "session".toByteArray())
        assertFalse(String(sealed, Charsets.ISO_8859_1).contains("secret"))
        // L'application redémarre : la clé est relue du disque.
        assertEquals("secret", String(assertNotNull(Vault(file, PaperWrapper()).open(sealed, "session".toByteArray()))))
        assertNull(vault.open(sealed, "other".toByteArray()))
        assertNull(vault.open(sealed.copyOf().also { it[it.size - 1] = (it.last() + 1).toByte() }, "session".toByteArray()))
        assertNull(vault.open(ByteArray(5), "session".toByteArray()))
        assertFalse(sealed.contentEquals(vault.seal("secret".toByteArray(), "session".toByteArray())))
    }

    @Test
    fun `a lost key starts again, a busy keystore does not`() {
        val sealed = Vault(file, PaperWrapper()).seal("secret".toByteArray(), ByteArray(0))
        val before = file.readBytes()
        // Le coffre ne répond pas : rien n'est effacé, l'appel échoue et pourra être refait.
        assertFailsWith<IllegalStateException> { Vault(file, PaperWrapper(IllegalStateException("busy"))).open(sealed, ByteArray(0)) }
        assertContentEquals(before, file.readBytes())
        assertEquals("secret", String(assertNotNull(Vault(file, PaperWrapper()).open(sealed, ByteArray(0)))))
        for (lost in listOf(LostWrappingKey(), AEADBadTagException())) {
            assertNull(Vault(file, PaperWrapper(lost)).open(sealed, ByteArray(0)))
        }
        val again = Vault(file, PaperWrapper())
        assertEquals("next", String(assertNotNull(again.open(again.seal("next".toByteArray(), ByteArray(0)), ByteArray(0)))))
    }

    @Test
    fun `a card number is written as the counter wrote it`() {
        assertEquals("04A1B2C3D4E5F6", CardNumber.of(byteArrayOf(4, 0xA1.toByte(), 0xB2.toByte(), 0xC3.toByte(), 0xD4.toByte(), 0xE5.toByte(), 0xF6.toByte())))
        assertEquals("0A0B0C0D", CardNumber.of(byteArrayOf(10, 11, 12, 13)))
        // Numéro aléatoire d'un téléphone ou d'une carte bancaire.
        assertEquals("", CardNumber.of(byteArrayOf(8, 1, 2, 3)))
        assertEquals("", CardNumber.of(ByteArray(0)))
    }

    @Test
    fun `renewing the vault makes everything sealed before unreadable`() {
        val vault = Vault(file, PaperWrapper())
        val context = "document/session".toByteArray()
        val sealed = vault.seal("amira".toByteArray(), context)
        assertContentEquals("amira".toByteArray(), vault.open(sealed, context))
        vault.renew()
        assertNull(vault.open(sealed, context))
        assertContentEquals("leila".toByteArray(), vault.open(vault.seal("leila".toByteArray(), context), context))
        vault.renew()
        vault.renew()
    }
}
