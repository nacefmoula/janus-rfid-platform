import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';

import 'vault.dart';

const MethodChannel _crypto = MethodChannel('janus/crypto');
const MethodChannel _phone = MethodChannel('janus/phone');

/// Clé du téléphone, dans l'Android Keystore.
class HardwareDeviceKey implements DeviceKey {
  PublicPoint? _known;

  @override
  Future<PublicPoint> publicPoint() async {
    if (_known case final known?) {
      return known;
    }
    final bytes = await _answer<Uint8List>(_crypto, 'publicPoint');
    return _known = PublicPoint(bytes.sublist(0, 32), bytes.sublist(32));
  }

  @override
  Future<Uint8List> sign(Uint8List message) => _answer(_crypto, 'sign', message);

  @override
  Future<void> destroy() async {
    _known = null;
    await _ask<void>(_crypto, 'destroyKey');
  }
}

/// Coffre de l'application, dont la clé est enveloppée par l'Android Keystore.
class HardwareVault implements Vault {
  const HardwareVault();

  @override
  Future<Uint8List> seal(Uint8List data, String context) =>
      _answer(_crypto, 'seal', {'data': data, 'context': Uint8List.fromList(context.codeUnits)});

  @override
  Future<Uint8List?> open(Uint8List sealed, String context) =>
      _ask(_crypto, 'open', {'data': sealed, 'context': Uint8List.fromList(context.codeUnits)});
}

/// Réglages du téléphone utiles aux applications.
class Phone {
  const Phone();

  /// Constructeur et modèle, montrés à la personne dans la liste de ses appareils.
  Future<String> name() async {
    try {
      return await _answer(_phone, 'name');
    } on PhoneFailure {
      return 'Téléphone';
    }
  }

  /// Empêche les captures d'écran et l'aperçu dans la liste des applications récentes.
  Future<void> protectScreen({required bool enabled}) => _phone.invokeMethod('protectScreen', enabled);
}

Future<T> _answer<T>(MethodChannel channel, String method, [Object? arguments]) async =>
    await _ask<T>(channel, method, arguments) ?? (throw PhoneFailure(method));

Future<T?> _ask<T>(MethodChannel channel, String method, [Object? arguments]) async {
  try {
    return await channel.invokeMethod<T>(method, arguments);
  } on PlatformException catch (error) {
    throw PhoneFailure('$method ${error.message}');
  }
}
