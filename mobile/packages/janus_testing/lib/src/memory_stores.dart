import 'dart:convert';

import 'package:janus_core/janus_core.dart';

/// Documents en mémoire. Ils passent par du texte, comme sur le disque : un objet qui ne s'écrit pas échoue ici aussi.
class MemoryDocuments implements DocumentStore {
  final Map<String, String> values = {};

  /// Coffre du téléphone qui ne répond pas, comme juste après l'allumage.
  bool busy = false;

  @override
  Future<void> clear({Set<String> keep = const {}}) async => values.removeWhere((name, _) => !keep.contains(name));

  @override
  Future<void> delete(String name) async => values.remove(name);

  @override
  Future<String?> read(String name) async => busy ? throw const PhoneFailure('busy') : values[name];

  @override
  Future<void> write(String name, String text) async => values[name] = text;
}

/// File d'envoi en mémoire, avec la possibilité de simuler un disque plein.
class MemoryOutbox implements OutboxStore {
  final Map<String, String> values = {};
  bool full = false;

  @override
  Future<void> add(OutboxItem item) => replace(item);

  @override
  Future<List<OutboxItem>> all() async => [for (final text in values.values) ?_read(text)];

  static OutboxItem? _read(String text) {
    try {
      return OutboxItem.read(Json.from(jsonDecode(text)));
    } on Unreadable {
      return null;
    }
  }

  @override
  Future<void> remove(Iterable<String> ids) async => ids.forEach(values.remove);

  @override
  Future<void> replace(OutboxItem item) async {
    if (full) {
      throw const PhoneFailure('full');
    }
    values[item.id] = jsonEncode(item.toJson());
  }
}
