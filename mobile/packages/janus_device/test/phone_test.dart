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

  test('une application publiée n’accepte qu’une adresse chiffrée', () {
    String? problem(String server, {bool release = true}) =>
        JanusEnvironment(server: Uri.parse(server), release: release).problem;
    expect(problem('https://janus.tn'), isNull);
    expect(problem('http://10.0.2.2:4280', release: false), isNull);
    for (final bad in [
      '',
      'janus.tn',
      'http://janus.tn',
      'ftp://janus.tn',
      'https://',
      'https://moi@janus.tn',
      'https://janus.tn/?a=1',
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
