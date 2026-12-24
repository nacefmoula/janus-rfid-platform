package tn.janus.controle

import android.content.Intent
import android.os.Bundle
import io.flutter.embedding.android.FlutterActivity

class MainActivity : FlutterActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        // N'importe quelle application peut ouvrir cet écran et y joindre des réglages de Flutter (moteur, page de départ) : aucun n'est lu.
        intent = Intent(Intent.ACTION_MAIN)
        super.onCreate(savedInstanceState)
    }
}
