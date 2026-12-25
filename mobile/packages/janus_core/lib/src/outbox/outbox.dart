import 'dart:async';
import 'dart:math';

import '../api/janus_api.dart';
import '../foundation/failure.dart';
import '../foundation/json.dart';
import '../foundation/server_clock.dart';

/// Où en est un envoi.
enum SendState {
  /// Écrit dans le téléphone, pas encore confirmé par le serveur.
  waiting,

  /// Reçu par le serveur ; sa réponse est gardée.
  sent,

  /// Refusé pour de bon ; la raison est gardée et montrée.
  refused,
}

/// Une écriture à envoyer. [id] est la clé d'idempotence : l'envoyer deux fois ne la fait qu'une.
final class OutboxItem {
  const OutboxItem({
    required this.id,
    required this.owner,
    required this.kind,
    required this.path,
    required this.body,
    required this.occurredAt,
    this.after,
    this.afterField = 'checkId',
    this.state = SendState.waiting,
    this.result,
    this.error,
    this.late = false,
    this.endedAt,
  });

  factory OutboxItem.read(Json json) => OutboxItem(
    id: json.text('id'),
    owner: json.text('owner'),
    kind: json.text('kind'),
    path: json.text('path'),
    body: json.object('body') as Map<String, Object?>,
    occurredAt: json.instant('occurredAt'),
    after: json.textOrNull('after'),
    afterField: json.textOrNull('afterField') ?? 'checkId',
    state: SendState.values.asNameMap()[json.text('state')] ?? (throw const Unreadable('state')),
    result: json.objectOrNull('result') as Map<String, Object?>?,
    error: json.textOrNull('error'),
    late: json.flag('late'),
    endedAt: json.instantOrNull('endedAt'),
  );

  /// Réponse reçue mais illisible : l'envoi est bien au serveur, l'application est trop ancienne pour le lire.
  static const String unreadable = 'unreadable';

  final String id;

  /// Identifiant de la personne qui l'a écrite. Personne d'autre ne l'envoie à sa place.
  final String owner;
  final String kind;
  final String path;
  final Map<String, Object?> body;

  /// Heure réelle de l'acte, à l'heure du serveur.
  final DateTime occurredAt;

  /// Envoi dont celui-ci dépend (un constat attend son contrôle).
  final String? after;

  /// Champ du contenu qui reçoit le numéro donné par le serveur à cet autre envoi.
  final String afterField;
  final SendState state;
  final Map<String, Object?>? result;
  final String? error;

  /// N'est pas parti du premier coup : sa réponse est arrivée, ou arrivera, plus tard.
  final bool late;

  /// Heure de la réponse, ou de l'abandon.
  final DateTime? endedAt;

  Map<String, Object?> toJson() => {
    'id': id,
    'owner': owner,
    'kind': kind,
    'path': path,
    'body': body,
    'occurredAt': occurredAt.toIso8601String(),
    'after': after,
    'afterField': afterField,
    'state': state.name,
    'result': result,
    'error': error,
    'late': late,
    'endedAt': endedAt?.toIso8601String(),
  };

  OutboxItem _with({
    SendState? state,
    Map<String, Object?>? body,
    Map<String, Object?>? result,
    String? error,
    bool? late,
    DateTime? endedAt,
  }) => OutboxItem(
    id: id,
    owner: owner,
    kind: kind,
    path: path,
    body: body ?? this.body,
    occurredAt: occurredAt,
    after: after,
    afterField: afterField,
    state: state ?? this.state,
    result: result ?? this.result,
    error: error ?? this.error,
    late: late ?? this.late,
    endedAt: endedAt ?? this.endedAt,
  );
}

/// Mémoire durable de la file. [add] ne rend la main qu'une fois l'envoi écrit sur le disque.
abstract interface class OutboxStore {
  Future<void> add(OutboxItem item);
  Future<void> replace(OutboxItem item);

  /// Tous les envois lisibles, du premier au dernier.
  Future<List<OutboxItem>> all();
  Future<void> remove(Iterable<String> ids);
}

/// File d'envoi : chaque écriture est gardée **avant** d'être envoyée, puis renvoyée jusqu'à la réponse du serveur.
///
/// Une application tuée, un téléphone éteint ou une réponse perdue ne perdent rien et ne doublent rien : l'envoi est sur le disque et
/// porte sa clé d'idempotence. L'ordre est celui des actes. Un envoi refusé, ou qui met le serveur en erreur, ne bloque pas les
/// suivants.
class Outbox {
  Outbox({
    required this._store,
    required this._api,
    required this._clock,
    Random? random,
    this._keepEnded = const Duration(hours: 18),
  }) : _random = random ?? Random();

  /// Au-delà, le serveur refuserait l'heure de l'acte.
  static const Duration maxAge = Duration(hours: 72);
  static const Duration _firstWait = Duration(seconds: 5);
  static const Duration _longestWait = Duration(minutes: 2);
  static const Duration _pace = Duration(milliseconds: 90);

  /// En deçà, un acte est « à l'instant » : le serveur retient sa propre heure.
  static const Duration _live = Duration(seconds: 30);

  final OutboxStore _store;
  final JanusApi _api;
  final ServerClock _clock;
  final Random _random;
  final Duration _keepEnded;
  final StreamController<void> _changes = StreamController.broadcast(sync: true);
  final StreamController<bool> _link = StreamController.broadcast(sync: true);

  final Set<String> _inFlight = {};

  /// Envois qui ont mis le serveur en erreur : chacun attend son tour, sans retenir les autres.
  final Map<String, DateTime> _postponed = {};
  List<OutboxItem> _items = const [];
  Future<void>? _running;
  Timer? _timer;
  int _failures = 0;

  /// Erreurs du serveur à la suite : à la troisième, c'est lui qui va mal, pas un envoi.
  int _faults = 0;
  bool _closed = false;
  String? _owner;

  /// Identifiant de la personne connectée ; null quand personne ne peut envoyer : rien ne part alors.
  String? get owner => _owner;

  /// Ce qu'elle a laissé ici repart dès sa connexion.
  set owner(String? login) {
    if (login == _owner) {
      return;
    }
    _owner = login;
    _announce();
    if (login != null && waiting > 0) {
      unawaited(flush());
    }
  }

  /// Quelque chose a changé dans la file.
  Stream<void> get changes => _changes.stream;

  /// Vrai à chaque réponse du serveur, faux à chaque silence : le meilleur signe de l'état du réseau.
  Stream<bool> get link => _link.stream;

  /// Envois de la personne connectée, du premier au dernier.
  List<OutboxItem> get mine => [
    for (final item in _items)
      if (item.owner == _owner) item,
  ];

  int get waiting => mine.where((item) => item.state == SendState.waiting).length;

  /// Envois qui n'ont pas abouti du premier coup : un contrôle en route depuis une seconde n'est pas un retard.
  int get overdue => mine.where((item) => item.state == SendState.waiting && item.late).length;

  /// Nombre d'envois d'autres personnes, qui attendent leur connexion sur ce téléphone.
  int get waitingForOthers => _items.where((item) => item.owner != _owner && item.state == SendState.waiting).length;

  /// Relit la file du disque. Ce qui est trop ancien pour le serveur est abandonné, et ce qui est fini depuis longtemps est oublié.
  Future<void> open() async {
    final now = _clock.now();
    _items = await _store.all();
    for (final item in _items) {
      if (item.state == SendState.waiting && now.difference(item.occurredAt) > maxAge) {
        await _write(item._with(state: SendState.refused, error: 'too_old', endedAt: now));
      }
    }
    await _forget((item) => (item.endedAt ?? item.occurredAt).isBefore(now.subtract(_keepEnded)));
    if (_owner != null && waiting > 0) {
      unawaited(flush());
    }
  }

  /// La personne s'en va : ce qui est fini ne la concerne plus que sur le serveur. Ce qui attend reste, scellé, à son nom.
  Future<void> forgetEnded() => _forget((_) => true);

  Future<void> _forget(bool Function(OutboxItem item) wanted) async {
    final old = {
      for (final item in _items)
        if (item.state != SendState.waiting && wanted(item)) item.id,
    };
    if (old.isNotEmpty) {
      await _store.remove(old);
      _items = [
        for (final item in _items)
          if (!old.contains(item.id)) item,
      ];
    }
    _announce();
  }

  /// Garde un envoi sur le disque, puis l'envoie sans attendre les plus anciens : quelqu'un attend la réponse devant le téléphone.
  /// [written] est appelé dès qu'il est en sûreté. Rend l'envoi après ce premier essai : envoyé, refusé, ou en attente.
  /// [PhoneFailure] si le disque le refuse.
  Future<OutboxItem> add(OutboxItem act, {void Function()? written}) async {
    if (act.owner.isEmpty) {
      throw const PhoneFailure('owner');
    }
    final item = switch (_numberOf(find(act.after ?? ''))) {
      final number? => act._with(body: {...act.body, act.afterField: number}),
      null => act,
    };
    await _store.add(item);
    _items = [..._items, item];
    _announce();
    written?.call();
    if (await _try(item) == _Outcome.next && waiting > 0) {
      unawaited(flush());
    }
    return find(item.id) ?? item;
  }

  OutboxItem? find(String id) {
    for (final item in _items) {
      if (item.id == id) {
        return item;
      }
    }
    return null;
  }

  /// Envoie tout ce qui attend, sauf ce qui vient de mettre le serveur en erreur et attend son tour. Deux appels simultanés n'envoient qu'une fois, et le second attend la fin d'un passage qui l'a vu.
  Future<void> flush() async {
    while (_running != null) {
      await _running;
    }
    if (_closed) {
      return;
    }
    final run = _running = _sendAll();
    try {
      await run;
    } finally {
      _running = null;
    }
  }

  Future<void> close() async {
    _closed = true;
    _timer?.cancel();
    await _running;
    await _changes.close();
    await _link.close();
  }

  Future<void> _sendAll() async {
    _timer?.cancel();
    var first = true;
    for (final id in [for (final item in mine) item.id]) {
      if (!first) {
        // Cent contrôles faits dans un tunnel ne partent pas d'un coup : le serveur limite chaque personne.
        await Future<void>.delayed(_pace);
      }
      // Relu maintenant : sa réponse a pu arriver par un autre chemin pendant ce passage.
      final item = find(id);
      if (item == null || item.state != SendState.waiting || _inFlight.contains(id) || _isPostponed(id)) {
        first = true;
        continue;
      }
      first = false;
      if (await _try(item) == _Outcome.stop) {
        return;
      }
    }
    if (waiting > 0 && !(_timer?.isActive ?? false)) {
      _wakeForPostponed();
    }
  }

  bool _isPostponed(String id) => _postponed[id]?.isAfter(_clock.now()) ?? false;

  /// Essaie un envoi.
  Future<_Outcome> _try(OutboxItem item) async {
    if (_closed || item.owner != _owner || !_inFlight.add(item.id)) {
      return _Outcome.stop;
    }
    try {
      final written = await _write(await _send(item));
      _heard();
      if (written) {
        return _Outcome.next;
      }
      // Le serveur a répondu, mais le téléphone n'a pas pu l'écrire : l'envoi repart, sa clé évite le doublon.
      _retryLater();
      return _Outcome.stop;
    } on _Blocked {
      // Le contrôle n'est pas encore arrivé : son constat attend avec lui.
      return _Outcome.next;
    } on SessionEnded {
      return _Outcome.stop;
    } on Refused catch (refusal) {
      return _refused(item, refusal);
    } on Unreadable {
      // Deux cents, mais dans une forme inconnue : le serveur l'a enregistré. Le dire refusé serait faux.
      _heard();
      return await _write(_ended(item, SendState.sent, error: OutboxItem.unreadable)) ? _Outcome.next : _Outcome.stop;
    } on PhoneFailure {
      _retryLater();
      return _Outcome.stop;
    } on Failure {
      _retryLater();
      await _markLate(item);
      _say(online: false);
      return _Outcome.stop;
    } finally {
      _inFlight.remove(item.id);
    }
  }

  Future<_Outcome> _refused(OutboxItem item, Refused refusal) async {
    if (refusal.isFinal) {
      _heard();
      await _write(_ended(item, SendState.refused, error: refusal.code));
      return _Outcome.next;
    }
    await _markLate(item);
    if (refusal.status == 401 || refusal.status == 403) {
      // Le compte doit d'abord être mis en ordre (mot de passe provisoire, société suspendue). Rien n'est perdu.
      return _Outcome.stop;
    }
    if (refusal.status >= 500) {
      // Peut-être cet envoi seulement : les autres essaient quand même.
      _postponed[item.id] = _clock.now().add(_wait(refusal.retryAfter));
      if (++_faults < 3) {
        return _Outcome.next;
      }
      _faults = 0;
    }
    _retryLater(refusal.retryAfter);
    return _Outcome.stop;
  }

  Future<OutboxItem> _send(OutboxItem item) async {
    final now = _clock.now();
    if (now.difference(item.occurredAt) > maxAge) {
      return _ended(item, SendState.refused, error: 'too_old');
    }
    if (item.after case final after? when item.body[item.afterField] == null) {
      final first = find(after);
      if (first?.state == SendState.waiting) {
        throw const _Blocked();
      }
      return _ended(
        item,
        SendState.refused,
        error: first?.error == OutboxItem.unreadable ? OutboxItem.unreadable : 'check_refused',
      );
    }
    final body = {...item.body};
    // Un acte tout juste fait part sans heure. Tout autre le dit, même si l'heure est proche ou si l'horloge a reculé entre-temps :
    // un contrôle fait sans réseau ne doit jamais passer pour un contrôle en direct.
    if (item.late || now.difference(item.occurredAt).abs() > _live) {
      final at = item.occurredAt.isAfter(now) ? now : item.occurredAt;
      body['occurredAt'] = at.toIso8601String();
      body['deferred'] = true;
    }
    final answer = await _api.post(item.path, body, const Duration(seconds: 8));
    return _ended(item, SendState.sent, result: Json.from(answer) as Map<String, Object?>);
  }

  OutboxItem _ended(OutboxItem item, SendState state, {Map<String, Object?>? result, String? error}) =>
      item._with(state: state, result: result, error: error, endedAt: _clock.now());

  /// Garde l'état d'un envoi sur le disque, puis en mémoire. Faux si le disque refuse : l'état précédent reste le bon.
  Future<bool> _write(OutboxItem item) async {
    try {
      // Le numéro d'un contrôle reçu passe tout de suite à son constat : il ne dépend plus d'une ligne qui sera oubliée.
      if (_numberOf(item) case final number?) {
        for (final next in _items.where((next) => next.after == item.id && next.state == SendState.waiting)) {
          await _replace(next._with(body: {...next.body, next.afterField: number}));
        }
      }
      await _replace(item);
    } on PhoneFailure {
      return false;
    }
    _postponed.remove(item.id);
    _announce();
    return true;
  }

  /// Numéro donné par le serveur à un envoi reçu.
  static Object? _numberOf(OutboxItem? item) => switch (item) {
    OutboxItem(state: SendState.sent, result: {'id': final Object number}) => number,
    _ => null,
  };

  Future<void> _replace(OutboxItem item) async {
    await _store.replace(item);
    _items = [for (final other in _items) other.id == item.id ? item : other];
  }

  Future<void> _markLate(OutboxItem item) async {
    if (!item.late) {
      await _write(item._with(late: true));
    }
    _announce();
  }

  void _heard() {
    _failures = 0;
    _faults = 0;
    _say(online: true);
  }

  void _say({required bool online}) {
    if (!_link.isClosed) {
      _link.add(online);
    }
  }

  /// Attente doublée à chaque échec, avec un peu de hasard : mille téléphones qui retrouvent le réseau ne reviennent pas ensemble.
  Duration _wait(Duration? asked) {
    final doubled = _firstWait * pow(2, min(_failures++, 6)).toInt();
    var wait = doubled < _longestWait ? doubled : _longestWait;
    if (asked != null && asked > wait) {
      wait = asked < const Duration(minutes: 10) ? asked : const Duration(minutes: 10);
    }
    return wait + Duration(milliseconds: _random.nextInt(wait.inMilliseconds ~/ 3 + 1));
  }

  void _retryLater([Duration? asked]) => _wakeIn(_wait(asked));

  void _wakeForPostponed() {
    final now = _clock.now();
    final waits = [
      for (final item in mine)
        if (_postponed[item.id] case final at? when item.state == SendState.waiting) at.difference(now),
    ];
    if (waits.isNotEmpty) {
      final next = waits.reduce((a, b) => a < b ? a : b);
      _wakeIn(next.isNegative ? _firstWait : next + const Duration(milliseconds: 50));
    }
  }

  void _wakeIn(Duration wait) {
    _timer?.cancel();
    if (!_closed) {
      _timer = Timer(wait, () => unawaited(flush()));
    }
  }

  void _announce() {
    if (!_changes.isClosed) {
      _changes.add(null);
    }
  }
}

enum _Outcome {
  /// Les suivants peuvent partir.
  next,

  /// Inutile de continuer maintenant.
  stop,
}

/// L'envoi dépend d'un autre, qui n'est pas arrivé.
final class _Blocked implements Exception {
  const _Blocked();
}
