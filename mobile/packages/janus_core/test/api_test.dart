import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:crypto/crypto.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:test/test.dart';

Map<String, Object?> _part(String token, int index) =>
    jsonDecode(utf8.decode(base64Url.decode(base64Url.normalize(token.split('.')[index])))) as Map<String, Object?>;

void main() {
  late FakeServer server;
  late SoftwareKey key;
  late JanusApi api;

  setUp(() {
    server = FakeServer();
    key = SoftwareKey();
    api = server.api(key: key, fallbackKey: SoftwareKey.new);
  });

  group('preuve signée', () {
    test('elle décrit cette demande, et elle est signée par la clé du téléphone', () async {
      server.use({'GET /api/x?a=1': const <String, Object?>{}});
      api.token = 'jm_jeton';
      await api.get('/api/x?a=1');
      final request = server.received.single;
      expect(request.headers['authorization'], 'DPoP jm_jeton');
      final proof = request.headers['dpop']!;
      final parts = proof.split('.');
      final point = await key.publicPoint();
      expect(_part(proof, 0), {
        'typ': 'dpop+jwt',
        'alg': 'ES256',
        'jwk': {'kty': 'EC', 'crv': 'P-256', 'x': base64UrlOf(point.x), 'y': base64UrlOf(point.y)},
      });
      final claims = _part(proof, 1);
      expect(claims['htm'], 'GET');
      expect(claims['htu'], 'https://janus.test/api/x', reason: 'les paramètres n’y sont pas');
      expect(claims['iat'], server.now.millisecondsSinceEpoch ~/ 1000);
      expect(claims['ath'], base64UrlOf(sha256.convert(ascii.encode('jm_jeton')).bytes));
      expect(
        key.verify(ascii.encode('${parts[0]}.${parts[1]}'), base64Url.decode(base64Url.normalize(parts[2]))),
        isTrue,
      );
    });

    test('elle ne sert jamais deux fois, et elle n’a pas d’empreinte sans jeton', () async {
      server.use({'POST /api/x': null});
      await api.post('/api/x');
      await api.post('/api/x');
      final claims = [for (final request in server.received) _part(request.headers['dpop']!, 1)];
      expect(claims.map((claim) => claim['jti']).toSet(), hasLength(2));
      expect(claims.every((claim) => (claim['jti']! as String).length >= 16), isTrue);
      expect(claims.any((claim) => claim.containsKey('ath')), isFalse);
      expect(server.received.first.headers.containsKey('authorization'), isFalse);
    });

    test('la signature a toujours 64 octets, même quand un nombre est court', () async {
      for (var i = 0; i < 60; i++) {
        final message = Uint8List.fromList([i]);
        final signature = await key.sign(message);
        expect(signature, hasLength(64));
        expect(key.verify(message, signature), isTrue);
      }
    });
  });

  group('horloge', () {
    test('une horloge fausse est corrigée avec l’heure du serveur, puis la demande repart', () async {
      final wrong = ServerClock(device: () => server.now.subtract(const Duration(minutes: 40)));
      api = server.api(key: key, clock: wrong, fallbackKey: SoftwareKey.new);
      server.use({
        'GET /api/x': (Received request) {
          final iat = _part(request.headers['dpop']!, 1)['iat']! as int;
          final late = (server.now.millisecondsSinceEpoch ~/ 1000 - iat).abs() > 120;
          return late ? Reply.refusal(401, 'proof_wrong_time') : const <String, Object?>{'ok': true};
        },
      });
      expect(await api.get('/api/x'), {'ok': true});
      expect(server.received, hasLength(2));
      expect(wrong.now(), server.now);
      await api.get('/api/x');
      expect(server.received, hasLength(3), reason: 'l’écart est retenu');
    });

    test('un serveur qui refuse toujours l’heure ne fait pas boucler l’application', () async {
      server.use({'GET /api/x': Reply.refusal(401, 'proof_wrong_time')});
      await expectLater(api.get('/api/x'), throwsA(isA<Refused>().having((r) => r.code, 'code', 'proof_wrong_time')));
      expect(server.received, hasLength(2));
    });

    test('un petit écart, dû au trajet, est ignoré', () {
      final clock = ServerClock(device: () => server.now)..learn(server.now.add(const Duration(seconds: 2)));
      expect(clock.offset, Duration.zero);
      clock.learn(server.now.add(const Duration(minutes: 5)));
      expect(clock.offset, const Duration(minutes: 5));
      clock.learn(server.now.add(const Duration(seconds: 1)));
      expect(clock.offset, Duration.zero, reason: 'la personne a corrigé son téléphone');
    });
  });

  group('échecs', () {
    Future<Object?> failure(Future<Object?> request) =>
        request.then<Object?>((_) => null, onError: (Object error) => error);

    test('chaque réponse devient un échec nommé', () async {
      final cases = <(Reply, Matcher)>[
        (
          Reply.refusal(404, 'card_not_found'),
          isA<Refused>().having((r) => (r.code, r.canRetry), 'code', ('card_not_found', false)),
        ),
        (
          Reply.refusal(503, 'service_busy', {'retry-after': '7'}),
          isA<Refused>().having((r) => (r.canRetry, r.retryAfter), 'attente', (true, const Duration(seconds: 7))),
        ),
        (
          Reply.refusal(429, 'rate_limited', {'retry-after': 'demain'}),
          isA<Refused>().having((r) => (r.canRetry, r.retryAfter), 'attente', (true, null)),
        ),
        (const Reply(502, '<html>'), isA<Refused>().having((r) => r.code, 'code', 'http_502')),
        (
          const Reply(302, null, {'location': 'https://ailleurs.test/'}),
          isA<Refused>().having((r) => r.code, 'code', 'http_302'),
        ),
      ];
      for (final (reply, matcher) in cases) {
        server.use({'GET /api/x': reply});
        expect(await failure(api.get('/api/x')), matcher);
      }
    });

    test('sans réseau, sans réponse à temps ou devant un faux serveur, rien n’est deviné', () async {
      server.online = false;
      expect(await failure(api.get('/api/x')), isA<NoConnection>());

      JanusApi with_(Future<http.Response> Function(http.Request) answer) {
        final clock = ServerClock();
        return JanusApi(
          server: Uri.parse('https://janus.test'),
          client: MockClient(answer),
          signer: ProofSigner(key, clock),
          clock: clock,
          timeout: const Duration(milliseconds: 60),
        );
      }

      expect(
        await failure(
          with_((_) => Future.delayed(const Duration(seconds: 5), () => http.Response('{}', 200))).get('/x'),
        ),
        isA<NoConnection>(),
      );
      expect(
        await failure(with_((_) async => throw const HandshakeException('bad certificate')).get('/x')),
        isA<UntrustedServer>(),
      );
      expect(await failure(with_((_) async => http.Response('pas du json', 200)).get('/x')), isA<Unreadable>());
      expect(
        await failure(with_((_) async => http.Response.bytes(Uint8List(JanusApi.maxBytes + 1), 200)).get('/x')),
        isA<Unreadable>(),
      );
    });

    test('un 401 pendant une session la termine ; à la connexion, c’est un mauvais mot de passe', () async {
      var ended = 0;
      api.sessionEnded.listen((_) => ended++);
      server.use({'GET /api/x': Reply.refusal(401, 'unauthorized')});
      expect(await failure(api.get('/api/x')), isA<Refused>());
      expect(ended, 0);
      api.token = 'jm_jeton';
      expect(await failure(api.get('/api/x')), isA<SessionEnded>());
      expect(ended, 1);
    });

    test('une vieille demande refusée ne ferme pas la session ouverte entre-temps', () async {
      var ended = 0;
      api.sessionEnded.listen((_) => ended++);
      api.token = 'jm_ancien';
      server.use({
        'GET /api/x': (Received _) {
          api.token = 'jm_nouveau';
          return Reply.refusal(401, 'unauthorized');
        },
      });
      expect(await failure(api.get('/api/x')), isA<SessionEnded>());
      expect(ended, 0);
    });
  });

  test('un contenu déjà connu ne voyage pas deux fois', () async {
    server.use({
      'GET /api/x': (Received request) =>
          request.headers['if-none-match'] == '"v1"' ? const Reply(304) : const Reply(200, {'v': 1}, {'etag': '"v1"'}),
    });
    final first = await api.send('GET', '/api/x');
    expect((first.tag, first.unchanged), ('"v1"', false));
    final again = await api.send('GET', '/api/x', knownTag: first.tag);
    expect((again.tag, again.unchanged, again.body), ('"v1"', true, null));
  });

  group('lecture stricte', () {
    test('un champ absent ou d’un autre type porte son nom', () {
      const json = Json({
        'n': 3,
        't': 'x',
        'd': '2026-02-30',
        'i': 'hier',
        'l': [1],
      });
      for (final (read, name) in <(Object? Function(), String)>[
        (() => json.text('n'), 'n'),
        (() => json.integer('absent'), 'absent'),
        (() => json.day('d'), 'd'),
        (() => json.instant('i'), 'i'),
        (() => json.texts('l'), 'l'),
        (() => json.list('l', (item) => item), 'l'),
        (() => json.object('t'), 't'),
        (() => Json.from(const <Object?>[]), 'body'),
      ]) {
        expect(read, throwsA(isA<Unreadable>().having((u) => u.detail, 'detail', name)));
      }
      expect((json.textOrNull('z'), json.dayOrNull('z'), json.instantOrNull('z')), (null, null, null));
    });

    test('une journée n’a ni heure ni fuseau', () {
      final day = Day.tryParse('2026-12-31')!;
      expect((day.addDays(1).toString(), day.addDays(1).since(day), day < day.addDays(1)), ('2027-01-01', 1, true));
      expect([Day.tryParse('2026-2-3'), Day.tryParse('2026-13-01'), Day.tryParse('')], everyElement(isNull));
      expect(Day.tryParse('2028-02-29'), const Day(2028, 2, 29));
    });
  });

  test('un identifiant de demande est un UUID version 4', () {
    final ids = {for (var i = 0; i < 200; i++) newRequestId()};
    expect(ids, hasLength(200));
    expect(
      ids,
      everyElement(matches(RegExp(r'^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$'))),
    );
  });
}
