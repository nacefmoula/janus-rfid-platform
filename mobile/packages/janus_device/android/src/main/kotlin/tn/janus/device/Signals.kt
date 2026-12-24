package tn.janus.device

import android.content.Context
import android.media.AudioManager
import android.media.ToneGenerator
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager

/** Réponses que l'on sent et que l'on entend, sans regarder l'écran. */
internal object Signals {
    /** [pattern] : durées en millisecondes, vibration puis silence, en commençant par une vibration. [tone] : `yes`, `no` ou rien. */
    fun play(context: Context, pattern: List<Int>, tone: String?) {
        if (pattern.isNotEmpty()) {
            val timings = LongArray(pattern.size + 1) { if (it == 0) 0 else pattern[it - 1].toLong() }
            vibrator(context)?.takeIf { it.hasVibrator() }?.vibrate(VibrationEffect.createWaveform(timings, -1))
        }
        when (tone) {
            "yes" -> beep(ToneGenerator.TONE_PROP_ACK)
            "no" -> beep(ToneGenerator.TONE_PROP_NACK)
        }
    }

    private fun vibrator(context: Context): Vibrator? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        context.getSystemService(VibratorManager::class.java)?.defaultVibrator
    } else {
        context.getSystemService(Vibrator::class.java)
    }

    /** Au volume des notifications : un téléphone en silencieux reste silencieux. */
    private fun beep(tone: Int) {
        val generator = try {
            ToneGenerator(AudioManager.STREAM_NOTIFICATION, ToneGenerator.MAX_VOLUME)
        } catch (_: RuntimeException) {
            // Le son du téléphone est occupé : la vibration et l'écran suffisent.
            return
        }
        generator.startTone(tone, TONE_MS)
        Handler(Looper.getMainLooper()).postDelayed(generator::release, TONE_MS + 100L)
    }

    private const val TONE_MS = 300
}
