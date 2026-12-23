package tn.janus.scanner

import com.google.zxing.BarcodeFormat
import com.google.zxing.qrcode.QRCodeWriter
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class QrDecoderTest {
    private val text = "JANUS1:voyageur-42\nmot-de-passe-provisoire"

    /** Image comme la donne l'appareil photo : des lignes plus longues que l'image, et le code quelque part au milieu. */
    private fun picture(width: Int, height: Int, stride: Int, negative: Boolean = false): ByteArray {
        val code = QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 300, 300)
        val light = if (negative) 20 else 235
        val dark = if (negative) 235 else 20
        return ByteArray(stride * height) { light.toByte() }.also { bytes ->
            for (y in 0 until 300) for (x in 0 until 300) if (code[x, y]) bytes[(y + 90) * stride + x + 170] = dark.toByte()
        }
    }

    @Test
    fun `a code is read in a camera picture, even in negative`() {
        val decoder = QrDecoder()
        assertEquals(text, decoder.decode(picture(640, 480, 704), 704, 640, 480))
        assertEquals(text, decoder.decode(picture(640, 480, 640, negative = true), 640, 640, 480))
    }

    @Test
    fun `a picture without code is ordinary`() {
        assertNull(QrDecoder().decode(ByteArray(640 * 480) { (it * 31).toByte() }, 640, 640, 480))
        assertNull(QrDecoder().decode(ByteArray(640 * 480), 640, 640, 480))
    }
}
