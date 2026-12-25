import 'dart:convert';
import 'dart:typed_data';

import '../foundation/json.dart';
import '../foundation/tunis_time.dart';
import '../security/signature_verifier.dart';
import 'pass_ticket.dart';

/// Réponses d'un contrôle de titre. Les codes sont ceux du serveur.
enum PassReason {
  valid('VALID'),
  unreadable('UNREADABLE'),
  otherOrganization('OTHER_ORGANIZATION'),
  forged('FORGED'),
  blocked('BLOCKED'),
  credentialExpired('CREDENTIAL_EXPIRED'),
  wrongDevice('WRONG_DEVICE'),
  stale('STALE'),
  notStarted('NOT_STARTED'),
  expired('EXPIRED'),
  dayNotCovered('DAY_NOT_COVERED'),
  placeNotCovered('PLACE_NOT_COVERED');

  const PassReason(this.code);

  final String code;

  static PassReason? of(String code) => values.where((reason) => reason.code == code).firstOrNull;
}

/// Ce dont un contrôle sans réseau a besoin. Rien de tout cela n'est secret.
final class PassMaterial {
  const PassMaterial({
    required this.issuedAt,
    required this.organization,
    required this.keys,
    required this.blocked,
    required this.holidays,
    required this.serviceDayEnd,
  });

  factory PassMaterial.read(Json json) => PassMaterial(
    issuedAt: json.instant('issuedAt'),
    organization: json.text('organizationCode'),
    keys: json.texts('keys'),
    blocked: json.texts('blocked').toSet(),
    holidays: json.texts('holidays').toSet(),
    serviceDayEnd: Duration(minutes: json.integer('serviceDayEnd')),
  );

  final DateTime issuedAt;
  final String organization;

  /// Clés publiques du serveur ; deux pendant un remplacement.
  final List<String> keys;
  final Set<String> blocked;
  final Set<String> holidays;
  final Duration serviceDayEnd;

  Day _dayOf(DateTime instant) {
    final local = tunisTime(instant).subtract(serviceDayEnd);
    return Day(local.year, local.month, local.day);
  }

  Map<String, Object?> toJson() => {
    'issuedAt': issuedAt.toIso8601String(),
    'organizationCode': organization,
    'keys': keys,
    'blocked': [...blocked],
    'holidays': [...holidays],
    'serviceDayEnd': serviceDayEnd.inMinutes,
  };
}

/// Réponse d'un contrôle. Le titre n'est donné que si sa signature est bonne : un texte fabriqué ne s'affiche jamais.
typedef PassDecision = ({PassReason reason, PassTicket? ticket});

/// Contrôle d'un titre sans réseau : la même décision que `PassInspection` du serveur, dans le même ordre. Les cas de
/// `tests/data/pass-cases.json` sont vérifiés des deux côtés.
class PassInspector {
  const PassInspector(this._verifier);

  /// Écart accepté entre l'heure du code et celle du contrôle.
  static const Duration tolerance = Duration(seconds: 45);

  final SignatureVerifier _verifier;

  Future<PassDecision> decide(
    String code,
    PassMaterial material, {
    required String line,
    required String section,
    required DateTime now,
  }) async {
    if (code.isEmpty || code.length > PassTicket.maxLength) {
      return (reason: PassReason.unreadable, ticket: null);
    }
    final fields = code.split(PassTicket.separator);
    final ticket = PassTicket.read(fields.take(PassTicket.fieldCount).toList());
    if (ticket == null) {
      return (reason: PassReason.unreadable, ticket: null);
    }
    if (ticket.organization != material.organization) {
      return (reason: PassReason.otherOrganization, ticket: null);
    }
    if (!await _signedByServer(ticket, material)) {
      return (reason: PassReason.forged, ticket: null);
    }
    if (material.blocked.contains(ticket.credential)) {
      return (reason: PassReason.blocked, ticket: ticket);
    }
    if (!now.isBefore(ticket.expiresAt)) {
      return (reason: PassReason.credentialExpired, ticket: ticket);
    }
    return (
      reason: await _devicePart(code, fields, ticket, now) ?? _rights(ticket, material, line, section, now),
      ticket: ticket,
    );
  }

  Future<bool> _signedByServer(PassTicket ticket, PassMaterial material) async {
    for (final key in material.keys) {
      if (await _signed(ticket.signedText, ticket.signature, key)) {
        return true;
      }
    }
    return false;
  }

  /// Papier : le code s'arrête à la signature du serveur. Téléphone : l'heure et sa signature suivent.
  Future<PassReason?> _devicePart(String code, List<String> fields, PassTicket ticket, DateTime now) async {
    if (ticket.paper) {
      return fields.length == PassTicket.fieldCount ? null : PassReason.wrongDevice;
    }
    final at = fields.length == PassTicket.fieldCount + 2 ? PassTicket.instantOf(fields[fields.length - 2]) : null;
    if (at == null ||
        !await _signed(code.substring(0, code.lastIndexOf(PassTicket.separator)), fields.last, ticket.deviceKey)) {
      return PassReason.wrongDevice;
    }
    return now.difference(at).abs() > tolerance ? PassReason.stale : null;
  }

  static PassReason _rights(PassTicket ticket, PassMaterial material, String line, String section, DateTime now) {
    final today = material._dayOf(now);
    if (today < ticket.firstDay) {
      return PassReason.notStarted;
    }
    if (today > ticket.lastDay) {
      return PassReason.expired;
    }
    if (!ticket.everyDay &&
        today.forDisplay.weekday != DateTime.sunday &&
        !material.holidays.contains(today.toString())) {
      return PassReason.dayNotCovered;
    }
    return ticket.covers(line, section) ? PassReason.valid : PassReason.placeNotCovered;
  }

  Future<bool> _signed(String text, String signature, String point) async {
    final key = _bytes64(point);
    final value = _bytes64(signature);
    return key != null &&
        value != null &&
        await _verifier.verify(point: key, message: Uint8List.fromList(utf8.encode(text)), signature: value);
  }

  /// Soixante-quatre octets écrits en base64url sans remplissage ; null pour tout autre texte.
  static Uint8List? _bytes64(String text) {
    if (text.length != 86) {
      return null;
    }
    try {
      return base64Url.decode('$text==');
    } on FormatException {
      return null;
    }
  }
}
