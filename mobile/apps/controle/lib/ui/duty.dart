import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:janus_core/janus_core.dart';

import '../data/inspection.dart';
import '../data/inspection_repository.dart';

/// Le service en cours : le réseau du jour, la ligne et l'arrêt du contrôleur, et l'état de la connexion.
class Duty extends ChangeNotifier {
  Duty(this._inspections, this._sessions, this._store, Stream<void> networkBack) {
    _subscriptions = [
      _inspections.outbox.changes.listen((_) => _announce()),
      _inspections.outbox.link.listen((online) => _followLink(online: online)),
      networkBack.listen((_) => _networkBack(), onError: (Object _) {}),
    ];
  }

  /// La liste des cartes bloquées est redemandée à ce rythme, tant que l'application est devant.
  static const Duration refreshEvery = Duration(minutes: 5);
  static const String _soundDocument = 'sound';

  final InspectionRepository _inspections;
  final SessionRepository _sessions;
  final DocumentStore _store;
  late final List<StreamSubscription<void>> _subscriptions;
  Timer? _timer;
  bool _front = false;
  bool _disposed = false;

  List<ServiceLine> _lines = const [];
  Place? _place;
  bool _online = true;
  bool _ready = false;
  bool _sound = true;
  Failure? _failure;

  List<ServiceLine> get lines => _lines;
  Place? get place => _place;

  /// Faux dès qu'une demande reste sans réponse ; vrai de nouveau à la première réponse.
  bool get online => _online;
  bool get ready => _ready;

  /// Pourquoi le serveur ne répond pas : un réseau piégé ne se dit pas comme une absence de réseau.
  Failure? get failure => _failure;
  int get waiting => _inspections.outbox.waiting;
  int get overdue => _inspections.outbox.overdue;

  /// Un son accompagne chaque réponse.
  bool get sound => _sound;

  ServiceLine? get line => _place == null ? null : lineOf(_place!.line);
  ServiceLine? lineOf(String code) => _lines.where((line) => line.code == code).firstOrNull;
  String stopName(Place place) => lineOf(place.line)?.stopName(place.stop) ?? place.stop;

  /// Position de l'arrêt sur la ligne, à partir de zéro ; -1 sans service.
  int get stopIndex => line?.stops.indexWhere((stop) => stop.code == _place!.stop) ?? -1;

  /// Ouvre le service : d'abord ce que le téléphone sait, puis le serveur.
  Future<void> start() async {
    _front = true;
    _place = await _inspections.savedPlace();
    _sound = await _store.read(_soundDocument) != 'off';
    // Rien de gardé : la personne vient d'arriver, et les lignes de la précédente ne sont pas les siennes.
    final saved = await _inspections.savedNetwork();
    _lines = saved?.value ?? const [];
    _ready = saved != null;
    _announce();
    await refresh();
    _timer?.cancel();
    if (!_disposed && _front) {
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
      _failure = network.failure;
      _online = !network.fromPhone;
      if (_online) {
        await _inspections.refreshBlocked();
        await _inspections.refreshPasses();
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

  /// Un envoi abouti ou resté sans réponse dit l'état du réseau mieux que la dernière lecture.
  void _followLink({required bool online}) {
    if (online == _online) {
      return;
    }
    _online = online;
    if (online) {
      _failure = null;
      // De nouveau en ligne : la liste des cartes bloquées a pu changer pendant ce temps.
      unawaited(_refreshSoon());
    }
    _announce();
  }

  Future<void> _refreshSoon() async {
    await Future<void>.value();
    if (_front && !_disposed) {
      await refresh();
    }
  }

  void _networkBack() {
    if (_front && (!_online || waiting > 0)) {
      unawaited(refresh());
    }
  }

  Future<void> move(Place? place) async {
    _place = place;
    _announce();
    try {
      await _inspections.savePlace(place);
    } on PhoneFailure {
      // Le lieu sert quand même ; il sera à redonner si l'application redémarre.
    }
  }

  Future<void> step(int count) async {
    final stops = line?.stops ?? const [];
    final next = stopIndex + count;
    if (next >= 0 && next < stops.length) {
      await move((line: _place!.line, stop: stops[next].code));
    }
  }

  Future<void> setSound({required bool enabled}) async {
    _sound = enabled;
    _announce();
    try {
      await _store.write(_soundDocument, enabled ? 'on' : 'off');
    } on PhoneFailure {
      // Le choix vaut jusqu'à la fermeture de l'application.
    }
  }

  /// L'application passe derrière : plus rien n'est demandé.
  void pause() {
    _front = false;
    _timer?.cancel();
  }

  void _announce() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _timer?.cancel();
    for (final subscription in _subscriptions) {
      unawaited(subscription.cancel());
    }
    super.dispose();
  }
}
