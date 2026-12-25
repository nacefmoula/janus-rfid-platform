/// Appareil photo de papier, pour les tests des applications.
library;

import 'janus_scanner.dart';

/// Rend le code posé dans [text], s'il est de la forme demandée.
class FakeScanner implements CodeScanner {
  /// Texte que l'appareil photo a sous les yeux ; null si la personne referme.
  String? text;

  /// L'appareil photo ne peut pas servir.
  ScanUnavailable<Object>? problem;

  /// Textes du dernier écran de lecture.
  ScannerTexts? texts;

  @override
  Future<ScanResult<T>> scan<T extends Object>(CodeShape<T> shape, ScannerTexts texts) async {
    this.texts = texts;
    if (problem case final problem?) {
      return ScanUnavailable(refused: problem.refused);
    }
    final value = (text?.startsWith(shape.prefix) ?? false) ? shape.parse(text!) : null;
    return value == null ? const ScanCancelled() : Scanned(value);
  }
}
