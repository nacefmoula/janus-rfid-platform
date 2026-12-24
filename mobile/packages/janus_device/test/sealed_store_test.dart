import 'dart:convert';
import 'dart:io';
import 'dart:math';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart';

import 'support/paper_vault.dart';

void main() {
  late Directory folder;
  late String path;

  Future<SealedStore> open([Vault vault = const PaperVault()]) =>
      SealedStore.open(vault: vault, factory: databaseFactoryFfiNoIsolate, path: path);

  setUp(() {
    sqfliteFfiInit();
    PaperVault.key = 0;
    folder = Directory.systemTemp.createTempSync('janus');
    path = '${folder.path}/janus.db';
  });
  tearDown(() => folder.deleteSync(recursive: true));

  OutboxItem item(String id) => OutboxItem(
    id: id,
    owner: 'sami',
    kind: 'check',
    path: '/x',
    body: {'cardUid': '04A1B2'},
    occurredAt: DateTime.utc(2026, 12, 23, 9),
  );

  test('un document survit à la fermeture, se remplace et s’efface', () async {
    var store = await open();
    await store.write('session', 'un');
    await store.write('session', 'deux');
    await store.write('last-login', 'sami');
    await store.close();
    store = await open();
    expect((await store.read('session'), await store.read('absent')), ('deux', null));
    await store.clear(keep: {'last-login'});
    expect((await store.read('session'), await store.read('last-login')), (null, 'sami'));
    await store.clear();
    expect(await store.read('last-login'), isNull);
    await store.close();
  });

  test('quand la personne s’en va, rien de ce qu’elle a fait ne se relit, même dans les restes du disque', () async {
    var store = await open();
    await store.write('session', 'secret');
    await store.write('language', 'ar');
    await store.add(item('fini'));
    await store.replace(OutboxItem.read(Json.from({...item('fini').toJson(), 'state': 'sent'})));
    await store.close();
    final before = File(path).readAsBytesSync();
    store = await open();
    await store.clear(keep: {'language', 'absent'});
    expect((await store.read('session'), await store.read('language')), (null, 'ar'));
    expect(await store.all(), isEmpty);
    expect(File('$path-wal').existsSync() ? File('$path-wal').lengthSync() : 0, 0);
    await store.close();

    // Quelqu'un remet l'ancien fichier : la clé a changé.
    File(path).writeAsBytesSync(before);
    store = await open();
    expect(await store.read('session'), isNull);
    expect(await store.all(), isEmpty);
    await store.close();
  });

  test('ce qui attend encore survit au départ de la personne', () async {
    final store = await open();
    await store.write('session', 'secret');
    await store.add(item('attend'));
    await store.clear();
    expect([for (final item in await store.all()) item.id], ['attend']);
    expect(await store.read('session'), isNull);
    await store.close();
  });

  test('la file garde l’ordre, les remplacements et les effacements', () async {
    var store = await open();
    for (final id in ['c', 'a', 'b']) {
      await store.add(item(id));
    }
    await expectLater(store.add(item('a')), throwsA(isA<PhoneFailure>()), reason: 'une clé ne sert qu’une fois');
    await store.remove(['a']);
    await store.close();
    store = await open();
    final items = await store.all();
    expect([for (final item in items) item.id], ['c', 'b']);
    expect((items.first.body['cardUid'], items.first.occurredAt), ('04A1B2', DateTime.utc(2026, 12, 23, 9)));
    await store.close();
  });

  test('un contenu abîmé ou échangé est ignoré, sans bloquer les autres', () async {
    final store = await open();
    await store.write('session', 'secret');
    await store.write('place', '{}');
    await store.add(item('a'));
    await store.add(item('b'));
    await store.add(item('c'));
    final raw = await databaseFactoryFfiNoIsolate.openDatabase(path);
    // Quelqu'un copie un document à la place d'un autre, et abîme un envoi.
    await raw.execute(
      "UPDATE documents SET sealed = (SELECT sealed FROM documents WHERE name = 'place') WHERE name = 'session'",
    );
    await raw.execute("UPDATE outbox SET sealed = x'0102' WHERE id = 'a'");
    await raw.execute("UPDATE outbox SET sealed = (SELECT sealed FROM outbox WHERE id = 'c') WHERE id = 'b'");
    expect(await store.read('session'), isNull);
    expect([for (final item in await store.all()) item.id], ['c']);
    await raw.close();
    await store.close();
  });

  test('le fichier ne montre ni la carte ni la personne', () async {
    // Le vrai coffre chiffre ; ici, on vérifie que rien n'est écrit à côté du contenu scellé.
    final store = await open(const _BlindVault());
    await store.write('session', 'jm_jeton sami.gharbi');
    await store.add(item('a'));
    await store.close();
    final bytes = latin1.decode([for (final file in folder.listSync().whereType<File>()) ...file.readAsBytesSync()]);
    for (final secret in ['jm_jeton', 'sami', '04A1B2']) {
      expect(bytes, isNot(contains(secret)));
    }
  });

  test('un coffre en panne est un échec du téléphone, pas une perte', () async {
    final store = await open();
    await store.add(item('a'));
    await store.close();
    final broken = await open(const _BrokenVault());
    await expectLater(broken.all(), throwsA(isA<PhoneFailure>()));
    await expectLater(broken.write('x', 'y'), throwsA(isA<PhoneFailure>()));
    await broken.close();
    final again = await open();
    expect(await again.all(), hasLength(1));
    await again.close();
  });

  test('tuée n’importe quand, l’application garde tout ce qu’elle a confirmé', () async {
    // Un vrai programme, un vrai fichier, et `kill -9` à un moment tiré au hasard.
    final random = Random(20261223);
    final built = await Process.run(_dart(), [
      'build',
      'cli',
      '-t',
      'test/support/crash_writer.dart',
      '-o',
      '${folder.path}/writer',
    ]);
    expect(built.exitCode, 0, reason: '${built.stderr}');
    var confirmed = -1;
    for (var round = 0; round < 12; round++) {
      final process = await Process.start('${folder.path}/writer/bundle/bin/crash_writer', [path]);
      final errors = process.stderr.transform(utf8.decoder).join();
      final lines = process.stdout.transform(utf8.decoder).transform(const LineSplitter());
      final last = lines.fold<int>(confirmed, (_, line) => int.parse(line));
      await Future<void>.delayed(Duration(milliseconds: 120 + random.nextInt(700)));
      process.kill(ProcessSignal.sigkill);
      await process.exitCode;
      confirmed = await last;
      expect(await errors, isEmpty);

      final store = await open();
      final ids = [for (final item in await store.all()) item.id];
      expect(
        ids.length,
        inInclusiveRange(confirmed + 1, confirmed + 2),
        reason: 'au plus un envoi écrit sans avoir été annoncé',
      );
      expect(ids, [for (var i = 0; i < ids.length; i++) 'n$i'], reason: 'ni trou, ni doublon, ni désordre');
      confirmed = ids.length - 1;
      await store.close();
    }
    expect(confirmed, greaterThan(50));
  }, timeout: const Timeout(Duration(minutes: 3)));
}

String _dart() {
  final flutter = Platform.environment['FLUTTER_ROOT'];
  return flutter == null ? 'dart' : '$flutter/bin/dart';
}

class _BlindVault implements Vault {
  const _BlindVault();

  @override
  Future<Uint8List> seal(Uint8List data, String context) async =>
      Uint8List.fromList([for (final byte in data) byte ^ 0x5a]);

  @override
  Future<Uint8List?> open(Uint8List sealed, String context) => seal(sealed, context);

  @override
  Future<void> renew() async {}
}

class _BrokenVault implements Vault {
  const _BrokenVault();

  @override
  Future<Uint8List> seal(Uint8List data, String context) => throw const PhoneFailure('seal');

  @override
  Future<Uint8List?> open(Uint8List sealed, String context) => throw const PhoneFailure('open');

  @override
  Future<void> renew() => throw const PhoneFailure('renew');
}
