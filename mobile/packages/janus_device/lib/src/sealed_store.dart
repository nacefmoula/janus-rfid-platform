import 'dart:convert';
import 'dart:typed_data';

import 'package:janus_core/janus_core.dart';
import 'package:path/path.dart' as p;
import 'package:sqflite_common/sqlite_api.dart';

import 'vault.dart';

/// Mémoire du téléphone : documents et file d'envoi, dans une base SQLite dont chaque contenu est scellé.
///
/// Une écriture n'est confirmée qu'une fois sur le disque (`synchronous=FULL`). Un téléphone qui s'éteint au milieu garde l'état
/// d'avant ou l'état d'après, jamais un mélange. Les noms des documents ne disent rien de la personne ; leur contenu est chiffré.
class SealedStore implements DocumentStore, OutboxStore {
  SealedStore._(this._db, this._vault);

  static const int _version = 1;

  static Future<SealedStore> open({required Vault vault, required DatabaseFactory factory, String? path}) async {
    final db = await _guard(
      () async => factory.openDatabase(
        path ?? p.join(await factory.getDatabasesPath(), 'janus.db'),
        options: OpenDatabaseOptions(
          version: _version,
          onConfigure: (db) async {
            await db.rawQuery('PRAGMA journal_mode=WAL');
            await db.execute('PRAGMA synchronous=FULL');
            await db.execute('PRAGMA secure_delete=ON');
          },
          onCreate: (db, _) async {
            await db.execute('CREATE TABLE documents (name TEXT PRIMARY KEY, sealed BLOB NOT NULL) WITHOUT ROWID');
            await db.execute(
              'CREATE TABLE outbox (seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE, sealed BLOB NOT NULL)',
            );
          },
        ),
      ),
    );
    return SealedStore._(db, vault);
  }

  final Database _db;
  final Vault _vault;

  Future<void> close() => _db.close();

  // ---------------------------------------------------------------- documents

  @override
  Future<String?> read(String name) async {
    final rows = await _guard(() => _db.query('documents', columns: ['sealed'], where: 'name = ?', whereArgs: [name]));
    if (rows.isEmpty) {
      return null;
    }
    final text = await _open(rows.single['sealed'], 'document/$name');
    if (text == null) {
      await delete(name);
    }
    return text;
  }

  @override
  Future<void> write(String name, String text) async {
    final sealed = await _seal(text, 'document/$name');
    await _guard(
      () => _db.insert('documents', {'name': name, 'sealed': sealed}, conflictAlgorithm: ConflictAlgorithm.replace),
    );
  }

  @override
  Future<void> delete(String name) => _guard(() => _db.delete('documents', where: 'name = ?', whereArgs: [name]));

  /// Efface aussi les envois terminés. Si plus rien n'attend, la clé du coffre est changée : ce qui resterait dans la mémoire du
  /// téléphone après l'effacement ne se lit plus.
  @override
  Future<void> clear({Set<String> keep = const {}}) async {
    await _guard(
      () => _db.delete(
        'documents',
        where: 'name NOT IN (${List.filled(keep.length, '?').join(', ')})',
        whereArgs: [...keep],
      ),
    );
    final items = await all();
    await remove([
      for (final item in items)
        if (item.state != SendState.waiting) item.id,
    ]);
    final left = await _guard(() => _db.query('outbox', columns: ['id'], limit: 1));
    if (left.isEmpty) {
      final kept = {for (final name in keep) name: ?await read(name)};
      await _vault.renew();
      for (final MapEntry(:key, :value) in kept.entries) {
        await write(key, value);
      }
    }
    // Le journal de SQLite garde les anciennes pages jusqu'à ce qu'il soit vidé.
    await _guard(() => _db.rawQuery('PRAGMA wal_checkpoint(TRUNCATE)'));
  }

  // ---------------------------------------------------------------- file d'envoi

  @override
  Future<void> add(OutboxItem item) async {
    final sealed = await _seal(jsonEncode(item.toJson()), 'outbox/${item.id}');
    await _guard(() => _db.insert('outbox', {'id': item.id, 'sealed': sealed}));
  }

  @override
  Future<void> replace(OutboxItem item) async {
    final sealed = await _seal(jsonEncode(item.toJson()), 'outbox/${item.id}');
    await _guard(() => _db.update('outbox', {'sealed': sealed}, where: 'id = ?', whereArgs: [item.id]));
  }

  @override
  Future<List<OutboxItem>> all() async {
    final rows = await _guard(() => _db.query('outbox', columns: ['id', 'sealed'], orderBy: 'seq'));
    final items = <OutboxItem>[];
    for (final row in rows) {
      final text = await _open(row['sealed'], 'outbox/${row['id']}');
      if (text == null) {
        continue;
      }
      try {
        items.add(OutboxItem.read(Json.from(jsonDecode(text))));
      } on Unreadable {
        continue;
      }
    }
    return items;
  }

  @override
  Future<void> remove(Iterable<String> ids) async {
    final list = [...ids];
    await _guard(
      () => _db.delete('outbox', where: 'id IN (${List.filled(list.length, '?').join(', ')})', whereArgs: list),
    );
  }

  // ---------------------------------------------------------------- scellement

  Future<Uint8List> _seal(String text, String context) => _vault.seal(utf8.encode(text), context);

  Future<String?> _open(Object? sealed, String context) async {
    final plain = sealed is Uint8List ? await _vault.open(sealed, context) : null;
    return plain == null ? null : utf8.decode(plain, allowMalformed: true);
  }

  static Future<T> _guard<T>(Future<T> Function() work) async {
    try {
      return await work();
    } on DatabaseException catch (error) {
      throw PhoneFailure(error.isDatabaseClosedError() ? 'closed' : 'sqlite');
    }
  }
}
