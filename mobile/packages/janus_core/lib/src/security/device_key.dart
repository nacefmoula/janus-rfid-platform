import 'dart:typed_data';

/// Point public d'une clé P-256.
final class PublicPoint {
  PublicPoint(this.x, this.y) {
    if (x.length != 32 || y.length != 32) {
      throw ArgumentError('A P-256 coordinate has 32 bytes.');
    }
  }

  final Uint8List x;
  final Uint8List y;
}

/// Clé du téléphone (ADR-014). Elle naît dans le coffre matériel et n'en sort jamais : on lui demande seulement de signer.
///
/// Sur Android, `janus_device` l'appuie sur l'Android Keystore. Les tests ont une clé logicielle.
abstract interface class DeviceKey {
  /// Clé en place ; crée une clé s'il n'y en a pas.
  Future<PublicPoint> publicPoint();

  /// Signature ECDSA P-256 de SHA-256([message]), en 64 octets : r puis s (JOSE, pas DER).
  Future<Uint8List> sign(Uint8List message);

  /// Détruit la clé : la session qui lui était liée ne peut plus servir, même si le serveur n'a pas été prévenu.
  Future<void> destroy();
}
