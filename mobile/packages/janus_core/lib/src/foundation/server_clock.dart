import 'dart:async';

import 'package:meta/meta.dart';

/// Temps écoulé depuis l'allumage du téléphone. Contrairement à son horloge, personne ne peut le régler.
typedef Uptime = Duration Function();

/// Ce que l'horloge a appris, à garder pour un démarrage sans réseau.
@immutable
final class ClockMemory {
  const ClockMemory({required this.offset, required this.bootedAt, required this.boot, required this.seen});

  factory ClockMemory.read(Object? json) => switch (json) {
    {'offset': final int offset, 'seen': final String seen} => ClockMemory(
      offset: Duration(milliseconds: offset),
      bootedAt: DateTime.tryParse(json['bootedAt'] as String? ?? ''),
      boot: json['boot'] as String? ?? '',
      seen: DateTime.parse(seen),
    ),
    _ => throw const FormatException('clock'),
  };

  /// Avance du serveur sur l'horloge du téléphone.
  final Duration offset;

  /// Heure du serveur à l'allumage du téléphone ; null si elle n'est pas connue.
  final DateTime? bootedAt;

  /// Allumage auquel [bootedAt] se rapporte.
  final String boot;

  /// Dernière heure du serveur connue : il est forcément plus tard.
  final DateTime seen;

  Map<String, Object?> toJson() => {
    'offset': offset.inMilliseconds,
    'bootedAt': bootedAt?.toIso8601String(),
    'boot': boot,
    'seen': seen.toIso8601String(),
  };
}

/// Heure du serveur, vue du téléphone.
///
/// L'horloge d'un téléphone peut être fausse, ou réglée exprès pour dater un contrôle à une autre heure. Chaque réponse du serveur
/// porte la sienne : elle est rapportée au temps écoulé depuis l'allumage, que personne ne règle. Après un redémarrage sans réseau, il
/// ne reste que l'horloge du téléphone, corrigée du dernier écart connu et jamais avant la dernière heure vue.
class ServerClock {
  ServerClock({DateTime Function()? device, this._uptime, this._boot = ''}) : _device = device ?? DateTime.now;

  /// L'en-tête `Date` est à la seconde près, plus le temps du trajet : en dessous, l'écart ne veut rien dire.
  static const Duration _noise = Duration(seconds: 3);

  /// L'heure vue est gardée à ce rythme : assez pour servir de borne, sans écrire à chaque réponse.
  static const Duration _keepEvery = Duration(minutes: 1);

  final DateTime Function() _device;
  final Uptime? _uptime;
  final String _boot;
  final StreamController<ClockMemory> _changes = StreamController.broadcast(sync: true);

  Duration _offset = Duration.zero;
  DateTime? _bootedAt;
  DateTime? _seen;
  DateTime? _kept;

  /// Avance du serveur sur le téléphone.
  Duration get offset => _offset;

  /// Ce qui mérite d'être gardé, quand cela change.
  Stream<ClockMemory> get changes => _changes.stream;

  /// Heure corrigée, en temps universel.
  DateTime now() {
    final uptime = _uptime;
    final bootedAt = _bootedAt;
    final now = uptime != null && bootedAt != null ? bootedAt.add(uptime()) : _device().toUtc().add(_offset);
    final seen = _seen;
    return seen != null && now.isBefore(seen) ? seen : now;
  }

  /// Apprend l'heure du serveur, lue dans une réponse.
  void learn(DateTime serverTime) {
    final server = serverTime.toUtc();
    final gap = server.difference(_device().toUtc());
    var changed = false;
    if ((gap - _offset).abs() > _noise) {
      _offset = gap.abs() > _noise ? gap : Duration.zero;
      changed = true;
    }
    if (_uptime case final uptime?) {
      final bootedAt = server.subtract(uptime());
      if (_bootedAt == null || bootedAt.difference(_bootedAt!).abs() > _noise) {
        _bootedAt = bootedAt;
        changed = true;
      }
    }
    _seen = server;
    if (changed || _kept == null || server.difference(_kept!).abs() >= _keepEvery) {
      _kept = server;
      _changes.add(ClockMemory(offset: _offset, bootedAt: _bootedAt, boot: _boot, seen: server));
    }
  }

  /// Reprend ce qui était su à la dernière utilisation.
  void restore(ClockMemory memory) {
    _offset = memory.offset;
    // Le téléphone a redémarré : son temps écoulé est reparti de zéro.
    _bootedAt = memory.boot == _boot && _boot.isNotEmpty ? memory.bootedAt : null;
    _seen = memory.seen;
    _kept = memory.seen;
  }
}
