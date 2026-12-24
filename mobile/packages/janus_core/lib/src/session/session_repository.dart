import 'dart:async';

import '../api/janus_api.dart';
import '../foundation/failure.dart';
import '../foundation/json.dart';
import '../foundation/server_clock.dart';
import '../security/device_key.dart';
import '../security/proof_signer.dart';
import '../storage/document_store.dart';
import 'session.dart';

/// Où en est la connexion.
sealed class SessionState {
  const SessionState();
}

/// Lecture du téléphone en cours, au démarrage.
final class SessionLoading extends SessionState {
  const SessionLoading();
}

/// Personne n'est connecté.
final class SignedOut extends SessionState {
  const SignedOut({this.ended = false, this.givenAgain = false, this.incomplete = false, this.lastLogin});

  /// La session précédente s'est arrêtée sans que la personne le demande.
  final bool ended;

  /// Elle s'est arrêtée parce que l'accès a été refait ailleurs.
  final bool givenAgain;

  /// Le téléphone n'a pas pu effacer tout ce qu'il gardait. La clé est détruite : rien ne peut plus servir, mais il faut le dire.
  final bool incomplete;
  final String? lastLogin;
}

/// Quelqu'un est connecté.
final class SignedIn extends SessionState {
  const SignedIn(this.session);

  final Session session;
}

/// Session de ce téléphone : connexion, reprise, fin. Le jeton reste ici et dans le coffre ; aucun écran ne le voit.
class SessionRepository {
  SessionRepository({
    required this.app,
    required this._api,
    required this._store,
    required this._key,
    required this._clock,
  }) {
    _subscriptions = [
      _api.sessionEnded.listen((ended) => unawaited(_lose(givenAgain: ended.givenAgain))),
      _clock.changes.listen((memory) => unawaited(_keepClock(memory))),
    ];
  }

  static const String _document = 'session';
  static const String _login = 'last-login';
  static const String _time = 'clock';

  /// Langue choisie dans l'application.
  static const String languageDocument = 'language';

  /// Choix d'être prévenu, avec l'identifiant de la personne qui l'a fait.
  static const String remindersDocument = 'reminders';

  /// Documents qui survivent à la déconnexion : l'identifiant proposé la fois suivante, l'heure du serveur, et deux préférences.
  static const Set<String> kept = {_login, _time, languageDocument, remindersDocument};

  /// Une session ouverte est relue au plus à ce rythme, quand l'application revient devant.
  static const Duration _rereadAfter = Duration(minutes: 15);

  final JanusApp app;
  final JanusApi _api;
  final DocumentStore _store;
  final DeviceKey _key;
  final ServerClock _clock;
  late final List<StreamSubscription<void>> _subscriptions;
  final StreamController<SessionState> _changes = StreamController.broadcast(sync: true);
  SessionState _state = const SessionLoading();
  Timer? _end;
  DateTime? _readAt;

  /// Une fermeture est en cours : la seconde raison qui arrive ne la refait pas.
  bool _closing = false;

  SessionState get state => _state;
  Stream<SessionState> get changes => _changes.stream;

  Session? get session => switch (_state) {
    SignedIn(:final session) => session,
    _ => null,
  };

  /// Reprend la session gardée. Sans réseau, elle sert telle quelle jusqu'à sa fin : le serveur reste seul juge à la demande suivante.
  /// [PhoneFailure] si le coffre du téléphone ne répond pas : recommencer un peu plus tard peut réussir.
  Future<void> restore() async {
    final saved = await _store.readJson(_document);
    if (saved == null) {
      _set(SignedOut(lastLogin: await _store.read(_login)));
      return;
    }
    final session = await _usable(saved);
    if (session != null && session.expiresAt.isAfter(_clock.now())) {
      _api.token = (saved as Map<String, Object?>)['token']! as String;
      _set(SignedIn(session));
      return;
    }
    // Lisible mais finie, ou illisible : dans les deux cas il ne reste rien à garder.
    final forgotten = await _forget();
    _set(SignedOut(ended: session != null, incomplete: !forgotten, lastLogin: await _store.read(_login)));
  }

  /// Session gardée, si elle se lit et si la clé qui l'a ouverte est toujours là.
  Future<Session?> _usable(Object saved) async {
    if (saved case {'token': String _, 'key': final String key, 'session': final Object? body}) {
      if (key != await _keyName()) {
        return null;
      }
      try {
        return Session.read(Json.from(body));
      } on Unreadable {
        return null;
      }
    }
    return null;
  }

  /// L'application revient devant : une session finie entre-temps se ferme, une session ancienne est relue.
  Future<void> resume() async {
    if (session case final current?) {
      if (!current.expiresAt.isAfter(_clock.now())) {
        await _lose();
      } else if (_readAt == null || _clock.now().difference(_readAt!) > _rereadAfter) {
        try {
          await refresh();
        } on Failure {
          // Sans réponse, la session gardée sert encore. Une session refusée s'est déjà fermée d'elle-même.
        }
      }
    }
  }

  /// Relit la session au serveur : fin, changement de mot de passe demandé, nom corrigé.
  Future<void> refresh() async {
    final body = await _api.get('/api/mobile/session');
    if (_api.token case final token?) {
      await _open(token, body);
    }
  }

  Future<void> signIn({
    required String login,
    required String password,
    required String deviceName,
    String? code,
  }) async {
    final answer = await _api.send(
      'POST',
      '/api/mobile/session',
      anonymous: true,
      body: {'login': login.trim(), 'password': password, 'code': code, 'client': app.client, 'deviceName': deviceName},
    );
    await _opened(answer.body);
  }

  /// Change le mot de passe : les autres appareils sont déconnectés, celui-ci reçoit une session neuve.
  Future<void> changePassword({required String current, required String next}) async {
    await _opened(await _api.post('/api/mobile/session/password', {'currentPassword': current, 'newPassword': next}));
  }

  /// Quitte. Le serveur est prévenu si c'est possible ; sinon la clé détruite suffit à rendre la session inutilisable.
  Future<void> signOut() async {
    if (_closing || _state is! SignedIn) {
      return;
    }
    _closing = true;
    final login = session?.login;
    try {
      await _api.post('/api/mobile/session/end', const {}, const Duration(seconds: 4));
    } on Failure {
      // La clé est détruite juste après : la session restée ouverte au serveur ne peut plus servir à personne.
    }
    _set(SignedOut(incomplete: !await _forget(), lastLogin: login));
  }

  Future<List<ConnectedDevice>> devices() async =>
      Json.listOf(await _api.get('/api/account/devices'), ConnectedDevice.read);

  Future<void> disconnect(ConnectedDevice device) => _api.post('/api/account/devices/${device.id}/end');

  Future<void> dispose() async {
    _end?.cancel();
    for (final subscription in _subscriptions) {
      await subscription.cancel();
    }
    await _changes.close();
  }

  Future<void> _opened(Object? body) {
    final json = Json.from(body);
    return _open(json.text('token'), json.object('session'));
  }

  Future<void> _open(String token, Object? body) async {
    final session = Session.read(Json.from(body, 'session'));
    // Gardée avant d'être annoncée : une application tuée à cet instant reprend la bonne session.
    await _store.writeJson(_document, {'token': token, 'key': await _keyName(), 'session': session.toJson()});
    await _store.write(_login, session.login);
    _api.token = token;
    _readAt = _clock.now();
    _set(SignedIn(session));
  }

  Future<String> _keyName() async => base64UrlOf((await _key.publicPoint()).x);

  Future<void> _lose({bool givenAgain = false}) async {
    if (_closing || _state is! SignedIn) {
      return;
    }
    _closing = true;
    final login = session?.login;
    _set(SignedOut(ended: true, givenAgain: givenAgain, incomplete: !await _forget(), lastLogin: login));
  }

  /// Rien de la personne ne reste, sauf son identifiant et ce qui attend encore d'être envoyé (gardé par la file d'envoi). La clé
  /// d'abord : détruite, elle rend la session inutilisable même si le reste échoue. Faux si quelque chose a échoué.
  Future<bool> _forget() async {
    _api.token = null;
    var done = true;
    try {
      await _key.destroy();
    } on PhoneFailure {
      done = false;
    }
    try {
      await _store.clear(keep: kept);
    } on PhoneFailure {
      done = false;
    }
    return done;
  }

  /// Reprend l'heure du serveur, à faire avant de dater ou de compter quoi que ce soit.
  Future<void> restoreClock() async {
    try {
      if (await _store.readJson(_time) case final Object memory?) {
        _clock.restore(ClockMemory.read(memory));
      }
    } on FormatException {
      await _store.delete(_time);
    }
  }

  Future<void> _keepClock(ClockMemory memory) async {
    try {
      await _store.writeJson(_time, memory.toJson());
    } on PhoneFailure {
      // L'heure sera gardée à la réponse suivante.
    }
  }

  void _set(SessionState state) {
    _state = state;
    _closing = false;
    _end?.cancel();
    if (state case SignedIn(:final session)) {
      _watch(session);
    }
    if (!_changes.isClosed) {
      _changes.add(state);
    }
  }

  /// Ferme la session à l'heure dite, même sans réseau et sans que personne ne touche l'application.
  void _watch(Session session) {
    final left = session.expiresAt.difference(_clock.now());
    // Un minuteur de trente jours n'est pas fiable : au plus une heure à la fois, puis on regarde de nouveau.
    const step = Duration(hours: 1);
    _end = Timer(left < step ? left : step, () {
      if (session.expiresAt.isAfter(_clock.now())) {
        _watch(session);
      } else {
        unawaited(_lose());
      }
    });
  }
}
