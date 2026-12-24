import 'dart:convert';

/// Petits documents gardés dans le téléphone : session, dernières données lues, ligne du contrôleur.
///
/// L'implémentation d'Android les chiffre avec une clé du coffre matériel. Un document illisible (clé perdue, fichier abîmé) est un
/// document absent : l'application redemande au serveur, elle ne se bloque pas.
abstract interface class DocumentStore {
  Future<String?> read(String name);
  Future<void> write(String name, String text);
  Future<void> delete(String name);

  /// Efface tout sauf les noms gardés.
  Future<void> clear({Set<String> keep = const {}});
}

/// Lecture et écriture d'un document JSON.
extension JsonDocuments on DocumentStore {
  Future<Object?> readJson(String name) async {
    final text = await read(name);
    if (text == null) {
      return null;
    }
    try {
      return jsonDecode(text);
    } on FormatException {
      await delete(name);
      return null;
    }
  }

  Future<void> writeJson(String name, Object value) => write(name, jsonEncode(value));
}
