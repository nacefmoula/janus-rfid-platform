/// Lecture des codes QR de Janus par l'appareil photo : un premier accès, un titre ou l'autocollant d'un bus.
library;

import 'package:flutter/services.dart';

/// Premier accès remis au guichet : l'identifiant et le mot de passe provisoire, écrits dans un code QR.
///
/// Le code ne contient pas d'adresse : une affiche piégée ne peut pas mener l'application vers un autre serveur.
final class AccessCode {
  const AccessCode({required this.login, required this.password});

  /// Lit le texte du code ; null si ce n'est pas un accès Janus.
  static AccessCode? parse(String text) {
    if (!text.startsWith(prefix) || text.length > 400) {
      return null;
    }
    final parts = text.substring(prefix.length).split('\n');
    return parts.length == 2 && parts.every((part) => part.isNotEmpty)
        ? AccessCode(login: parts[0], password: parts[1])
        : null;
  }

  static const String prefix = 'JANUS1:';
  static const CodeShape<AccessCode> shape = (prefix: prefix, parse: parse);

  final String login;
  final String password;
}

/// Codes attendus : comment ils commencent, et comment les lire. L'appareil photo refuse tous les autres.
typedef CodeShape<T extends Object> = ({String prefix, T? Function(String text) parse});

/// Ce que l'appareil photo a donné.
sealed class ScanResult<T extends Object> {
  const ScanResult();
}

final class Scanned<T extends Object> extends ScanResult<T> {
  const Scanned(this.value);

  final T value;
}

/// La personne est revenue sans rien lire.
final class ScanCancelled<T extends Object> extends ScanResult<T> {
  const ScanCancelled();
}

/// L'appareil photo n'est pas permis, ou il n'y en a pas.
final class ScanUnavailable<T extends Object> extends ScanResult<T> {
  const ScanUnavailable({this.refused = false});

  /// La personne, ou un réglage d'Android, refuse l'appareil photo : les réglages peuvent le rendre.
  final bool refused;
}

/// Textes de l'écran natif, dans la langue de l'application.
typedef ScannerTexts = ({String title, String hint, String wrong, String close});

abstract interface class CodeScanner {
  Future<ScanResult<T>> scan<T extends Object>(CodeShape<T> shape, ScannerTexts texts);
}

/// Appareil photo du téléphone. L'image est lue sur place, puis oubliée.
class CameraScanner implements CodeScanner {
  const CameraScanner();

  static const MethodChannel _channel = MethodChannel('janus/scanner');

  @override
  Future<ScanResult<T>> scan<T extends Object>(CodeShape<T> shape, ScannerTexts texts) async {
    final String? text;
    try {
      text = await _channel.invokeMethod<String>('scan', {
        'prefix': shape.prefix,
        'title': texts.title,
        'hint': texts.hint,
        'wrong': texts.wrong,
        'close': texts.close,
      });
    } on PlatformException catch (error) {
      return ScanUnavailable(refused: error.message == 'refused');
    } on MissingPluginException {
      return const ScanUnavailable();
    }
    final value = text == null ? null : shape.parse(text);
    return value == null ? const ScanCancelled() : Scanned(value);
  }
}
