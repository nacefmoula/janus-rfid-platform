import 'dart:math';
import 'dart:typed_data';

import 'package:janus_core/janus_core.dart';
import 'package:pointycastle/export.dart';

/// Clé P-256 en mémoire, à la place du coffre matériel. Pour les tests seulement : elle est lisible par le programme.
class SoftwareKey implements DeviceKey {
  SoftwareKey() : _random = _seeded();

  final SecureRandom _random;
  AsymmetricKeyPair<ECPublicKey, ECPrivateKey>? _pair;

  /// Nombre de clés créées puis détruites.
  int destroyed = 0;

  static SecureRandom _seeded() {
    final random = Random.secure();
    return FortunaRandom()..seed(KeyParameter(Uint8List.fromList(List.generate(32, (_) => random.nextInt(256)))));
  }

  AsymmetricKeyPair<ECPublicKey, ECPrivateKey> get _current {
    if (_pair case final pair?) {
      return pair;
    }
    final generator = ECKeyGenerator()
      ..init(ParametersWithRandom(ECKeyGeneratorParameters(ECCurve_secp256r1()), _random));
    final pair = generator.generateKeyPair();
    return _pair = AsymmetricKeyPair(pair.publicKey, pair.privateKey);
  }

  @override
  Future<PublicPoint> publicPoint() async {
    final q = _current.publicKey.Q!;
    return PublicPoint(_bytes(q.x!.toBigInteger()!), _bytes(q.y!.toBigInteger()!));
  }

  @override
  Future<Uint8List> sign(Uint8List message) async {
    final signer = ECDSASigner(SHA256Digest())
      ..init(true, ParametersWithRandom(PrivateKeyParameter<ECPrivateKey>(_current.privateKey), _random));
    final signature = signer.generateSignature(message) as ECSignature;
    return Uint8List.fromList([..._bytes(signature.r), ..._bytes(signature.s)]);
  }

  @override
  Future<void> destroy() async {
    if (_pair != null) {
      destroyed++;
    }
    _pair = null;
  }

  /// Vérifie une signature de cette clé.
  bool verify(Uint8List message, Uint8List signature) {
    final verifier = ECDSASigner(SHA256Digest())..init(false, PublicKeyParameter<ECPublicKey>(_current.publicKey));
    return verifier.verifySignature(
      message,
      ECSignature(_number(signature.sublist(0, 32)), _number(signature.sublist(32))),
    );
  }

  static Uint8List _bytes(BigInt value) =>
      Uint8List.fromList([for (var i = 31; i >= 0; i--) ((value >> (8 * i)) & BigInt.from(0xff)).toInt()]);

  static BigInt _number(Uint8List bytes) => bytes.fold(BigInt.zero, (sum, byte) => (sum << 8) | BigInt.from(byte));
}
