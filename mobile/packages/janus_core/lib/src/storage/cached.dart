import '../foundation/failure.dart';
import '../foundation/server_clock.dart';
import 'document_store.dart';

/// Une donnée, l'heure du serveur à laquelle elle a été lue, et si elle vient du téléphone faute de réponse.
final class Dated<T> {
  const Dated(this.value, this.at, {this.fromPhone = false, this.failure});

  final T value;
  final DateTime at;
  final bool fromPhone;

  /// Pourquoi le serveur n'a pas pu la donner ; null si elle vient de lui, ou s'il n'a pas été interrogé.
  final Failure? failure;
}

/// Dernière réponse d'une lecture, gardée pour les moments sans réseau.
///
/// Le serveur est toujours interrogé d'abord. Sans réponse, la dernière donnée connue est rendue avec sa date : l'écran la montre
/// comme telle. Un refus du serveur, lui, n'est jamais caché par une donnée ancienne. Une donnée gardée porte le nom de la personne à
/// qui elle appartient : personne d'autre ne la lit.
class CachedReading<T> {
  CachedReading({
    required this._store,
    required this._clock,
    required this._owner,
    required this.name,
    required this._fetch,
    required this._read,
  });

  final DocumentStore _store;
  final ServerClock _clock;

  /// Personne connectée ; null quand personne ne l'est.
  final String? Function() _owner;
  final String name;
  final Future<Object?> Function() _fetch;
  final T Function(Object? body) _read;

  Future<Dated<T>> load() async {
    final owner = _owner();
    final Object? body;
    try {
      body = await _fetch();
    } on Failure catch (failure) {
      if (failure.canRetry) {
        if (await saved() case final known?) {
          return Dated(known.value, known.at, fromPhone: true, failure: failure);
        }
      }
      rethrow;
    }
    final value = _read(body);
    final at = _clock.now();
    if (owner != null && owner == _owner()) {
      try {
        await _store.writeJson(name, {'at': at.toIso8601String(), 'owner': owner, 'body': body});
      } on PhoneFailure {
        // Un téléphone plein ne garde rien pour plus tard, mais la réponse est là : on la montre.
      }
    }
    return Dated(value, at);
  }

  /// Dernière donnée connue, sans interroger le serveur.
  Future<Dated<T>?> saved() async {
    try {
      switch (await _store.readJson(name)) {
        case {'at': final String at, 'owner': final String owner, 'body': final Object? body} when owner == _owner():
          return Dated(_read(body), DateTime.parse(at), fromPhone: true);
        case null:
          return null;
        case _:
          await _store.delete(name);
      }
    } on Unreadable {
      await _store.delete(name);
    } on FormatException {
      await _store.delete(name);
    }
    return null;
  }
}
