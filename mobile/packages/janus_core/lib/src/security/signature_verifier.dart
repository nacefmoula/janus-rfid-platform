import 'dart:typed_data';

/// Vérification d'une signature ECDSA P-256 de SHA-256, avec une clé publique. Rien n'y est secret.
///
/// Sur Android, `janus_device` l'appuie sur le système. Les tests ont une version en Dart.
abstract interface class SignatureVerifier {
  /// [point] vaut x puis y, [signature] r puis s, en 64 octets chacun. Une clé ou une signature mal formée donne faux.
  Future<bool> verify({required Uint8List point, required Uint8List message, required Uint8List signature});
}
