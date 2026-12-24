import 'dart:io';

import 'package:janus_core/janus_core.dart';
import 'package:janus_device/src/sealed_store.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart';

import 'paper_vault.dart';

/// Écrit des envois sans s'arrêter, et annonce chacun **après** sa confirmation. Le test tue ce programme à un moment quelconque.
Future<void> main(List<String> arguments) async {
  sqfliteFfiInit();
  final store = await SealedStore.open(
    vault: const PaperVault(),
    factory: databaseFactoryFfiNoIsolate,
    path: arguments[0],
  );
  final start = (await store.all()).length;
  for (var i = start; ; i++) {
    final item = OutboxItem(
      id: 'n$i',
      owner: 'sami',
      kind: 'check',
      path: '/x',
      body: {'n': i},
      occurredAt: DateTime.utc(2026, 12, 23),
    );
    await store.add(item);
    if (i.isEven) {
      await store.write('place', '{"n":$i}');
    }
    stdout.writeln(i);
    await stdout.flush();
  }
}
