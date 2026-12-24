import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:test/test.dart';

void main() {
  const checks = 'POST /api/inspection/checks';
  const reports = 'POST /api/inspection/reports';
  late FakeServer server;
  late MemoryOutbox store;
  late ServerClock clock;
  late JanusApi api;
  late Outbox outbox;
  late Map<String, int> known;

  /// Le serveur d'essai fait comme le vrai : la même demande rend la même ligne.
  Object? accept(Received request) {
    final id = known.putIfAbsent(request.body!['requestId']! as String, () => known.length + 1);
    return {'id': id, 'accepted': true};
  }

  Outbox open() => Outbox(store: store, api: api, clock: clock)..owner = 'sami';

  setUp(() async {
    server = FakeServer();
    store = MemoryOutbox();
    clock = ServerClock(device: () => server.now);
    api = server.api(clock: clock, fallbackKey: SoftwareKey.new)..token = 'jm_1';
    known = {};
    server.use({checks: accept, reports: accept});
    outbox = open();
    await outbox.open();
  });

  tearDown(() => outbox.close());

  OutboxItem check(String id, {String owner = 'sami', DateTime? at}) => OutboxItem(
    id: id,
    owner: owner,
    kind: 'check',
    path: '/api/inspection/checks',
    body: {'requestId': id, 'cardUid': '04A1'},
    occurredAt: at ?? server.now,
  );
  OutboxItem report(String id, String after) => OutboxItem(
    id: id,
    owner: 'sami',
    kind: 'report',
    path: '/api/inspection/reports',
    body: {'requestId': id, 'checkId': null, 'kind': 'NO_VALID_TICKET'},
    occurredAt: server.now,
    after: after,
  );

  test('un envoi est sur le disque avant de partir', () async {
    var onDisk = false;
    server.use({
      checks: (Received request) {
        onDisk = store.values.containsKey('a');
        return accept(request);
      },
    });
    final item = await outbox.add(check('a'));
    expect(onDisk, isTrue);
    expect((item.state, item.result!['id'], item.late), (SendState.sent, 1, false));
    expect(
      server.received.single.body!.containsKey('occurredAt'),
      isFalse,
      reason: 'en direct, le serveur retient sa propre heure',
    );
  });

  test('sans réseau, il attend, puis part avec sa vraie heure', () async {
    server.online = false;
    final item = await outbox.add(check('a'));
    expect((item.state, item.late, outbox.waiting), (SendState.waiting, true, 1));
    final at = server.now;
    server
      ..now = server.now.add(const Duration(hours: 3))
      ..online = true;
    await outbox.flush();
    expect(outbox.find('a')!.state, SendState.sent);
    expect(server.received.single.body!['occurredAt'], at.toIso8601String());
    expect(server.received.single.body!['deferred'], isTrue);
  });

  test('une horloge avancée puis remise à l’heure ne fait pas passer un contrôle pour un direct', () async {
    server.online = false;
    final item = await outbox.add(check('a', at: server.now.add(const Duration(hours: 5))));
    expect(item.late, isTrue);
    server.online = true;
    await outbox.flush();
    final body = server.received.single.body!;
    expect((body['occurredAt'], body['deferred']), (server.now.toIso8601String(), true));
  });

  test('le réseau revient seul : personne n’a à toucher l’application', () async {
    late void Function() ring;
    final link = <bool>[];
    await runZoned(
      () async {
        server.online = false;
        outbox.link.listen(link.add);
        await outbox.add(check('a'));
        expect(link, [false]);
        server.online = true;
        ring();
        await pumpEventQueue();
      },
      zoneSpecification: ZoneSpecification(
        createTimer: (self, parent, zone, duration, callback) {
          if (duration >= const Duration(seconds: 5) && duration < const Duration(seconds: 7)) {
            ring = callback;
            return parent.createTimer(zone, const Duration(days: 1), () {});
          }
          return parent.createTimer(zone, duration, callback);
        },
      ),
    );
    expect(outbox.find('a')!.state, SendState.sent);
    expect(link, [false, true]);
  });

  test('un contrôle en direct qui aboutit fait partir ceux qui attendaient', () async {
    server.online = false;
    await outbox.add(check('ancien'));
    server.online = true;
    await outbox.add(check('direct'));
    await Future<void>.delayed(const Duration(milliseconds: 200));
    expect(outbox.waiting, 0);
  });

  test('une réponse perdue ne fait pas deux contrôles', () async {
    server.losesReplies = true;
    expect((await outbox.add(check('a'))).state, SendState.waiting);
    server.losesReplies = false;
    await outbox.flush();
    expect((outbox.find('a')!.result!['id'], server.received.length, known.length), (1, 2, 1));
  });

  test('l’application tuée reprend la file du disque', () async {
    server.online = false;
    await outbox.add(check('a'));
    await outbox.add(check('b'));
    await outbox.close();
    server.online = true;
    outbox = open();
    await outbox.open();
    expect(outbox.waiting, 2);
    await outbox.flush();
    expect(
      [for (final request in server.received) request.body!['requestId']],
      ['a', 'b'],
      reason: 'dans l’ordre des actes',
    );
  });

  test('un constat attend son contrôle et part avec son numéro', () async {
    server.online = false;
    await outbox.add(check('a'));
    final waiting = await outbox.add(report('r', 'a'));
    expect(waiting.state, SendState.waiting);
    server.online = true;
    // Le constat seul, d'abord : son contrôle n'est pas encore arrivé.
    await outbox.flush();
    expect(server.asked(reports).single.body!['checkId'], 1);
    expect(outbox.find('r')!.state, SendState.sent);
  });

  test('un constat fait en ligne après un contrôle resté en attente ne part pas avant lui', () async {
    server.online = false;
    await outbox.add(check('a'));
    server
      ..online = true
      ..use({checks: Reply.refusal(503, 'service_busy')});
    expect((await outbox.add(report('r', 'a'))).state, SendState.waiting);
    expect(server.asked(reports), isEmpty);
  });

  test('un constat retrouve son contrôle même après un redémarrage le lendemain', () async {
    await outbox.add(check('a'));
    server.online = false;
    await outbox.add(report('r', 'a'));
    await outbox.close();
    server
      ..now = server.now.add(const Duration(hours: 19))
      ..online = true;
    outbox = open();
    await outbox.open();
    await outbox.flush();
    expect((outbox.find('r')!.state, outbox.find('r')!.error), (SendState.sent, null));
    expect(server.asked(reports).single.body!['checkId'], 1);
  });

  test('un refus définitif est gardé et ne bloque pas les suivants', () async {
    server.online = false;
    await outbox.add(check('a'));
    await outbox.add(report('r', 'a'));
    await outbox.add(check('b'));
    server
      ..online = true
      ..use({
        checks: (Received request) =>
            request.body!['requestId'] == 'a' ? Reply.refusal(400, 'invalid_card_uid') : accept(request),
      });
    await outbox.flush();
    expect(
      [for (final item in outbox.mine) (item.id, item.state, item.error)],
      [
        ('a', SendState.refused, 'invalid_card_uid'),
        ('r', SendState.refused, 'check_refused'),
        ('b', SendState.sent, null),
      ],
    );
  });

  test('un serveur occupé fait attendre, sans rien refuser', () async {
    server.use({checks: Reply.refusal(503, 'service_busy')});
    expect((await outbox.add(check('a'))).state, SendState.waiting);
    server.use({checks: Reply.refusal(500, 'internal_error')});
    await outbox.flush();
    expect(outbox.waiting, 1);
  });

  test('un envoi qui met le serveur en erreur ne retient pas les autres', () async {
    server.online = false;
    for (final id in ['mauvais', 'b', 'c']) {
      await outbox.add(check(id));
    }
    server
      ..online = true
      ..use({
        checks: (Received request) =>
            request.body!['requestId'] == 'mauvais' ? Reply.refusal(500, 'internal_error') : accept(request),
      });
    await outbox.flush();
    expect([for (final item in outbox.mine) item.state], [SendState.waiting, SendState.sent, SendState.sent]);
    // Il ne repart pas à chaque passage, mais il repart.
    await outbox.flush();
    expect(server.received.length, 3);
    server
      ..use({checks: accept})
      ..now = server.now.add(const Duration(minutes: 5));
    await outbox.flush();
    expect(outbox.waiting, 0);
  });

  test('un serveur entièrement en erreur n’est pas sollicité pour toute la file', () async {
    server.online = false;
    for (var i = 0; i < 12; i++) {
      await outbox.add(check('$i'));
    }
    server
      ..online = true
      ..use({checks: Reply.refusal(502, 'http_502')});
    await outbox.flush();
    expect(server.received.length, 3);
  });

  test('un compte à mettre en ordre garde la file ; elle repart ensuite', () async {
    server.online = false;
    await outbox.add(check('a'));
    await outbox.add(check('b'));
    server
      ..online = true
      ..use({checks: Reply.refusal(403, 'password_change_required')});
    await outbox.flush();
    expect((outbox.waiting, server.received.length), (2, 1));
    server.use({checks: accept});
    await outbox.flush();
    expect(outbox.waiting, 0);
  });

  test('une réponse déjà reçue n’est ni redemandée, ni remplacée par une attente', () async {
    server.online = false;
    await outbox.add(check('ancien'));
    server.online = true;
    final first = Completer<void>();
    final direct = Completer<void>();
    server.use({
      checks: (Received request) async {
        await (request.body!['requestId'] == 'ancien' ? first : direct).future;
        return accept(request);
      },
    });
    final adding = outbox.add(check('direct'));
    await pumpEventQueue();
    final flushing = outbox.flush();
    await pumpEventQueue();
    direct.complete();
    expect((await adding).state, SendState.sent);
    server.use({checks: Reply.refusal(503, 'service_busy')});
    first.complete();
    await flushing;
    expect(server.received.where((request) => request.body!['requestId'] == 'direct'), hasLength(1));
    expect(outbox.find('direct')!.state, SendState.sent);
  });

  test('une réponse illisible veut dire reçu, pas refusé', () async {
    server.use({
      checks: (Received request) {
        accept(request);
        return ['inattendu'];
      },
    });
    final item = await outbox.add(check('a'));
    expect((item.state, item.error, known.length), (SendState.sent, OutboxItem.unreadable, 1));
  });

  test('un envoi écrit par une version inconnue n’empêche pas de lire les autres', () async {
    await outbox.add(check('a'));
    await outbox.add(check('b'));
    store.values['a'] = store.values['a']!.replaceFirst('"sent"', '"parked"');
    await outbox.close();
    outbox = open();
    await outbox.open();
    expect([for (final item in outbox.mine) item.id], ['b']);
  });

  test('un envoi n’est jamais sans auteur', () async {
    await expectLater(outbox.add(check('a', owner: '')), throwsA(isA<PhoneFailure>()));
    expect(store.values, isEmpty);
  });

  test('au-delà de 72 heures, un contrôle n’est plus envoyé et le dit', () async {
    server.online = false;
    await outbox.add(check('a'));
    server
      ..online = true
      ..now = server.now.add(const Duration(hours: 72, minutes: 1));
    await outbox.flush();
    expect((outbox.find('a')!.error, server.received.length), ('too_old', 0));
  });

  test('personne n’envoie à la place d’un autre', () async {
    server.online = false;
    await outbox.add(check('a'));
    outbox.owner = 'leila';
    server.online = true;
    await outbox.flush();
    expect((server.received.length, outbox.waiting, outbox.waitingForOthers), (0, 0, 1));
    outbox.owner = null;
    await outbox.flush();
    expect(server.received, isEmpty);
    outbox.owner = 'sami';
    await outbox.flush();
    expect(outbox.find('a')!.state, SendState.sent);
  });

  test('une session finie garde la file intacte', () async {
    server.use({checks: Reply.refusal(401, 'unauthorized')});
    final item = await outbox.add(check('a'));
    expect((item.state, item.late), (SendState.waiting, false));
  });

  test('deux passages en même temps n’envoient qu’une fois', () async {
    server.online = false;
    await outbox.add(check('a'));
    server.online = true;
    await Future.wait([outbox.flush(), outbox.flush(), outbox.flush()]);
    expect(server.received, hasLength(1));
  });

  test('un disque plein à l’écriture est dit tout de suite ; plein à la réponse, l’envoi repart', () async {
    store.full = true;
    await expectLater(outbox.add(check('a')), throwsA(isA<PhoneFailure>()));
    expect(server.received, isEmpty);
    store.full = false;
    server.use({
      checks: (Received request) {
        store.full = true;
        return accept(request);
      },
    });
    expect((await outbox.add(check('b'))).state, SendState.waiting);
    store.full = false;
    server.use({checks: accept});
    await outbox.flush();
    expect((outbox.find('b')!.state, '$known'), (SendState.sent, '{b: 1}'));
  });

  test('ce qui est terminé depuis longtemps s’efface ; ce qui attend, jamais', () async {
    await outbox.add(check('fini'));
    server.online = false;
    await outbox.add(check('attend'));
    server.now = server.now.add(const Duration(hours: 30));
    await outbox.close();
    outbox = open();
    await outbox.open();
    expect([for (final item in outbox.mine) item.id], ['attend']);
    expect(store.values.keys, ['attend']);
  });

  test('après une déconnexion, il ne reste que ce qui attend, et pas plus de trois jours', () async {
    await outbox.add(check('fini'));
    server.online = false;
    await outbox.add(check('attend'));
    outbox.owner = null;
    await outbox.forgetEnded();
    expect(store.values.keys, ['attend']);
    server.now = server.now.add(const Duration(days: 60));
    await outbox.close();
    outbox = Outbox(store: store, api: api, clock: clock)..owner = 'leila';
    await outbox.open();
    expect(outbox.waitingForOthers, 0);
    server.now = server.now.add(const Duration(days: 1));
    await outbox.close();
    outbox = Outbox(store: store, api: api, clock: clock)..owner = 'leila';
    await outbox.open();
    expect(store.values, isEmpty);
  });

  test('l’attente double, reste bornée, et suit celle que demande le serveur', () async {
    final waits = <int>[];
    await runZoned(
      () async {
        server.online = false;
        await outbox.add(check('a'));
        for (var i = 0; i < 9; i++) {
          await outbox.flush();
        }
        server
          ..online = true
          ..use({
            checks: Reply.refusal(429, 'rate_limited', {'retry-after': '300'}),
          });
        await outbox.flush();
      },
      zoneSpecification: ZoneSpecification(
        createTimer: (self, parent, zone, duration, callback) {
          if (duration >= const Duration(seconds: 5) && duration != const Duration(seconds: 8)) {
            waits.add(duration.inMilliseconds);
          }
          return parent.createTimer(zone, duration, callback);
        },
      ),
    );
    expect(waits.first, inInclusiveRange(5000, 6700));
    expect(waits.sublist(0, 9).every((wait) => wait <= 160000), isTrue);
    expect(waits[8], greaterThanOrEqualTo(120000));
    expect(waits.last, inInclusiveRange(300000, 420000));
  });
}
