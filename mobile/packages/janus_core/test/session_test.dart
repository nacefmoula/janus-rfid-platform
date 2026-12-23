import 'dart:convert';

import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:test/test.dart';

void main() {
  late FakeServer server;
  late SoftwareKey key;
  late MemoryDocuments store;
  late JanusApi api;
  late SessionRepository sessions;

  Map<String, Object?> view({
    String login = 'sami.gharbi',
    String? pending,
    Duration life = const Duration(hours: 10),
  }) => {
    'login': login,
    'displayName': 'Sami Gharbi',
    'client': 'CONTROLE',
    'organizationName': 'Transport du Grand Tunis',
    'pendingStep': pending,
    'expiresAt': server.now.add(life).toIso8601String(),
  };

  void open() {
    final clock = ServerClock(device: () => server.now);
    api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
    sessions = SessionRepository(app: JanusApp.inspector, api: api, store: store, key: key, clock: clock);
  }

  setUp(() {
    server = FakeServer();
    key = SoftwareKey();
    store = MemoryDocuments();
    open();
    server.use({
      'POST /api/mobile/session': {'token': 'jm_1', 'session': view()},
      'POST /api/mobile/session/end': null,
    });
  });

  Future<void> signIn() => sessions.signIn(login: ' sami.gharbi ', password: 'phrase', deviceName: 'Pixel');

  test('la connexion envoie l’application et le téléphone, et garde la session', () async {
    await signIn();
    expect(server.received.single.body, {
      'login': 'sami.gharbi',
      'password': 'phrase',
      'code': null,
      'client': 'CONTROLE',
      'deviceName': 'Pixel',
    });
    expect(sessions.session!.displayName, 'Sami Gharbi');
    expect(api.token, 'jm_1');
    expect(store.values.values.join(), isNot(contains('phrase')), reason: 'le mot de passe n’est jamais gardé');
  });

  test('une connexion refusée ne change rien', () async {
    await sessions.restore();
    server.use({'POST /api/mobile/session': Reply.refusal(401, 'invalid_credentials')});
    await expectLater(signIn(), throwsA(isA<Refused>()));
    expect(sessions.state, isA<SignedOut>());
    expect(store.values, isEmpty);
  });

  test('l’application rouverte sans réseau reprend la session', () async {
    await signIn();
    server.online = false;
    open();
    await sessions.restore();
    expect(sessions.session!.login, 'sami.gharbi');
    expect(api.token, 'jm_1');
  });

  test('une session finie, ou illisible, demande une nouvelle connexion', () async {
    await signIn();
    server.now = server.now.add(const Duration(hours: 10));
    open();
    await sessions.restore();
    expect(sessions.state, isA<SignedOut>().having((s) => (s.ended, s.lastLogin), 'fin', (true, 'sami.gharbi')));
    expect((api.token, key.destroyed, store.values.keys.join(',')), (null, 1, 'last-login'));

    store.values['session'] = jsonEncode({
      'token': 'jm_2',
      'offset': 0,
      'session': {'login': 3},
    });
    open();
    await sessions.restore();
    expect(sessions.state, isA<SignedOut>().having((s) => s.ended, 'fin', false));
    store.values['session'] = '{';
    open();
    await sessions.restore();
    expect(sessions.state, isA<SignedOut>());
  });

  test('se déconnecter prévient le serveur, détruit la clé et ne laisse rien de la personne', () async {
    await signIn();
    store.values['cards'] = 'données';
    await sessions.signOut();
    expect(server.asked('POST /api/mobile/session/end'), hasLength(1));
    expect((api.token, key.destroyed, store.values.keys.join(',')), (null, 1, 'last-login'));
    expect(sessions.state, isA<SignedOut>().having((s) => (s.ended, s.lastLogin), 'fin', (false, 'sami.gharbi')));
  });

  test('se déconnecter sans réseau marche aussi : la clé détruite suffit', () async {
    await signIn();
    server.online = false;
    await sessions.signOut();
    expect((api.token, key.destroyed), (null, 1));
  });

  test('une session coupée par le serveur ramène à la connexion et le dit', () async {
    await signIn();
    final states = <SessionState>[];
    sessions.changes.listen(states.add);
    server.use({'GET /api/account/devices': Reply.refusal(401, 'unauthorized')});
    await expectLater(sessions.devices(), throwsA(isA<SessionEnded>()));
    await pumpEventQueue();
    expect(states.single, isA<SignedOut>().having((s) => s.ended, 'fin', true));
  });

  test('un nouveau mot de passe remplace le jeton', () async {
    server.use({
      'POST /api/mobile/session': {'token': 'jm_1', 'session': view(pending: 'password_change_required')},
      'POST /api/mobile/session/password': {'token': 'jm_2', 'session': view()},
    });
    await signIn();
    expect(sessions.session!.mustChangePassword, isTrue);
    await sessions.changePassword(current: 'phrase', next: 'une autre phrase');
    expect((api.token, sessions.session!.mustChangePassword), ('jm_2', false));
    open();
    await sessions.restore();
    expect(api.token, 'jm_2');
  });

  test('les appareils se lisent et se déconnectent', () async {
    await signIn();
    server.use({
      'GET /api/account/devices': [
        {
          'id': 4,
          'client': 'WEB',
          'deviceName': null,
          'createdAt': '2026-12-23T08:00:00Z',
          'lastSeenAt': '2026-12-23T08:10:00Z',
          'current': false,
        },
      ],
      'POST /api/account/devices/4/end': null,
    });
    final device = (await sessions.devices()).single;
    expect((device.name, device.client, device.current), (null, 'WEB', false));
    await sessions.disconnect(device);
    expect(server.asked('POST /api/account/devices/4/end'), hasLength(1));
  });

  group('dernière donnée connue', () {
    CachedReading<int> reading() => CachedReading(
      store: store,
      clock: ServerClock(device: () => server.now),
      name: 'compte',
      fetch: () => api.get('/api/compte'),
      read: (body) => Json.from(body).integer('n'),
    );

    test('elle sert sans réseau, avec sa date, et jamais à la place d’un refus', () async {
      server.use({
        'GET /api/compte': {'n': 5},
      });
      final first = await reading().load();
      expect((first.value, first.fromPhone), (5, false));
      final read = server.now;
      server
        ..now = server.now.add(const Duration(hours: 2))
        ..online = false;
      final saved = await reading().load();
      expect((saved.value, saved.at, saved.fromPhone), (5, read, true));
      server
        ..online = true
        ..use({'GET /api/compte': Reply.refusal(403, 'forbidden')});
      await expectLater(reading().load(), throwsA(isA<Refused>()));
      server.use({'GET /api/compte': Reply.refusal(503, 'service_busy')});
      expect((await reading().load()).fromPhone, isTrue);
    });

    test('un contenu gardé qui n’est plus lisible est oublié', () async {
      store.values['compte'] = jsonEncode({
        'at': '2026-12-23T08:00:00Z',
        'body': {'n': 'cinq'},
      });
      expect(await reading().saved(), isNull);
      expect(store.values, isEmpty);
      server.online = false;
      await expectLater(reading().load(), throwsA(isA<NoConnection>()));
    });
  });
}
