import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'package:crypto/crypto.dart';

import '../foundation/server_clock.dart';
import 'device_key.dart';

/// Base64url sans remplissage, comme l'écrit un JWT.
String base64UrlOf(List<int> bytes) => base64Url.encode(bytes).replaceAll('=', '');

/// Preuve qu'une demande vient de ce téléphone (DPoP, RFC 9449) : méthode, adresse, heure, identifiant unique et empreinte du jeton,
/// signés par sa clé. Une preuve ne sert qu'une fois.
class ProofSigner {
  ProofSigner(this._key, this._clock, {Random? random}) : _random = random ?? Random.secure();

  final DeviceKey _key;
  final ServerClock _clock;
  final Random _random;

  Future<String> sign({required String method, required Uri uri, String? token}) async {
    final point = await _key.publicPoint();
    final header = {
      'typ': 'dpop+jwt',
      'alg': 'ES256',
      'jwk': {'kty': 'EC', 'crv': 'P-256', 'x': base64UrlOf(point.x), 'y': base64UrlOf(point.y)},
    };
    final claims = {
      'jti': base64UrlOf(List.generate(16, (_) => _random.nextInt(256))),
      'htm': method,
      'htu': uri.replace(query: '', fragment: '').toString().replaceAll(RegExp(r'[?#]+$'), ''),
      'iat': _clock.now().millisecondsSinceEpoch ~/ 1000,
      if (token != null) 'ath': base64UrlOf(sha256.convert(ascii.encode(token)).bytes),
    };
    final text = '${base64UrlOf(utf8.encode(jsonEncode(header)))}.${base64UrlOf(utf8.encode(jsonEncode(claims)))}';
    final signature = await _key.sign(Uint8List.fromList(ascii.encode(text)));
    return '$text.${base64UrlOf(signature)}';
  }
}
