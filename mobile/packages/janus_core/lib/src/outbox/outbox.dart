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
    this.state = SendState.waiting,
    this.result,
    this.error,
    this.late = false,
  });

  factory OutboxItem.read(Json json) => OutboxItem(
    id: json.text('id'),
    owner: json.text('owner'),
    kind: json.text('kind'),
    path: json.text('path'),
    body: json.object('body') as Map<String, Object?>,
    occurredAt: json.instant('occurredAt'),
    after: json.textOrNull('after'),
    state: SendState.values.byName(json.text('state')),
    result: json.objectOrNull('result') as Map<String, Object?>?,
    error: json.textOrNull('error'),
    late: json.flag('late'),
  );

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
  final SendState state;
  final Map<String, Object?>? result;
  final String? error;

  /// N'est pas parti du premier coup : sa réponse est arrivée, ou arrivera, plus tard.
  final bool late;

  Map<String, Object?> toJson() => {
    'id': id,
    'owner': owner,
    'kind': kind,
    'path': path,
    'body': body,
    'occurredAt': occurredAt.toIso8601String(),
    'after': after,
    'state': state.name,
    'result': result,
    'error': error,
    'late': late,
  };

  OutboxItem _ended(SendState state, {Map<String, Object?>? result, String? error, bool? late}) => OutboxItem(
    id: id,
    owner: owner,
    kind: kind,
    path: path,
    body: body,
    occurredAt: occurredAt,
    after: after,
    state: state,
    result: result,
    error: error,
    late: late ?? this.late,
  );
}

/// Mémoire durable de la file. [add] ne rend la main qu'une fois l'envoi écrit sur le disque.
abstract interface class OutboxStore {
  Future<void> add(OutboxItem item);
  Future<void> replace(OutboxItem item);

  /// Tous les envois, du premier au dernier.
  Future<List<OutboxItem>> all();
  Future<void> remove(Iterable<String> ids);
}

/// File d'envoi : chaque écriture est gardée **avant** d'être envoyée, puis renvoyée jusqu'à la réponse du serveur.
///
/// Une application tuée, un téléphone éteint ou une réponse perdue ne perdent rien et ne doublent rien : l'envoi est sur le disque et
/// porte sa clé d'idempotence. L'ordre est celui des actes. Un refus définitif ne bloque pas les suivants.
class Outbox {
  Outbox({
    required this._store,
    required this._api,
    required this._clock,
    Random? random,
    this._keepSent = const Duration(hours: 18),
  }) : _random = random ?? Random();

  /// Au-delà, le serveur refuserait l'heure de l'acte.
  static const Duration maxAge = Duration(hours: 72);
  static const Duration _firstWait = Duration(seconds: 5);
  static const Duration _longestWait = Duration(minutes: 2);
  static const Duration _pace = Duration(milliseconds: 90);

  final OutboxStore _store;
  final JanusApi _api;
  final ServerClock _clock;
  final Random _random;
  final Duration _keepSent;
  final StreamController<void> _changes = StreamController.broadcast(sync: true);

  final Set<String> _inFlight = {};
  List<OutboxItem> _items = const [];
  Future<void>? _running;
  Timer? _timer;
  int _failures = 0;
  bool _closed = false;

  /// Identifiant de la personne connectée ; null quand personne ne l'est : rien ne part alors.
  String? owner;

  /// Quelque chose a changé dans la file.
  Stream<void> get changes => _changes.stream;

  /// Envois de la personne connectée, du premier au dernier.
  List<OutboxItem> get mine => [
    for (final item in _items)
      if (item.owner == owner) item,
  ];

  int get waiting => mine.where((item) => item.state == SendState.waiting).length;

  /// Envois d'autres personnes, qui attendent leur connexion sur ce téléphone.
  Map<String, int> get waitingForOthers {
    final counts = <String, int>{};
    for (final item in _items) {
      if (item.owner != owner && item.state == SendState.waiting) {
        counts.update(item.owner, (count) => count + 1, ifAbsent: () => 1);
      }
    }
    return counts;
  }

  /// Relit la file du disque, et oublie ce qui est terminé depuis longtemps.
  Future<void> open() async {
    _items = await _store.all();
    final limit = _clock.now().subtract(_keepSent);
    final old = [
      for (final item in _items)
        if (item.state != SendState.waiting && item.occurredAt.isBefore(limit)) item.id,
    ];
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
  /// Rend l'envoi après ce premier essai : envoyé, refusé, ou en attente. [PhoneFailure] si le disque le refuse.
  Future<OutboxItem> add(OutboxItem item) async {
    await _store.add(item);
    _items = [..._items, item];
    _announce();
    if (await _try(item)) {
      if (waiting > 0) {
        unawaited(flush());
      }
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

  /// Envoie tout ce qui attend. Deux appels simultanés n'envoient qu'une fois, et le second attend la fin d'un passage qui l'a vu.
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
  }

  Future<void> _sendAll() async {
    _timer?.cancel();
    var first = true;
    for (final item in mine) {
      if (item.state != SendState.waiting || _inFlight.contains(item.id)) {
        continue;
      }
      if (!first) {
        // Cent contrôles faits dans un tunnel ne partent pas d'un coup : le serveur limite chaque personne.
        await Future<void>.delayed(_pace);
      }
      first = false;
      if (!await _try(item)) {
        return;
      }
    }
  }

  /// Essaie un envoi ; faux s'il est inutile de continuer maintenant.
  Future<bool> _try(OutboxItem item) async {
    if (_closed || item.owner != owner) {
      return false;
    }
    _inFlight.add(item.id);
    try {
      if (await _write(await _send(item))) {
        _failures = 0;
        return true;
      }
      // Le serveur a répondu, mais le téléphone n'a pas pu l'écrire : l'envoi repart, sa clé évite le doublon.
      _retryLater(const NoConnection());
      return false;
    } on SessionEnded {
      return false;
    } on Failure catch (failure) {
      if (!failure.canRetry && failure is! PhoneFailure) {
        return _write(item._ended(SendState.refused, error: failure is Refused ? failure.code : 'unreadable'));
      }
      _retryLater(failure);
      if (!item.late) {
        await _write(item._ended(SendState.waiting, late: true));
      }
      return false;
    } finally {
      _inFlight.remove(item.id);
    }
  }

  Future<OutboxItem> _send(OutboxItem item) async {
    final now = _clock.now();
    if (now.difference(item.occurredAt) > maxAge) {
      return item._ended(SendState.refused, error: 'too_old');
    }
    final body = {...item.body};
    if (item.after case final after?) {
      final first = find(after);
      if (first?.state == SendState.waiting) {
        // Le contrôle n'est pas encore arrivé : son constat attend avec lui.
        throw const NoConnection();
      }
      final id = first?.result?['id'];
      if (id == null) {
        return item._ended(SendState.refused, error: 'check_refused');
      }
      body['checkId'] = id;
    }
    // Un acte tout juste fait part sans heure : le serveur retient la sienne.
    if (now.difference(item.occurredAt) > const Duration(seconds: 30)) {
      body['occurredAt'] = item.occurredAt.toIso8601String();
    }
    final answer = await _api.post(item.path, body, const Duration(seconds: 8));
    return item._ended(SendState.sent, result: Json.from(answer) as Map<String, Object?>);
  }

  /// Garde l'état d'un envoi sur le disque, puis en mémoire. Faux si le disque refuse : l'état précédent reste le bon.
  Future<bool> _write(OutboxItem item) async {
    try {
      await _store.replace(item);
    } on PhoneFailure {
      return false;
    }
    _items = [for (final other in _items) other.id == item.id ? item : other];
    _announce();
    return true;
  }

  /// Attente doublée à chaque échec, avec un peu de hasard : mille téléphones qui retrouvent le réseau ne reviennent pas ensemble.
  void _retryLater(Failure failure) {
    final doubled = _firstWait * pow(2, min(_failures, 6)).toInt();
    _failures++;
    var wait = doubled < _longestWait ? doubled : _longestWait;
    if (failure case Refused(retryAfter: final asked?) when asked > wait) {
      wait = asked < const Duration(minutes: 10) ? asked : const Duration(minutes: 10);
    }
    wait += Duration(milliseconds: _random.nextInt(wait.inMilliseconds ~/ 3 + 1));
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
