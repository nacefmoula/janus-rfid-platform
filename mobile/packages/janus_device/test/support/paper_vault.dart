import 'dart:convert';
import 'dart:typed_data';

import 'package:janus_device/src/vault.dart';

/// Coffre d'essai : il ne chiffre pas, mais il refuse un contenu déplacé ou abîmé, comme le vrai.
class PaperVault implements Vault {
  const PaperVault();

  @override
  Future<Uint8List> seal(Uint8List data, String context) async =>
      utf8.encode(jsonEncode({'context': context, 'data': base64.encode(data), 'sum': _sum(data)}));

  @override
  Future<Uint8List?> open(Uint8List sealed, String context) async {
    try {
      final box = jsonDecode(utf8.decode(sealed)) as Map<String, Object?>;
      final data = base64.decode(box['data']! as String);
      return box['context'] == context && box['sum'] == _sum(data) ? data : null;
    } on FormatException {
      return null;
    }
  }

  static int _sum(Uint8List data) => data.fold(7, (sum, byte) => (sum * 31 + byte) & 0x3fffffff);
}
