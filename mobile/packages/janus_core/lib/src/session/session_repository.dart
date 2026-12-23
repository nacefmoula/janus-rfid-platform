import 'dart:async';

import '../api/janus_api.dart';
import '../foundation/failure.dart';
import '../foundation/json.dart';
import '../foundation/server_clock.dart';
import '../security/device_key.dart';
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

/// Personne n'est connecté. [ended] : la session précédente s'est arrêtée sans que la personne le demande.
final class SignedOut extends SessionState {
  const SignedOut({this.ended = false, this.lastLogin});

  final bool ended;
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
    _subscription = _api.sessionEnded.listen((_) => unawaited(_lose()));
  }

  static const String _document = 'session';
  static const String _login = 'last-login';

  /// Langue choisie dans l'application.
  static const String languageDocument = 'language';

  /// Documents qui survivent à la déconnexion : l'identifiant proposé la fois suivante, et la langue.
  static const Set<String> kept = {_login, languageDocument};

  final JanusApp app;
  final JanusApi _api;
  final DocumentStore _store;
  final DeviceKey _key;
  final ServerClock _clock;
  late final StreamSubscription<void> _subscription;
  final StreamController<SessionState> _changes = StreamController.broadcast(sync: true);
  SessionState _state = const SessionLoading();

  SessionState get state => _state;
  Stream<SessionState> get changes => _changes.stream;

  Session? get session => switch (_state) {
    SignedIn(:final session) => session,
    _ => null,
  };

  /// Reprend la session gardée. Sans réseau, elle sert telle quelle jusqu'à sa fin : le serveur reste seul juge à la demande suivante.
  Future<void> restore() async {
    final saved = await _store.readJson(_document);
    try {
      if (saved case {'token': final String token, 'offset': final int offset, 'session': final Object? body}) {
        final session = Session.read(Json.from(body));
        _clock.restore(Duration(milliseconds: offset));
        if (session.expiresAt.isAfter(_clock.now())) {
          _api.token = token;
          _set(SignedIn(session));
          return;
        }
        await _forget();
        _set(SignedOut(ended: true, lastLogin: await _store.read(_login)));
        return;
      }
    } on Unreadable {
      await _forget();
    }
    _set(SignedOut(lastLogin: await _store.read(_login)));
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
    _api.token = null;
    final body = await _api.post('/api/mobile/session', {
      'login': login.trim(),
      'password': password,
      'code': code,
      'client': app.client,
      'deviceName': deviceName,
    });
    await _opened(body);
  }

  /// Change le mot de passe : les autres appareils sont déconnectés, celui-ci reçoit une session neuve.
  Future<void> changePassword({required String current, required String next}) async {
    await _opened(await _api.post('/api/mobile/session/password', {'currentPassword': current, 'newPassword': next}));
  }

  /// Quitte. Le serveur est prévenu si c'est possible ; sinon la clé détruite suffit à rendre la session inutilisable.
  Future<void> signOut() async {
    try {
      await _api.post('/api/mobile/session/end', const {}, const Duration(seconds: 4));
    } on Failure {
      // La clé est détruite juste après : la session restée ouverte au serveur ne peut plus servir à personne.
    }
    final login = session?.login;
    await _forget();
    _set(SignedOut(lastLogin: login));
  }

  Future<List<ConnectedDevice>> devices() async =>
      Json.listOf(await _api.get('/api/account/devices'), ConnectedDevice.read);

  Future<void> disconnect(ConnectedDevice device) => _api.post('/api/account/devices/${device.id}/end');

  Future<void> dispose() async {
    await _subscription.cancel();
    await _changes.close();
  }

  Future<void> _opened(Object? body) {
    final json = Json.from(body);
    return _open(json.text('token'), json.object('session'));
  }

  Future<void> _open(String token, Object? body) async {
    final session = Session.read(Json.from(body, 'session'));
    // Gardée avant d'être annoncée : une application tuée à cet instant reprend la bonne session.
    await _store.writeJson(_document, {
      'token': token,
      'offset': _clock.offset.inMilliseconds,
      'session': session.toJson(),
    });
    await _store.write(_login, session.login);
    _api.token = token;
    _set(SignedIn(session));
  }

  Future<void> _lose() async {
    if (_state is! SignedIn) {
      return;
    }
    final login = session?.login;
    await _forget();
    _set(SignedOut(ended: true, lastLogin: login));
  }

  /// Rien de la personne ne reste, sauf son identifiant et ce qui attend encore d'être envoyé (gardé par la file d'envoi).
  Future<void> _forget() async {
    _api.token = null;
    await _store.clear(keep: kept);
    await _key.destroy();
  }

  void _set(SessionState state) {
    _state = state;
    if (!_changes.isClosed) {
      _changes.add(state);
    }
  }
}
