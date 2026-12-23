import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:janus_core/janus_core.dart';

import '../data/inspection.dart';
import '../data/inspection_repository.dart';

/// Le service en cours : le réseau du jour, la ligne et l'arrêt du contrôleur, et l'état de la connexion.
class Duty extends ChangeNotifier {
  Duty(this._inspections, this._sessions) {
    _outboxChanges = _inspections.outbox.changes.listen((_) => notifyListeners());
  }

  /// La liste des cartes bloquées est redemandée à ce rythme, tant que l'application est devant.
  static const Duration refreshEvery = Duration(minutes: 5);

  final InspectionRepository _inspections;
  final SessionRepository _sessions;
  late final StreamSubscription<void> _outboxChanges;
  Timer? _timer;
  bool _disposed = false;

  List<ServiceLine> _lines = const [];
  Place? _place;
  bool _online = true;
  bool _ready = false;
  Failure? _failure;

  List<ServiceLine> get lines => _lines;
  Place? get place => _place;

  /// Faux dès qu'une demande reste sans réponse ; vrai de nouveau à la première réponse.
  bool get online => _online;
  bool get ready => _ready;
  Failure? get failure => _failure;
  int get waiting => _inspections.outbox.waiting;

  ServiceLine? get line => _place == null ? null : lineOf(_place!.line);
  ServiceLine? lineOf(String code) => _lines.where((line) => line.code == code).firstOrNull;
  String stopName(Place place) => lineOf(place.line)?.stopName(place.stop) ?? place.stop;

  /// Position de l'arrêt sur la ligne, à partir de zéro ; -1 sans service.
  int get stopIndex => line?.stops.indexWhere((stop) => stop.code == _place!.stop) ?? -1;

  /// Ouvre le service : d'abord ce que le téléphone sait, puis le serveur.
  Future<void> start() async {
    _place = await _inspections.savedPlace();
    // Rien de gardé : la personne vient d'arriver, et les lignes de la précédente ne sont pas les siennes.
    final saved = await _inspections.savedNetwork();
    _lines = saved?.value ?? const [];
    _ready = saved != null;
    _announce();
    await refresh();
    _timer?.cancel();
    if (!_disposed) {
      _timer = Timer.periodic(refreshEvery, (_) => unawaited(refresh()));
    }
  }

  /// Relit le réseau et la liste des cartes bloquées, puis envoie ce qui attend.
  Future<void> refresh() async {
    if (_sessions.session == null) {
      return;
    }
    try {
      final network = await _inspections.network();
      _lines = network.value;
      _failure = null;
      _online = !network.fromPhone;
      if (_online) {
        await _inspections.refreshBlocked();
      }
    } on SessionEnded {
      return;
    } on Failure catch (failure) {
      _failure = failure;
      _online = !failure.canRetry;
    }
    _ready = true;
    // Un arrêt supprimé du réseau n'est plus un lieu de contrôle.
    if (_place != null && _lines.isNotEmpty && stopIndex < 0) {
      await move(null);
    }
    _announce();
    if (_online) {
      await _inspections.outbox.flush();
    }
  }

  /// Retient ce que la dernière demande a montré du réseau.
  void seen({required bool online}) {
    if (_online != online) {
      _online = online;
      _announce();
    }
  }

  Future<void> move(Place? place) async {
    _place = place;
    _announce();
    await _inspections.savePlace(place);
  }

  Future<void> step(int count) async {
    final stops = line?.stops ?? const [];
    final next = stopIndex + count;
    if (next >= 0 && next < stops.length) {
      await move((line: _place!.line, stop: stops[next].code));
    }
  }

  /// L'application passe derrière : plus rien n'est demandé.
  void pause() => _timer?.cancel();

  void _announce() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _timer?.cancel();
    unawaited(_outboxChanges.cancel());
    super.dispose();
  }
}
