package tn.janus.scanner

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.util.Size
import android.util.TypedValue
import android.view.Gravity
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowManager
import android.widget.Button
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import java.util.concurrent.ExecutionException
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/**
 * Lecture d'un code QR. L'image est analysée en mémoire puis jetée : rien n'est enregistré ni envoyé. L'écran est protégé des captures,
 * car le code contient un mot de passe provisoire.
 */
class ScanActivity : ComponentActivity() {
    private val analysis: ExecutorService = Executors.newSingleThreadExecutor()
    private val decoder = QrDecoder()
    private lateinit var preview: PreviewView
    private lateinit var hint: TextView
    private var done = false

    private val permission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) {
            start()
        } else {
            setResult(REFUSED)
            finish()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContentView(content())
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            start()
        } else {
            permission.launch(Manifest.permission.CAMERA)
        }
    }

    override fun onDestroy() {
        super.onDestroy()
        analysis.shutdown()
    }

    private fun start() {
        val provider = ProcessCameraProvider.getInstance(this)
        provider.addListener({
            val shown = Preview.Builder().build().also { it.surfaceProvider = preview.surfaceProvider }
            val read = ImageAnalysis.Builder()
                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                .setResolutionSelector(
                    ResolutionSelector.Builder()
                        .setResolutionStrategy(ResolutionStrategy(Size(1280, 720), ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER))
                        .build(),
                )
                .build()
                .also { it.setAnalyzer(analysis, ::analyze) }
            try {
                provider.get().run {
                    unbindAll()
                    bindToLifecycle(this@ScanActivity, CameraSelector.DEFAULT_BACK_CAMERA, shown, read)
                }
            } catch (_: ExecutionException) {
                // L'appareil photo n'a pas pu s'ouvrir : pris par une autre application, ou coupé par Android.
                noCamera()
            } catch (_: IllegalArgumentException) {
                noCamera()
            } catch (_: IllegalStateException) {
                noCamera()
            }
        }, ContextCompat.getMainExecutor(this))
    }

    private fun noCamera() {
        setResult(NO_CAMERA)
        finish()
    }

    private fun analyze(image: ImageProxy) = image.use {
        val plane = it.planes[0]
        val bytes = ByteArray(plane.buffer.remaining()).also(plane.buffer::get)
        val text = decoder.decode(bytes, plane.rowStride, it.width, it.height) ?: return@use
        runOnUiThread { onText(text) }
    }

    private fun onText(text: String) {
        if (done) {
            return
        }
        if (!text.startsWith(intent.getStringExtra("prefix").orEmpty())) {
            hint.text = intent.getStringExtra("wrong")
            return
        }
        done = true
        setResult(RESULT_OK, Intent().putExtra(VALUE, text))
        finish()
    }

    // ---------------------------------------------------------------- écran

    private fun content(): FrameLayout {
        preview = PreviewView(this).apply { scaleType = PreviewView.ScaleType.FILL_CENTER }
        val title = text(22f, bold = true).apply { text = intent.getStringExtra("title") }
        hint = text(16f).apply {
            text = intent.getStringExtra("hint")
            accessibilityLiveRegion = TextView.ACCESSIBILITY_LIVE_REGION_POLITE
        }
        val close = Button(this).apply {
            text = intent.getStringExtra("close")
            isAllCaps = false
            setTextColor(INK)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
            minHeight = dp(52)
            background = GradientDrawable().apply {
                cornerRadius = dp(26).toFloat()
                setColor(Color.WHITE)
            }
            setOnClickListener { finish() }
        }
        val panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(BAR)
            addView(title)
            addView(hint, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6) })
            addView(close, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(18) })
        }
        ViewCompat.setOnApplyWindowInsetsListener(panel) { view, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            view.setPadding(dp(22) + bars.left, dp(20), dp(22) + bars.right, dp(20) + bars.bottom)
            insets
        }
        val frame = FrameLayout(this).apply {
            foreground = GradientDrawable().apply {
                cornerRadius = dp(28).toFloat()
                setStroke(dp(5), Color.WHITE)
            }
        }
        return FrameLayout(this).apply {
            addView(preview, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            addView(frame, FrameLayout.LayoutParams(dp(250), dp(250), Gravity.CENTER).apply { bottomMargin = dp(90) })
            addView(panel, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.BOTTOM))
        }
    }

    private fun text(size: Float, bold: Boolean = false) = TextView(this).apply {
        setTextColor(Color.WHITE)
        setTextSize(TypedValue.COMPLEX_UNIT_SP, size)
        if (bold) setTypeface(typeface, android.graphics.Typeface.BOLD)
    }

    private fun dp(value: Int): Int = (value * resources.displayMetrics.density).toInt()

    internal companion object {
        const val VALUE = "value"
        const val NO_CAMERA = 2
        const val REFUSED = 3
        val TEXTS = listOf("prefix", "title", "hint", "wrong", "close")
        private const val BAR = 0xFF0E1F4D.toInt()
        private const val INK = 0xFF0E1A33.toInt()
    }
}
