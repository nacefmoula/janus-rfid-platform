import 'package:meta/meta.dart';

/// Heure du serveur, vue du téléphone.
///
/// L'horloge d'un téléphone peut être fausse de plusieurs minutes. Chaque réponse porte l'heure du serveur : l'écart est retenu, et
/// les preuves comme les contrôles faits sans réseau utilisent l'heure corrigée. L'horloge du téléphone n'est jamais modifiée.
class ServerClock {
  ServerClock({DateTime Function()? device}) : _device = device ?? DateTime.now;

  /// L'en-tête `Date` est à la seconde près, plus le temps du trajet : en dessous, l'écart ne veut rien dire.
  static const Duration _noise = Duration(seconds: 3);

  final DateTime Function() _device;
  Duration _offset = Duration.zero;

  /// Avance du serveur sur le téléphone.
  Duration get offset => _offset;

  /// Heure corrigée, en temps universel.
  DateTime now() => _device().toUtc().add(_offset);

  /// Retient l'heure donnée par une réponse.
  void learn(DateTime serverTime) {
    final gap = serverTime.toUtc().difference(_device().toUtc());
    if ((gap - _offset).abs() > _noise) {
      _offset = gap.abs() > _noise ? gap : Duration.zero;
    }
  }

  /// Reprend l'écart retenu lors de la dernière utilisation : utile si l'application s'ouvre sans réseau.
  void restore(Duration offset) => _offset = offset;

  @visibleForTesting
  DateTime get deviceTime => _device().toUtc();
}
