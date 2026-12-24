/// Lecture d'un code QR de Janus par l'appareil photo.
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

  final String login;
  final String password;
}

/// Ce que l'appareil photo a donné.
sealed class ScanResult {
  const ScanResult();
}

final class Scanned extends ScanResult {
  const Scanned(this.access);

  final AccessCode access;
}

/// La personne est revenue sans rien lire.
final class ScanCancelled extends ScanResult {
  const ScanCancelled();
}

/// L'appareil photo n'est pas permis, ou il n'y en a pas.
final class ScanUnavailable extends ScanResult {
  const ScanUnavailable({this.refused = false});

  /// La personne, ou un réglage d'Android, refuse l'appareil photo : les réglages peuvent le rendre.
  final bool refused;
}

/// Textes de l'écran natif, dans la langue de l'application.
typedef ScannerTexts = ({String title, String hint, String wrong, String close});

abstract interface class AccessScanner {
  Future<ScanResult> scan(ScannerTexts texts);
}

/// Appareil photo du téléphone. L'image est lue sur place, puis oubliée.
class CameraAccessScanner implements AccessScanner {
  const CameraAccessScanner();

  static const MethodChannel _channel = MethodChannel('janus/scanner');

  @override
  Future<ScanResult> scan(ScannerTexts texts) async {
    try {
      final text = await _channel.invokeMethod<String>('scan', {
        'prefix': AccessCode.prefix,
        'title': texts.title,
        'hint': texts.hint,
        'wrong': texts.wrong,
        'close': texts.close,
      });
      if (text == null) {
        return const ScanCancelled();
      }
      final access = AccessCode.parse(text);
      return access == null ? const ScanCancelled() : Scanned(access);
    } on PlatformException catch (error) {
      return ScanUnavailable(refused: error.message == 'refused');
    } on MissingPluginException {
      return const ScanUnavailable();
    }
  }
}
