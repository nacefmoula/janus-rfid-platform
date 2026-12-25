package tn.janus.scanner

import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.NotFoundException
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.ReaderException
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader

/** Lit un code QR dans la luminance d'une image. Une image illisible est ordinaire : la suivante arrive aussitôt. */
internal class QrDecoder {
    private val reader = QRCodeReader()

    fun decode(luminance: ByteArray, rowStride: Int, width: Int, height: Int): String? {
        val source = PlanarYUVLuminanceSource(luminance, rowStride, height, 0, 0, width, height, false)
        // Un écran sombre peut montrer le code en négatif.
        return read(BinaryBitmap(HybridBinarizer(source))) ?: read(BinaryBitmap(HybridBinarizer(source.invert())))
    }

    private fun read(image: BinaryBitmap): String? = try {
        reader.decode(image, HINTS).text
    } catch (_: NotFoundException) {
        null
    } catch (_: ReaderException) {
        null
    } finally {
        reader.reset()
    }

    private companion object {
        val HINTS = mapOf(
            DecodeHintType.TRY_HARDER to true,
            DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE),
            // Un titre porte un prénom, parfois en arabe : son alphabet ne se devine pas.
            DecodeHintType.CHARACTER_SET to "UTF-8",
        )
    }
}
