import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';

import 'vault.dart';

const MethodChannel _crypto = MethodChannel('janus/crypto');
const MethodChannel _phone = MethodChannel('janus/phone');
const EventChannel _network = EventChannel('janus/network');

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

/// Vérification des signatures par Android : plus rapide qu'en Dart, et sans bibliothèque de chiffrement dans l'application.
class PhoneVerifier implements SignatureVerifier {
  const PhoneVerifier();

  @override
  Future<bool> verify({required Uint8List point, required Uint8List message, required Uint8List signature}) =>
      _answer(_crypto, 'verify', {'point': point, 'message': message, 'signature': signature});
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

  @override
  Future<void> renew() => _ask<void>(_crypto, 'renewVault');
}

/// Pages de réglages d'Android que les applications savent ouvrir.
enum PhoneSettings { reader, lock, notifications, application }

/// Réponse que l'on sent et que l'on entend. Chaque réponse a son rythme : une, deux longues, trois courtes.
enum PhoneSignal {
  yes([80], 'yes'),
  proof([80, 80, 80, 80, 300], 'yes'),
  no([250, 120, 250], 'no'),
  check([60, 90, 60, 90, 60], null);

  const PhoneSignal(this.pattern, this.tone);

  /// Durées en millisecondes : vibration, silence, vibration…
  final List<int> pattern;
  final String? tone;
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

  /// Garde l'écran allumé. Un oubli serait sans conséquence : Android l'éteint quand l'application n'est plus devant.
  Future<void> keepScreenOn({required bool enabled}) => _quietly('keepScreenOn', enabled);

  /// Fait sentir, et entendre si [sound], une réponse.
  Future<void> signal(PhoneSignal signal, {required bool sound}) =>
      _quietly('signal', {'pattern': signal.pattern, 'tone': sound ? signal.tone : null});

  /// Le téléphone demande un code, un schéma ou une empreinte pour s'ouvrir. Vrai en cas de doute : un téléphone qui ne répond pas ne
  /// doit pas empêcher un contrôle.
  Future<bool> isLocked() async {
    try {
      return await _ask<bool>(_phone, 'isLocked') ?? true;
    } on PhoneFailure {
      return true;
    }
  }

  /// Écran allumé et lumineux, le temps de montrer un code à scanner.
  Future<void> showCode({required bool enabled}) => _quietly('showCode', enabled);

  Future<void> openSettings(PhoneSettings page) => _quietly('openSettings', page.name);

  /// Ouvre le clavier d'appel avec le numéro. La personne appelle elle-même.
  Future<void> dial(String number) => _quietly('dial', number);

  /// Allumages du téléphone depuis sa mise en service ; vide s'il ne le dit pas.
  Future<String> boot() async {
    try {
      final count = await _ask<int>(_phone, 'bootCount') ?? 0;
      return count > 0 ? '$count' : '';
    } on PhoneFailure {
      return '';
    }
  }

  /// Un réseau est revenu.
  Stream<void> get networkBack => _network.receiveBroadcastStream();

  /// Un confort du téléphone qui manque ne doit rien interrompre.
  Future<void> _quietly(String method, Object? arguments) async {
    try {
      await _phone.invokeMethod<void>(method, arguments);
    } on PlatformException {
      return;
    } on MissingPluginException {
      return;
    }
  }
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
