import 'dart:typed_data';

/// Scelle et ouvre les documents de l'application. Le contexte lie un contenu à sa place : déplacé, il ne s'ouvre plus.
abstract interface class Vault {
  Future<Uint8List> seal(Uint8List data, String context);

  /// Null si le contenu n'est pas lisible : abîmé, déplacé, ou écrit avec une clé perdue.
  Future<Uint8List?> open(Uint8List sealed, String context);

  /// Oublie la clé : tout ce qui a été scellé jusqu'ici devient illisible.
  Future<void> renew();
}
