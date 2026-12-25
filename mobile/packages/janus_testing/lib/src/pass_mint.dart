import 'dart:convert';

import 'package:janus_core/janus_core.dart';

import 'software_key.dart';

/// Délivre des titres d'essai, comme le serveur : signés par sa clé, écrits pour celle d'un téléphone.
class PassMint {
  final SoftwareKey server = SoftwareKey();

  /// Ce que le serveur donne au contrôleur pour vérifier ces titres.
  Future<Map<String, Object?>> material({List<String> blocked = const []}) async => {
    'issuedAt': '2026-12-23T09:10:00Z',
    'organizationCode': 'DEMO',
    'keys': [await pointOf(server)],
    'blocked': blocked,
    'holidays': <String>[],
    'serviceDayEnd': 180,
  };

  /// Titre valable du 22 au 28 décembre 2026. Sans [phone], une feuille imprimée.
  Future<String> ticket({
    SoftwareKey? phone,
    String name = 'أميرة ط.',
    String perimeter = '*',
    String credential = 'AAAAAAAAAAAAAAAA',
    int passId = 42,
  }) async {
    final device = phone == null ? '' : await pointOf(phone);
    final kind = phone == null ? 'P' : 'M';
    final text = 'JP1|DEMO|$credential|$passId|$kind|U|A|20261222|20261228|1798362000|$name|2004|$perimeter|$device';
    return '$text|${base64UrlOf(await server.sign(utf8.encode(text)))}';
  }

  static Future<String> pointOf(SoftwareKey key) async {
    final point = await key.publicPoint();
    return base64UrlOf([...point.x, ...point.y]);
  }
}
