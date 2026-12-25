import 'dart:convert';
import 'dart:typed_data';

import '../foundation/json.dart';
import '../security/device_key.dart';
import '../security/proof_signer.dart';

/// Titre signé par le serveur, tel que le porte un code QR (ADR-017 §2.1).
final class PassTicket {
  const PassTicket._({
    required this.organization,
    required this.credential,
    required this.passId,
    required this.paper,
    required this.nature,
    required this.everyDay,
    required this.firstDay,
    required this.lastDay,
    required this.expiresAt,
    required this.displayName,
    required this.birthYear,
    required this.perimeter,
    required this.deviceKey,
    required this.signedText,
    required this.signature,
  });

  /// Lit les quinze champs d'un titre, sans vérifier sa signature ; null pour tout autre texte.
  static PassTicket? read(List<String> fields) {
    if (fields.length != fieldCount || fields[0] != version) {
      return null;
    }
    final passId = _number(fields[3], 18);
    final paper = const {'M': false, 'P': true}[fields[4]];
    final nature = const {'C': 'CIVIL', 'S': 'SCHOOL', 'U': 'UNIVERSITY', 'F': 'FREE'}[fields[5]];
    final everyDay = const {'A': true, 'H': false}[fields[6]];
    final (first, last) = (_day(fields[7]), _day(fields[8]));
    final expiresAt = instantOf(fields[9]);
    final name = fields[10];
    final birthYear = _number(fields[11], 9);
    if (!_organization.hasMatch(fields[1]) ||
        fields[2].length != _credentialLength ||
        passId == null ||
        paper == null ||
        nature == null ||
        everyDay == null ||
        first == null ||
        last == null ||
        expiresAt == null ||
        name.isEmpty ||
        name.length > _nameLength ||
        birthYear == null ||
        !_perimeter.hasMatch(fields[12]) ||
        fields[12].length > _perimeterLength ||
        fields[13].length != (paper ? 0 : _keyLength)) {
      return null;
    }
    return PassTicket._(
      organization: fields[1],
      credential: fields[2],
      passId: passId,
      paper: paper,
      nature: nature,
      everyDay: everyDay,
      firstDay: first,
      lastDay: last,
      expiresAt: expiresAt,
      displayName: name,
      birthYear: birthYear,
      perimeter: fields[12],
      deviceKey: fields[13],
      signedText: fields.take(fieldCount - 1).join(separator),
      signature: fields.last,
    );
  }

  static const String version = 'JP1';

  /// Début de tout code de titre : l'appareil photo ne rend rien d'autre.
  static const String prefix = '$version$separator';
  static const String separator = '|';
  static const int fieldCount = 15;
  static const int maxLength = 900;
  static const int _credentialLength = 16;
  static const int _nameLength = 24;
  static const int _perimeterLength = 160;
  static const int _keyLength = 86;

  static final RegExp _organization = RegExp(r'^[A-Z0-9][A-Z0-9-]{1,63}$');
  static final RegExp _digits = RegExp(r'^[0-9]+$');
  static const String _code = '[A-Z0-9][A-Z0-9-]*';
  static final RegExp _perimeter = RegExp('^(\\*|$_code:$_code(,$_code)*(;$_code:$_code(,$_code)*)*)\$');

  final String organization;

  /// Support du titre : c'est lui qu'on bloque.
  final String credential;
  final int passId;

  /// Imprimé : son code ne change pas, la photo protège.
  final bool paper;
  final String nature;

  /// Faux pour un abonnement des dimanches et jours fériés.
  final bool everyDay;
  final Day firstDay;
  final Day lastDay;
  final DateTime expiresAt;
  final String displayName;
  final int birthYear;
  final String perimeter;
  final String deviceKey;
  final String signedText;
  final String signature;

  /// Le titre couvre-t-il cette ligne et cet arrêt ?
  bool covers(String line, String section) =>
      perimeter == '*' ||
      perimeter.split(';').any((part) {
        final at = part.indexOf(':');
        return part.substring(0, at) == line && part.substring(at + 1).split(',').contains(section);
      });

  static int? _number(String text, int maxDigits) =>
      text.length <= maxDigits && _digits.hasMatch(text) ? int.parse(text) : null;

  static Day? _day(String text) =>
      text.length == 8 ? Day.tryParse('${text.substring(0, 4)}-${text.substring(4, 6)}-${text.substring(6)}') : null;

  /// Instant écrit en secondes depuis 1970.
  static DateTime? instantOf(String text) {
    final seconds = _number(text, 10);
    return seconds == null ? null : DateTime.fromMillisecondsSinceEpoch(seconds * 1000, isUtc: true);
  }
}

/// Code montré par un téléphone : le titre, l'heure, et la signature des deux par la clé du téléphone.
///
/// Il change toutes les quinze secondes : une capture d'écran ne vaut plus rien moins d'une minute après.
Future<String> presentPass(String signedTicket, DateTime at, DeviceKey key) async {
  final text = '$signedTicket${PassTicket.separator}${at.millisecondsSinceEpoch ~/ 1000}';
  final signature = await key.sign(Uint8List.fromList(utf8.encode(text)));
  return '$text${PassTicket.separator}${base64UrlOf(signature)}';
}

/// Le téléphone redessine son code à ce rythme.
const Duration passRefresh = Duration(seconds: 15);

/// Autocollant d'un bus : un numéro, ni signature ni adresse (ADR-017 §2).
final class VehicleSticker {
  const VehicleSticker({required this.organization, required this.vehicle});

  static VehicleSticker? parse(String text) {
    final fields = text.split(PassTicket.separator);
    return fields.length == 3 && fields[0] == 'JV1' && fields.skip(1).every(_shape.hasMatch)
        ? VehicleSticker(organization: fields[1], vehicle: fields[2])
        : null;
  }

  static const String prefix = 'JV1${PassTicket.separator}';
  static final RegExp _shape = RegExp(r'^[A-Z0-9][A-Z0-9-]{0,63}$');

  final String organization;
  final String vehicle;
}
