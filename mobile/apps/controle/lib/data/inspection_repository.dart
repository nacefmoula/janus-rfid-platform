import 'dart:async';

import 'package:janus_core/janus_core.dart';

import 'inspection.dart';

/// Tout ce que le contrôleur lit et écrit. Les écritures passent par la file d'envoi ; les lectures gardent leur dernière réponse.
class InspectionRepository {
  InspectionRepository({
    required this._api,
    required this._store,
    required this._clock,
    required this.outbox,
    required this._sessions,
  }) {
    _sessionChanges = _sessions.changes.listen((state) => unawaited(_follow(state)));
  }

  static const String _checks = '/api/inspection/checks';
  static const String _reports = '/api/inspection/reports';
  static const String _blockedDocument = 'blocked-cards';
  static const String _placeDocument = 'place';

  final JanusApi _api;
  final DocumentStore _store;
  final ServerClock _clock;
  final SessionRepository _sessions;
  final Outbox outbox;
  late final StreamSubscription<SessionState> _sessionChanges;

  late final CachedReading<List<ServiceLine>> _network = CachedReading(
    store: _store,
    clock: _clock,
    name: 'network',
    fetch: () => _api.get('/api/inspection/network'),
    read: (body) => Json.from(body).list('lines', ServiceLine.read),
  );
  late final CachedReading<List<FieldMessage>> _messages = CachedReading(
    store: _store,
    clock: _clock,
    name: 'messages',
    fetch: () => _api.get('/api/inspection/messages'),
    read: (body) => Json.listOf(body, FieldMessage.read),
  );
  late final CachedReading<DutyDay> _day = CachedReading(
    store: _store,
    clock: _clock,
    name: 'day',
    fetch: () => _api.get(_checks),
    read: DutyDay.read,
  );

  Set<String> _blocked = const {};
  DateTime? _blockedAt;
  String? _blockedTag;

  /// Heure de la liste des cartes bloquées ; null si elle n'est jamais arrivée.
  DateTime? get blockedAt => _blockedAt;

  /// Relit ce que le téléphone sait, puis la file d'envoi. À appeler avant le premier écran.
  Future<void> open() async {
    await outbox.open();
    await _follow(_sessions.state);
  }

  Future<void> _follow(SessionState state) async {
    outbox.owner = switch (state) {
      SignedIn(:final session) => session.login,
      _ => null,
    };
    if (state is SignedIn) {
      await _readBlocked();
    } else {
      _blocked = const {};
      _blockedAt = null;
      _blockedTag = null;
    }
  }

  // ---------------------------------------------------------------- contrôle

  /// Contrôle une carte. Le contrôle est sur le disque avant de partir ; la réponse est celle du serveur, ou celle qu'on peut donner
  /// sans lui.
  Future<Inspection> check(String cardUid, Place place) async {
    final item = OutboxItem(
      id: newRequestId(),
      owner: outbox.owner ?? '',
      kind: 'check',
      path: _checks,
      body: {'requestId': '', 'cardUid': cardUid, 'lineCode': place.line, 'sectionCode': place.stop},
      occurredAt: _clock.now(),
    );
    item.body['requestId'] = item.id;
    return _inspectionOf(await outbox.add(item));
  }

  /// Vrai si la carte est sur la dernière liste reçue : on le dit tout de suite, sans attendre le réseau.
  bool isKnownBlocked(String cardUid) => _blocked.contains(cardUid);

  Inspection _inspectionOf(OutboxItem item) =>
      Inspection.of(item, knownBlocked: isKnownBlocked(item.body['cardUid'] as String? ?? ''));

  /// Dernier état d'un contrôle : il peut recevoir sa réponse pendant qu'on le regarde.
  Inspection? find(String requestId) => switch (outbox.find(requestId)) {
    final item? => _inspectionOf(item),
    null => null,
  };

  /// Contrôles de ce téléphone, du plus récent au plus ancien.
  List<Inspection> get recent => [
    for (final item in outbox.mine.reversed)
      if (item.kind == 'check') _inspectionOf(item),
  ];

  /// Constat fait à partir d'un contrôle, envoyé même si le contrôle n'est pas encore parti.
  Future<OutboxItem> reportOffence(Inspection inspection, ReportKind kind, String? note) =>
      _report(kind: kind, line: null, stop: null, note: note, after: inspection.requestId);

  Future<OutboxItem> reportIncident(ReportKind kind, {required String line, String? stop, String? note}) =>
      _report(kind: kind, line: line, stop: stop, note: note);

  Future<OutboxItem> _report({
    required ReportKind kind,
    required String? line,
    required String? stop,
    required String? note,
    String? after,
  }) {
    final id = newRequestId();
    return outbox.add(
      OutboxItem(
        id: id,
        owner: outbox.owner ?? '',
        kind: 'report',
        path: _reports,
        body: {
          'requestId': id,
          'checkId': null,
          'kind': kind.code,
          'lineCode': line,
          'sectionCode': stop,
          'note': note,
        },
        occurredAt: _clock.now(),
        after: after,
      ),
    );
  }

  /// Vrai si ce contrôle a déjà son constat, envoyé ou en attente.
  bool isReported(String requestId) =>
      outbox.mine.any((item) => item.kind == 'report' && item.after == requestId && item.state != SendState.refused);

  // ---------------------------------------------------------------- lectures

  Future<Dated<List<ServiceLine>>> network() => _network.load();
  Future<Dated<List<ServiceLine>>?> savedNetwork() => _network.saved();
  Future<Dated<DutyDay>> day() => _day.load();
  Future<Dated<List<FieldMessage>>> messages() => _messages.load();
  Future<List<DemoCard>> demoCards() async =>
      Json.listOf(await _api.get('/api/simulator/inspection/cards'), DemoCard.read);

  /// Met à jour la liste des cartes bloquées ; elle ne voyage que si elle a changé.
  Future<void> refreshBlocked() async {
    final answer = await _api.send('GET', '/api/inspection/blocked-cards', knownTag: _blockedTag);
    if (answer.unchanged) {
      _blockedAt = _clock.now();
    } else {
      final json = Json.from(answer.body);
      _blocked = json.texts('cards').toSet();
      _blockedAt = json.instant('issuedAt');
      _blockedTag = answer.tag;
    }
    await _store.writeJson(_blockedDocument, {
      'at': _blockedAt!.toIso8601String(),
      'tag': _blockedTag,
      'cards': [..._blocked],
    });
  }

  Future<void> _readBlocked() async {
    try {
      if (await _store.readJson(_blockedDocument) case final Object saved?) {
        final json = Json.from(saved);
        _blocked = json.texts('cards').toSet();
        _blockedAt = json.instant('at');
        _blockedTag = json.textOrNull('tag');
      }
    } on Unreadable {
      await _store.delete(_blockedDocument);
    }
  }

  // ---------------------------------------------------------------- lieu

  Future<Place?> savedPlace() async => switch (await _store.readJson(_placeDocument)) {
    {'line': final String line, 'stop': final String stop} => (line: line, stop: stop),
    _ => null,
  };

  Future<void> savePlace(Place? place) => place == null
      ? _store.delete(_placeDocument)
      : _store.writeJson(_placeDocument, {'line': place.line, 'stop': place.stop});

  Future<void> dispose() async {
    await _sessionChanges.cancel();
    await outbox.close();
  }
}
