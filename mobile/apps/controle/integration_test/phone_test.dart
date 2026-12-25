import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:janus_controle/main.dart' as app;
import 'package:janus_device/janus_device.dart';
import 'package:material_ui/material_ui.dart';
import 'package:sqflite/sqflite.dart' show databaseFactory;

/// Sur un téléphone ou un émulateur, avec le vrai coffre d'Android et la vraie pile Janus :
/// `flutter test integration_test --dart-define-from-file=../../env.essai.json`.
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  group('le coffre du téléphone', () {
    const vault = HardwareVault();

    test('un contenu ne s’ouvre qu’intact et à sa place', () async {
      final text = Uint8List.fromList('carte 04A1B2C3D4E5F6'.codeUnits);
      final sealed = await vault.seal(text, 'document/session');
      expect(await vault.open(sealed, 'document/session'), text);
      expect(await vault.open(sealed, 'document/autre'), isNull);
      expect(await vault.open(Uint8List.fromList(sealed)..[sealed.length - 1] ^= 1, 'document/session'), isNull);
      expect(
        await vault.seal(text, 'document/session'),
        isNot(sealed),
        reason: 'le même texte ne se scelle jamais pareil',
      );
    });

    test('une signature du téléphone se vérifie, et rien qui lui ressemble', () async {
      final key = HardwareDeviceKey();
      final point = await key.publicPoint();
      final message = Uint8List.fromList('JP1|titre'.codeUnits);
      final signature = await key.sign(message);
      Future<bool> verify(Uint8List text) => const PhoneVerifier().verify(
        point: Uint8List.fromList([...point.x, ...point.y]),
        message: text,
        signature: signature,
      );
      expect(await verify(message), isTrue);
      expect(await verify(Uint8List.fromList('JP1|autre'.codeUnits)), isFalse);
    });

    test('la clé signe, puis disparaît pour toujours', () async {
      final key = HardwareDeviceKey();
      final point = await key.publicPoint();
      expect((point.x.length, point.y.length), (32, 32));
      expect(await key.sign(Uint8List.fromList([1, 2, 3])), hasLength(64));
      await key.destroy();
      expect((await key.publicPoint()).x, isNot(point.x));
    });

    test('rien ne se lit dans la mémoire du téléphone sans le coffre', () async {
      final path = '${await databaseFactory.getDatabasesPath()}/essai.db';
      final store = await SealedStore.open(vault: vault, factory: databaseFactory, path: path);
      await store.write('session', 'jeton-tres-secret');
      expect(await store.read('session'), 'jeton-tres-secret');
      for (final file in [File(path), File('$path-wal')].where((file) => file.existsSync())) {
        expect(String.fromCharCodes(await file.readAsBytes()), isNot(contains('jeton-tres-secret')));
      }
      await store.close();
      await databaseFactory.deleteDatabase(path);
    });

    test('la clé du coffre changée, rien de ce qui a été scellé ne s’ouvre plus', () async {
      final path = '${await databaseFactory.getDatabasesPath()}/depart.db';
      final store = await SealedStore.open(vault: vault, factory: databaseFactory, path: path);
      await store.write('session', 'jeton');
      await store.write('language', 'ar');
      final sealed = await vault.seal(Uint8List.fromList([1]), 'essai');
      await store.clear(keep: {'language'});
      expect(await vault.open(sealed, 'essai'), isNull);
      expect(await store.read('session'), isNull);
      expect(await store.read('language'), 'ar');
      await store.close();
      await databaseFactory.deleteDatabase(path);
    });

    test('un téléphone sans lecteur le dit', () async {
      expect(await const PhoneCardReader().state(), ReaderState.missing);
    });

    test('le téléphone donne son temps d’allumage, son verrou, et répond aux signaux', () async {
      const phone = Phone();
      final before = uptime();
      await Future<void>.delayed(const Duration(milliseconds: 50));
      expect(uptime() - before, greaterThanOrEqualTo(const Duration(milliseconds: 40)));
      expect(int.parse(await phone.boot()), greaterThan(0));
      expect(await phone.isLocked(), isTrue, reason: 'scripts/ci/phone-tests.sh pose un code');
      for (final signal in PhoneSignal.values) {
        await phone.signal(signal, sound: true);
      }
      await phone.networkBack.first.timeout(const Duration(seconds: 20));
    });
  });

  testWidgets('une journée de contrôle, de la connexion à la déconnexion, contre le vrai serveur', (tester) async {
    await app.main();
    await tester.touch(find.text('Sami Ouni'));
    await tester.waitFor(find.text('Commencer le service'));
    await tester.touch(find.text('4'));
    await tester.touch(find.textContaining('Bab Saadoun'));
    await tester.waitFor(find.text('Approchez une carte'));

    // Les cartes de démonstration du serveur prennent la place du lecteur ; la réponse, elle, vient des vraies règles.
    await tester.touch(find.textContaining('Abonnement en cours'));
    await tester.waitFor(find.textContaining(RegExp(r'^(En règle|Pas en règle)$')));

    // L'application est rouverte comme après un arrêt : la session et le lieu ont été gardés par le coffre.
    await tester.pumpWidget(const SizedBox());
    await app.main();
    await tester.waitFor(find.text('Approchez une carte'));
    expect(find.byKey(const Key('login')), findsNothing);
  });
}

extension on WidgetTester {
  /// Attend sur le vrai temps : le serveur et les animations ne sont pas simulés ici.
  Future<void> waitFor(Finder finder) async {
    final watch = Stopwatch()..start();
    while (finder.evaluate().isEmpty) {
      if (watch.elapsed > const Duration(seconds: 40)) {
        fail('Jamais vu : ${finder.describeMatch(Plurality.one)}\n${_visible()}');
      }
      await pump(const Duration(milliseconds: 100));
    }
  }

  Future<void> touch(Finder finder) async {
    await waitFor(finder);
    await ensureVisible(finder.first);
    await pump(const Duration(milliseconds: 400));
    await tap(finder.first);
    await pump(const Duration(milliseconds: 400));
  }

  String _visible() =>
      'Textes : ${find.byType(Text).evaluate().map((e) => (e.widget as Text).data).nonNulls.join(' | ')}';
}
