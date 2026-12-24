import 'dart:convert';
import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';

void main() {
  final messenger = TestWidgetsFlutterBinding.ensureInitialized().defaultBinaryMessenger;
  const crypto = MethodChannel('janus/crypto');
  const phone = MethodChannel('janus/phone');
  const cards = EventChannel('janus/cards');

  test('la clé est lue une fois, puis oubliée quand elle est détruite', () async {
    var reads = 0;
    messenger.setMockMethodCallHandler(crypto, (call) async {
      if (call.method == 'publicPoint') {
        reads++;
        return Uint8List.fromList(List.generate(64, (i) => i));
      }
      return null;
    });
    final key = HardwareDeviceKey();
    expect((await key.publicPoint()).y.first, 32);
    await key.publicPoint();
    expect(reads, 1);
    await key.destroy();
    await key.publicPoint();
    expect(reads, 2);
  });

  test('un coffre qui refuse devient un échec du téléphone', () async {
    messenger.setMockMethodCallHandler(
      crypto,
      (call) async => throw PlatformException(code: 'device', message: 'KeyStoreException'),
    );
    await expectLater(HardwareDeviceKey().sign(Uint8List(1)), throwsA(isA<PhoneFailure>()));
    await expectLater(const HardwareVault().seal(Uint8List(1), 'x'), throwsA(isA<PhoneFailure>()));
    messenger.setMockMethodCallHandler(phone, (call) async => throw PlatformException(code: 'device'));
    expect(await const Phone().name(), 'Téléphone');
  });

  test('le lecteur distingue une carte d’un objet au numéro changeant', () async {
    messenger.setMockStreamHandler(
      cards,
      MockStreamHandler.inline(
        onListen: (_, events) => events
          ..success('04A1B2C3D4E5F6')
          ..success('')
          ..endOfStream(),
      ),
    );
    final seen = await const PhoneCardReader().cards.toList();
    expect((seen.first as NumberSeen).number, '04A1B2C3D4E5F6');
    expect(seen.last, isA<ForeignSeen>());
    for (final (answer, state) in [
      ('ready', ReaderState.ready),
      ('off', ReaderState.off),
      ('autre', ReaderState.missing),
      (null, ReaderState.missing),
    ]) {
      messenger.setMockMethodCallHandler(phone, (call) async => answer);
      expect(await const PhoneCardReader().state(), state);
    }
  });

  test('le temps écoulé depuis l’allumage avance, et ne vient pas de l’horloge', () async {
    final before = uptime();
    await Future<void>.delayed(const Duration(milliseconds: 30));
    final after = uptime();
    expect(after - before, greaterThanOrEqualTo(const Duration(milliseconds: 25)));
    expect(after, lessThan(const Duration(days: 3650)), reason: 'une date donnerait plus de cinquante ans');
  });

  test('chaque réponse a son rythme ; le son se coupe à part', () async {
    final asked = <Object?>[];
    messenger.setMockMethodCallHandler(phone, (call) async => asked.add((call.method, call.arguments)));
    const it = Phone();
    for (final signal in PhoneSignal.values) {
      await it.signal(signal, sound: true);
    }
    await it.signal(PhoneSignal.no, sound: false);
    final patterns = [for (final call in asked.cast<(String, Object?)>()) '${call.$2}'];
    expect(patterns.toSet(), hasLength(5));
    expect(patterns.last, contains('tone: null'));
  });

  test('un confort du téléphone qui manque n’arrête rien, et un doute ne bloque personne', () async {
    messenger.setMockMethodCallHandler(phone, (call) async => throw PlatformException(code: 'device'));
    const it = Phone();
    await it.signal(PhoneSignal.yes, sound: true);
    await it.keepScreenOn(enabled: true);
    await it.openSettings(PhoneSettings.lock);
    await it.dial('71 000 000');
    expect((await it.isLocked(), await it.boot()), (true, ''));
    messenger.setMockMethodCallHandler(phone, (call) async => call.method == 'bootCount' ? 41 : false);
    expect((await it.isLocked(), await it.boot()), (false, '41'));
    messenger.setMockMethodCallHandler(phone, null);
    await it.keepScreenOn(enabled: false);
  });

  test('une application publiée refuse les réglages d’essai, sauf si elle s’annonce comme un essai', () {
    JanusEnvironment built({bool simulation = false, bool screenshots = false, bool trial = false}) => JanusEnvironment(
      server: Uri.parse('https://janus.example'),
      simulation: simulation,
      screenshots: screenshots,
      trial: trial,
      release: true,
    );
    expect(built().problem, isNull);
    expect(built(simulation: true).problem, contains('JANUS_TRIAL'));
    expect(built(screenshots: true).problem, contains('JANUS_TRIAL'));
    expect(built(simulation: true, screenshots: true, trial: true).problem, isNull);
  });

  test('une application publiée n’accepte qu’une adresse chiffrée', () {
    String? problem(String server, {bool release = true}) =>
        JanusEnvironment(server: Uri.parse(server), release: release).problem;
    expect(problem('https://janus.example'), isNull);
    expect(problem('http://10.0.2.2:4280', release: false), isNull);
    for (final bad in [
      '',
      'janus.example',
      'http://janus.example',
      'ftp://janus.example',
      'https://',
      'https://moi@janus.example',
      'https://janus.example/?a=1',
    ]) {
      expect(problem(bad), isNotNull, reason: bad);
    }
    expect(problem('ftp://10.0.2.2', release: false), isNotNull);
  });

  test('seul un serveur signé par l’autorité de l’exploitant est accepté', () async {
    final folder = Directory.systemTemp.createTempSync('janus-tls');
    addTearDown(() => folder.deleteSync(recursive: true));
    Future<void> openssl(List<String> arguments) async {
      final result = await Process.run('openssl', arguments, workingDirectory: folder.path);
      expect(result.exitCode, 0, reason: '${result.stderr}');
    }

    for (final name in ['vraie', 'autre']) {
      await openssl([
        'req',
        '-x509',
        '-newkey',
        'ec',
        '-pkeyopt',
        'ec_paramgen_curve:prime256v1',
        '-nodes',
        '-keyout',
        '$name.key',
        '-out',
        '$name.pem',
        '-days',
        '2',
        '-subj',
        '/CN=Autorite $name',
        '-addext',
        'basicConstraints=critical,CA:TRUE',
      ]);
    }
    File('${folder.path}/ext').writeAsStringSync('subjectAltName=DNS:localhost');
    await openssl([
      'req',
      '-newkey',
      'ec',
      '-pkeyopt',
      'ec_paramgen_curve:prime256v1',
      '-nodes',
      '-keyout',
      'srv.key',
      '-out',
      'srv.csr',
      '-subj',
      '/CN=localhost',
    ]);
    await openssl([
      'x509',
      '-req',
      '-in',
      'srv.csr',
      '-CA',
      'vraie.pem',
      '-CAkey',
      'vraie.key',
      '-CAcreateserial',
      '-out',
      'srv.pem',
      '-days',
      '2',
      '-extfile',
      'ext',
    ]);

    await HttpOverrides.runWithHttpOverrides(() async {
      final server = await HttpServer.bindSecure(
        'localhost',
        0,
        SecurityContext()
          ..useCertificateChain('${folder.path}/srv.pem')
          ..usePrivateKey('${folder.path}/srv.key'),
      );
      server.listen((request) => request.response.close());
      addTearDown(() => server.close(force: true));
      final address = Uri.parse('https://localhost:${server.port}/');
      String authority(String name) => base64.encode(File('${folder.path}/$name.pem').readAsBytesSync());

      expect((await newServerClient(authority: authority('vraie')).get(address)).statusCode, 200);
      await expectLater(
        newServerClient(authority: authority('autre')).get(address),
        throwsA(isA<HandshakeException>()),
      );
      await expectLater(newServerClient().get(address), throwsA(isA<HandshakeException>()));
    }, _RealHttp());
  });
}

/// Les tests de Flutter bloquent le réseau par défaut ; celui-ci parle à un serveur de cette machine.
class _RealHttp extends HttpOverrides {}
