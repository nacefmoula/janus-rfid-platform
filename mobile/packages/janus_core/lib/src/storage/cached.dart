import '../foundation/failure.dart';
import '../foundation/server_clock.dart';
import 'document_store.dart';

/// Une donnée, l'heure du serveur à laquelle elle a été lue, et si elle vient du téléphone faute de réseau.
final class Dated<T> {
  const Dated(this.value, this.at, {this.fromPhone = false});

  final T value;
  final DateTime at;
  final bool fromPhone;
}

/// Dernière réponse d'une lecture, gardée pour les moments sans réseau.
///
/// Le serveur est toujours interrogé d'abord. Sans réponse, la dernière donnée connue est rendue avec sa date : l'écran la montre
/// comme telle. Un refus du serveur, lui, n'est jamais caché par une donnée ancienne.
class CachedReading<T> {
  CachedReading({
    required this._store,
    required this._clock,
    required this.name,
    required this._fetch,
    required this._read,
  });

  final DocumentStore _store;
  final ServerClock _clock;
  final String name;
  final Future<Object?> Function() _fetch;
  final T Function(Object? body) _read;

  Future<Dated<T>> load() async {
    final Object? body;
    try {
      body = await _fetch();
    } on Failure catch (failure) {
      if (failure.canRetry) {
        if (await saved() case final known?) {
          return known;
        }
      }
      rethrow;
    }
    final value = _read(body);
    final at = _clock.now();
    await _store.writeJson(name, {'at': at.toIso8601String(), 'body': body});
    return Dated(value, at);
  }

  /// Dernière donnée connue, sans interroger le serveur.
  Future<Dated<T>?> saved() async {
    try {
      if (await _store.readJson(name) case {'at': final String at, 'body': final Object? body}) {
        return Dated(_read(body), DateTime.parse(at), fromPhone: true);
      }
    } on Unreadable {
      await _store.delete(name);
    } on FormatException {
      await _store.delete(name);
    }
    return null;
  }
}
