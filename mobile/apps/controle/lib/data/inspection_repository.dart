import 'dart:async';
import 'dart:typed_data';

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
    required SignatureVerifier verifier,
  }) : _inspector = PassInspector(verifier) {
    _sessionChanges = _sessions.changes.listen((state) => unawaited(_follow(state)));
  }

  static const String _checks = '/api/inspection/checks';
  static const String _passChecks = '/api/inspection/pass-checks';
  static const String _reports = '/api/inspection/reports';
  static const String _blockedDocument = 'blocked-cards';
  static const String _passDocument = 'pass-material';
  static const String _placeDocument = 'place';

  final JanusApi _api;
  final DocumentStore _store;
  final ServerClock _clock;
  final SessionRepository _sessions;
  final PassInspector _inspector;
  final Outbox outbox;
  late final StreamSubscription<SessionState> _sessionChanges;

  late final CachedReading<List<ServiceLine>> _network = CachedReading(
    store: _store,
    clock: _clock,
    owner: _person,
    name: 'network',
    fetch: () => _api.get('/api/inspection/network'),
    read: (body) => Json.from(body).list('lines', ServiceLine.read),
  );
  late final CachedReading<List<FieldMessage>> _messages = CachedReading(
    store: _store,
    clock: _clock,
    owner: _person,
    name: 'messages',
    fetch: () => _api.get('/api/inspection/messages'),
    read: (body) => Json.listOf(body, FieldMessage.read),
  );
  late final CachedReading<DutyDay> _day = CachedReading(
    store: _store,
    clock: _clock,
    owner: _person,
    name: 'day',
    fetch: () => _api.get(_checks),
    read: DutyDay.read,
  );

  String? _person() => _sessions.session?.login;

  Set<String> _blocked = const {};
  DateTime? _blockedAt;
  String? _blockedTag;

  PassMaterial? _passes;

  /// Dernière fois où le serveur a confirmé cette liste, changée ou non.
  DateTime? _passesAt;
  String? _passesTag;

  /// Réponses données par ce téléphone aux titres contrôlés depuis l'ouverture de l'application.
  final Map<String, ({PassDecision decision, DateTime? seenAt, bool unsure})> _decided = {};

  /// Heure de la liste des cartes bloquées ; null si elle n'est jamais arrivée.
  DateTime? get blockedAt => _blockedAt;

  /// Relit la file d'envoi du téléphone. À appeler avant de reprendre la session.
  Future<void> open() => outbox.open();

  Future<void> _follow(SessionState state) async {
    outbox.owner = switch (state) {
      // Un mot de passe à changer d'abord : le serveur refuserait chaque envoi.
      SignedIn(:final session) when !session.mustChangePassword => session.login,
      _ => null,
    };
    if (state is SignedIn) {
      await _readBlocked();
      await _readPasses();
    } else {
      _blocked = const {};
      _blockedAt = null;
      _blockedTag = null;
      _passes = null;
      _passesAt = null;
      _passesTag = null;
      _decided.clear();
      if (state is SignedOut) {
        try {
          await outbox.forgetEnded();
        } on PhoneFailure {
          // Ce qui reste est scellé, et s'effacera à la prochaine ouverture.
        }
      }
    }
  }

  // ---------------------------------------------------------------- contrôle

  /// Contrôle une carte. Le contrôle est sur le disque avant de partir ; la réponse est celle du serveur, ou celle qu'on peut donner
  /// sans lui. [written] reçoit cette dernière tout de suite : une carte bloquée connue n'attend pas le réseau pour être signalée.
  Future<Inspection> check(
    String cardUid,
    Place place, {
    CardSource source = CardSource.reader,
    void Function(Inspection inspection)? written,
  }) async {
    final item = OutboxItem(
      id: newRequestId(),
      owner: outbox.owner ?? '',
      kind: 'check',
      path: _checks,
      body: {
        'requestId': '',
        'cardUid': cardUid,
        'lineCode': place.line,
        'sectionCode': place.stop,
        'source': source.code,
      },
      occurredAt: _clock.now(),
    );
    item.body['requestId'] = item.id;
    return _inspectionOf(await outbox.add(item, written: () => written?.call(_inspectionOf(item))));
  }

  // ---------------------------------------------------------------- titre numérique

  /// Délai pendant lequel le même titre vu deux fois se signale.
  static const Duration _again = Duration(minutes: 10);

  /// Au-delà, un titre imprimé bloqué pourrait encore passer : sa date de fin est celle de l'abonnement. Un titre sur téléphone, lui, se
  /// périme seul en deux jours.
  static const Duration _paperTrust = Duration(hours: 48);

  bool _tooOldFor(PassDecision decision, DateTime now) =>
      decision.reason == PassReason.valid &&
      decision.ticket!.paper &&
      (_passesAt == null || now.difference(_passesAt!) > _paperTrust);

  /// De quoi vérifier un titre est arrivé au moins une fois.
  bool get canCheckPasses => _passes != null;

  /// Contrôle un titre lu par l'appareil photo. La réponse est celle de ce téléphone, tout de suite et sans réseau ; celle du serveur
  /// la remplace quand elle arrive. [written] reçoit la première.
  Future<Inspection> checkPass(
    String code,
    Place place, {
    required void Function(Inspection inspection) written,
  }) async {
    final now = _clock.now();
    final material = _passes;
    final id = newRequestId();
    if (material != null) {
      final decision = await _inspector.decide(code, material, line: place.line, section: place.stop, now: now);
      _decided[id] = (decision: decision, seenAt: _seenAt(decision, now), unsure: _tooOldFor(decision, now));
    }
    final item = OutboxItem(
      id: id,
      owner: outbox.owner ?? '',
      kind: 'pass-check',
      path: _passChecks,
      body: {'requestId': id, 'code': code, 'lineCode': place.line, 'sectionCode': place.stop},
      occurredAt: now,
    );
    return _inspectionOf(await outbox.add(item, written: () => written(_inspectionOf(item))));
  }

  /// Dernier contrôle de ce titre par ce contrôleur, s'il est tout récent.
  DateTime? _seenAt(PassDecision decision, DateTime now) => decision.ticket == null
      ? null
      : recent
            .where((one) => one.holder?.passId == decision.ticket!.passId && now.difference(one.at) < _again)
            .firstOrNull
            ?.at;

  /// Photo du titulaire, donnée par le serveur pour ce contrôle et pendant quelques minutes. Jamais gardée.
  Future<Uint8List> photoOf(Inspection inspection) => _api.image('$_passChecks/${inspection.answer!.id}/photo');

  /// Met à jour les clés du serveur et les titres bloqués ; rien ne voyage si rien n'a changé.
  Future<void> refreshPasses() async {
    final answer = await _api.send('GET', '/api/inspection/pass-material', knownTag: _passesTag);
    if (!answer.unchanged) {
      _passes = PassMaterial.read(Json.from(answer.body));
      _passesTag = answer.tag;
    }
    _passesAt = _clock.now();
    await _store.writeJson(_passDocument, {
      'at': _passesAt!.toIso8601String(),
      'tag': _passesTag,
      'material': _passes!.toJson(),
    });
  }

  Future<void> _readPasses() async {
    try {
      if (await _store.readJson(_passDocument) case final Object saved?) {
        final json = Json.from(saved);
        _passes = PassMaterial.read(json.object('material'));
        _passesTag = json.textOrNull('tag');
        _passesAt = json.instant('at');
      }
    } on Unreadable {
      await _store.delete(_passDocument);
    }
  }

  /// Vrai si la carte est sur la dernière liste reçue : on le dit tout de suite, sans attendre le réseau.
  bool isKnownBlocked(String cardUid) => _blocked.contains(cardUid);

  Inspection _inspectionOf(OutboxItem item) => item.kind == 'pass-check'
      ? Inspection.ofPass(
          item,
          _decided[item.id]?.decision,
          seenAt: _decided[item.id]?.seenAt,
          unsure: _decided[item.id]?.unsure ?? false,
        )
      : Inspection.of(item, knownBlocked: isKnownBlocked(item.body['cardUid'] as String? ?? ''));

  /// Dernier état d'un contrôle : il peut recevoir sa réponse pendant qu'on le regarde.
  Inspection? find(String requestId) => switch (outbox.find(requestId)) {
    final item? => _inspectionOf(item),
    null => null,
  };

  /// Contrôles de ce téléphone, du plus récent au plus ancien.
  List<Inspection> get recent => [
    for (final item in outbox.mine.reversed)
      if (item.kind != 'report') _inspectionOf(item),
  ];

  /// Un contrôle de la journée : celui de ce téléphone s'il l'a encore, plus complet, sinon ce qu'en dit le serveur.
  Inspection ofDay(DayItem item) =>
      recent
          .where((inspection) => inspection.isPass == (item.passId != null) && inspection.answer?.id == item.id)
          .firstOrNull ??
      Inspection.ofDay(item);

  /// Constat fait à partir d'un contrôle, envoyé même si le contrôle n'est pas encore parti. Il appartient à la personne qui a fait le
  /// contrôle, même si sa session se ferme pendant qu'elle l'écrit.
  Future<OutboxItem> reportOffence(Inspection inspection, ReportKind kind, String? note) => _report(
    kind: kind,
    line: null,
    stop: null,
    note: note,
    after: outbox.find(inspection.requestId)?.id,
    checkId: inspection.answer?.id,
    checkField: inspection.isPass ? 'passCheckId' : 'checkId',
    owner: inspection.owner,
  );

  Future<OutboxItem> reportIncident(ReportKind kind, {required String line, String? stop, String? note}) =>
      _report(kind: kind, line: line, stop: stop, note: note);

  Future<OutboxItem> _report({
    required ReportKind kind,
    required String? line,
    required String? stop,
    required String? note,
    String? after,
    int? checkId,
    String checkField = 'checkId',
    String? owner,
  }) {
    final id = newRequestId();
    return outbox.add(
      OutboxItem(
        id: id,
        owner: owner ?? outbox.owner ?? '',
        kind: 'report',
        path: _reports,
        body: {
          'requestId': id,
          checkField: checkId,
          'kind': kind.code,
          'lineCode': line,
          'sectionCode': stop,
          'note': note,
        },
        occurredAt: _clock.now(),
        after: after,
        afterField: checkField,
      ),
    );
  }

  /// Vrai si ce contrôle a déjà son constat, envoyé ou en attente.
  bool isReported(Inspection inspection) => outbox.mine.any(
    (item) =>
        item.kind == 'report' &&
        item.state != SendState.refused &&
        (inspection.answer != null &&
                item.body[inspection.isPass ? 'passCheckId' : 'checkId'] == inspection.answer!.id ||
            item.after != null && item.after == inspection.requestId),
  );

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

  /// Au-delà, une carte bloquée depuis peut manquer : l'écran le dit.
  bool get isBlockedListOld => _blockedAt != null && _clock.now().difference(_blockedAt!) > const Duration(hours: 24);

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
    // Les deux tout de suite : attendre le premier laisserait la file envoyer encore après la fermeture.
    await (_sessionChanges.cancel(), outbox.close()).wait;
  }
}
