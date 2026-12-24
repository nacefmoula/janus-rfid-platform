import 'dart:async';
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
    expect(store.values.keys, ['clock']);
  });

  test('redonner son mot de passe, même faux, n’abîme pas la session ouverte', () async {
    await signIn();
    server.use({'POST /api/mobile/session': Reply.refusal(401, 'invalid_credentials')});
    await expectLater(signIn(), throwsA(isA<Refused>()));
    expect(sessions.state, isA<SignedIn>());
    expect(api.token, 'jm_1');
    expect(server.received.last.headers.containsKey('authorization'), isFalse);
    server.online = false;
    await expectLater(signIn(), throwsA(isA<NoConnection>()));
    expect(api.token, 'jm_1');
  });

  test('la session se ferme à son heure, sans réseau et sans redémarrer', () async {
    await signIn();
    server
      ..online = false
      ..now = server.now.add(const Duration(hours: 10, seconds: 1));
    await sessions.resume();
    expect(sessions.state, isA<SignedOut>().having((s) => s.ended, 'fin', true));
  });

  test('reculer l’horloge du téléphone ne rouvre pas une session finie', () async {
    var device = server.now;
    void openWith() {
      final clock = ServerClock(device: () => device);
      api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
      sessions = SessionRepository(app: JanusApp.inspector, api: api, store: store, key: key, clock: clock);
    }

    openWith();
    await signIn();
    server.now = device = server.now.add(const Duration(hours: 9, minutes: 59));
    await sessions.refresh().catchError((Object _) {});
    server.use({'GET /api/mobile/session': view(life: const Duration(minutes: 1))});
    await sessions.refresh();
    server
      ..online = false
      ..now = server.now.add(const Duration(minutes: 2));
    device = device.subtract(const Duration(days: 1));
    openWith();
    await sessions.restore();
    // L'heure vue ne recule pas : il reste au plus la minute que le serveur avait annoncée.
    expect(sessions.session?.expiresAt.difference(server.now).inMinutes ?? 0, lessThanOrEqualTo(1));
  });

  test('un effacement impossible ferme quand même la session, et se dit', () async {
    final broken = _StuckDocuments();
    final clock = ServerClock(device: () => server.now);
    api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
    sessions = SessionRepository(app: JanusApp.inspector, api: api, store: broken, key: key, clock: clock);
    await signIn();
    await sessions.signOut();
    expect(sessions.state, isA<SignedOut>().having((s) => s.incomplete, 'incomplet', true));
    expect((api.token, key.destroyed), (null, 1));
    // Au redémarrage, la session restée sur le disque ne sert à rien : sa clé n'existe plus.
    sessions = SessionRepository(app: JanusApp.inspector, api: api, store: broken, key: key, clock: clock);
    await sessions.restore();
    expect(sessions.state, isA<SignedOut>());
  });

  test('un accès refait ailleurs se dit', () async {
    await signIn();
    server.use({'GET /api/account/devices': Reply.refusal(401, 'access_reset')});
    await expectLater(sessions.devices(), throwsA(isA<SessionEnded>()));
    await pumpEventQueue();
    expect(sessions.state, isA<SignedOut>().having((s) => (s.ended, s.givenAgain), 'fin', (true, true)));
  });

  test('l’écart d’horloge appris en route sert après un redémarrage sans réseau', () async {
    var drift = const Duration(minutes: -30);
    late ServerClock clock;
    void openWith() {
      clock = ServerClock(device: () => server.now.add(drift));
      api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
      sessions = SessionRepository(app: JanusApp.inspector, api: api, store: store, key: key, clock: clock);
    }

    openWith();
    await signIn();
    expect(clock.offset, const Duration(minutes: 30));
    drift = Duration.zero;
    server.use({'GET /api/account/devices': <Object?>[]});
    await sessions.devices();
    server.online = false;
    openWith();
    await sessions.restore();
    expect(clock.now(), server.now);
  });

  test('l’horloge du téléphone réglée hors réseau ne change pas l’heure des contrôles', () {
    var device = server.now;
    var uptime = const Duration(hours: 3);
    final clock = ServerClock(device: () => device, uptime: () => uptime, boot: '41');
    final memories = <ClockMemory>[];
    clock.changes.listen(memories.add);
    clock.learn(server.now);
    device = device.add(const Duration(hours: 6));
    uptime += const Duration(minutes: 20);
    expect(clock.now(), server.now.add(const Duration(minutes: 20)));

    // Le même allumage garde cette assurance ; un redémarrage retombe sur l'horloge, jamais avant la dernière heure vue.
    final again = ServerClock(device: () => device, uptime: () => uptime, boot: '41')
      ..restore(ClockMemory.read(jsonDecode(jsonEncode(memories.single.toJson()))));
    expect(again.now(), server.now.add(const Duration(minutes: 20)));
    final rebooted = ServerClock(
      device: () => server.now.subtract(const Duration(days: 2)),
      uptime: () => Duration.zero,
      boot: '42',
    )..restore(memories.single);
    expect(rebooted.now(), server.now);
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
    expect((api.token, key.destroyed), (null, 1));
    expect(store.values.keys, unorderedEquals(['last-login', 'clock']));

    store.values['session'] = jsonEncode({
      'token': 'jm_2',
      'key': base64UrlOf((await key.publicPoint()).x),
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
    expect((api.token, key.destroyed), (null, 1));
    expect(store.values.keys, unorderedEquals(['last-login', 'clock']));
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
    setUp(signIn);
    CachedReading<int> reading() => CachedReading(
      store: store,
      clock: ServerClock(device: () => server.now),
      owner: () => sessions.session?.login,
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
      final busy = await reading().load();
      expect(busy.fromPhone, isTrue);
      expect(busy.failure, isA<Refused>());
    });

    test('elle n’appartient qu’à la personne qui l’a lue', () async {
      final gate = Completer<void>();
      server.use({
        'GET /api/compte': (Received _) async {
          await gate.future;
          return {'n': 5};
        },
      });
      final loading = reading().load();
      await pumpEventQueue();
      await sessions.signOut();
      gate.complete();
      await expectLater(loading, throwsA(isA<SessionEnded>()));
      expect(store.values.keys, isNot(contains('compte')));

      // Restée malgré tout sur le disque, elle ne se lit pas sous un autre nom.
      store.values['compte'] = jsonEncode({
        'at': '2026-12-23T08:00:00Z',
        'owner': 'sami.gharbi',
        'body': {'n': 5},
      });
      server.use({
        'POST /api/mobile/session': {'token': 'jm_2', 'session': view(login: 'leila.hamdi')},
      });
      await signIn();
      expect(await reading().saved(), isNull);
      expect(store.values.keys, isNot(contains('compte')));
    });

    test('un téléphone plein montre quand même la réponse', () async {
      final full = CachedReading<int>(
        store: _FullDocuments(),
        clock: ServerClock(device: () => server.now),
        owner: () => 'sami.gharbi',
        name: 'compte',
        fetch: () async => {'n': 5},
        read: (body) => Json.from(body).integer('n'),
      );
      expect((await full.load()).value, 5);
    });

    test('un contenu gardé qui n’est plus lisible est oublié', () async {
      store.values['compte'] = jsonEncode({
        'at': '2026-12-23T08:00:00Z',
        'owner': 'sami.gharbi',
        'body': {'n': 'cinq'},
      });
      expect(await reading().saved(), isNull);
      expect(store.values.keys, isNot(contains('compte')));
      server.online = false;
      await expectLater(reading().load(), throwsA(isA<NoConnection>()));
    });
  });
}

/// Un disque qui refuse d'effacer.
class _StuckDocuments extends MemoryDocuments {
  @override
  Future<void> clear({Set<String> keep = const {}}) async => throw const PhoneFailure('sqlite');
}

/// Un disque plein.
class _FullDocuments extends MemoryDocuments {
  @override
  Future<void> write(String name, String text) async => throw const PhoneFailure('full');
}
