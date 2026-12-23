import 'package:janus_core/janus_core.dart';

/// Ligne en service, avec ses arrêts dans l'ordre.
final class ServiceLine {
  const ServiceLine({
    required this.code,
    required this.name,
    required this.mode,
    required this.color,
    required this.stops,
  });

  factory ServiceLine.read(Json json) => ServiceLine(
    code: json.text('code'),
    name: json.text('name'),
    mode: json.text('mode'),
    color: json.text('color'),
    stops: json.list('stops', (stop) => (code: stop.text('code'), name: stop.text('name'))),
  );

  final String code;
  final String name;
  final String mode;
  final String color;
  final List<({String code, String name})> stops;

  String stopName(String code) => stops.where((stop) => stop.code == code).firstOrNull?.name ?? code;
}

/// Où se trouve le contrôleur : sa ligne et l'arrêt où il est monté.
typedef Place = ({String line, String stop});

/// Réponse du serveur à un contrôle.
final class CheckAnswer {
  const CheckAnswer({
    required this.id,
    required this.checkedAt,
    required this.accepted,
    required this.reason,
    this.productName,
    this.lastServiceDay,
    this.profileName,
    this.needsProof = false,
    this.lastPassage,
  });

  factory CheckAnswer.read(Json json) => CheckAnswer(
    id: json.integer('id'),
    checkedAt: json.instant('checkedAt'),
    accepted: json.flag('accepted'),
    reason: json.text('reason'),
    productName: json.textOrNull('productName'),
    lastServiceDay: json.dayOrNull('lastServiceDay'),
    profileName: json.textOrNull('profileName'),
    needsProof: !const {null, 'CIVIL'}.contains(json.textOrNull('profileNature')),
    lastPassage: switch (json.objectOrNull('lastPassage')) {
      final passage? => (at: passage.instant('at'), line: passage.text('lineCode'), stop: passage.text('sectionCode')),
      null => null,
    },
  );

  final int id;
  final DateTime checkedAt;
  final bool accepted;
  final String reason;
  final String? productName;
  final Day? lastServiceDay;
  final String? profileName;

  /// Tarif réduit ou gratuit : la personne doit présenter son justificatif.
  final bool needsProof;
  final ({DateTime at, String line, String stop})? lastPassage;
}

/// Ce que l'écran montre d'une carte approchée.
enum Verdict {
  /// Le serveur a répondu : la personne peut voyager.
  valid,

  /// Le serveur a répondu : elle ne peut pas voyager.
  invalid,

  /// Sans réseau, mais la carte est sur la liste des cartes bloquées.
  blocked,

  /// Sans réseau : seul le serveur pourra le dire. Jamais « en règle ».
  unverified,

  /// Le serveur a refusé d'enregistrer ce contrôle.
  refused,
}

/// Un contrôle, de l'approche de la carte à la réponse définitive.
final class Inspection {
  const Inspection({
    required this.requestId,
    required this.cardUid,
    required this.place,
    required this.at,
    required this.verdict,
    this.answer,
    this.error,
    this.late = false,
  });

  factory Inspection.of(OutboxItem item, {required bool knownBlocked}) {
    final answer = item.result == null ? null : CheckAnswer.read(Json(item.result!));
    return Inspection(
      requestId: item.id,
      cardUid: item.body['cardUid'] as String? ?? '',
      place: (line: item.body['lineCode'] as String? ?? '', stop: item.body['sectionCode'] as String? ?? ''),
      at: item.occurredAt,
      verdict: switch (item.state) {
        SendState.sent when answer != null => answer.accepted ? Verdict.valid : Verdict.invalid,
        SendState.refused => Verdict.refused,
        _ => knownBlocked ? Verdict.blocked : Verdict.unverified,
      },
      answer: answer,
      error: item.error,
      late: item.late,
    );
  }

  final String requestId;
  final String cardUid;
  final Place place;
  final DateTime at;
  final Verdict verdict;
  final CheckAnswer? answer;
  final String? error;

  /// Fait sans réseau : sa réponse est venue après coup, ou viendra.
  final bool late;

  /// Fin du numéro : assez pour reconnaître la carte, trop peu pour la copier.
  String get cardEnd => cardUid.length > 4 ? cardUid.substring(cardUid.length - 4) : cardUid;
}

/// Une ligne de la journée du contrôleur.
final class DayItem {
  const DayItem({
    required this.id,
    required this.at,
    required this.cardEnd,
    required this.place,
    required this.accepted,
    required this.reason,
    required this.reported,
  });

  factory DayItem.read(Json json) => DayItem(
    id: json.integer('id'),
    at: json.instant('checkedAt'),
    cardEnd: json.text('cardEnd'),
    place: (line: json.text('lineCode'), stop: json.text('sectionCode')),
    accepted: json.flag('accepted'),
    reason: json.text('reason'),
    reported: json.flag('reported'),
  );

  final int id;
  final DateTime at;
  final String cardEnd;
  final Place place;
  final bool accepted;
  final String reason;
  final bool reported;
}

/// Journée du contrôleur, comptée par le serveur.
final class DutyDay {
  const DutyDay({
    required this.day,
    required this.checked,
    required this.accepted,
    required this.reports,
    required this.items,
  });

  factory DutyDay.read(Object? body) {
    final json = Json.from(body);
    return DutyDay(
      day: json.day('serviceDay'),
      checked: json.integer('checked'),
      accepted: json.integer('accepted'),
      reports: json.integer('reports'),
      items: json.list('items', DayItem.read),
    );
  }

  final Day day;
  final int checked;
  final int accepted;
  final int reports;
  final List<DayItem> items;
}

/// Consigne du responsable.
final class FieldMessage {
  const FieldMessage({required this.id, required this.text, required this.author, required this.at});

  factory FieldMessage.read(Json json) => FieldMessage(
    id: json.integer('id'),
    text: json.text('text'),
    author: json.text('createdBy'),
    at: json.instant('createdAt'),
  );

  final int id;
  final String text;
  final String author;
  final DateTime at;
}

/// Constats faits après un contrôle, puis incidents du matériel : les seuls motifs que le serveur accepte.
enum ReportKind {
  noValidTicket('NO_VALID_TICKET', offence: true),
  wrongLine('WRONG_LINE', offence: true),
  otherPerson('OTHER_PERSON', offence: true),
  missingDocument('MISSING_DOCUMENT', offence: true),
  equipmentDown('EQUIPMENT_DOWN'),
  equipmentDamaged('EQUIPMENT_DAMAGED'),
  screenUnreadable('SCREEN_UNREADABLE'),
  other('OTHER');

  const ReportKind(this.code, {this.offence = false});

  final String code;
  final bool offence;

  /// Constat le plus probable après un contrôle.
  static ReportKind likelyFor(Inspection inspection) => switch (inspection.verdict) {
    Verdict.valid => otherPerson,
    Verdict.invalid when inspection.answer?.reason == 'OUTSIDE_PERIMETER' => wrongLine,
    Verdict.unverified => otherPerson,
    _ => noValidTicket,
  };
}

/// Carte de démonstration proposée par le serveur.
final class DemoCard {
  const DemoCard({required this.cardUid, required this.situation, this.productName});

  factory DemoCard.read(Json json) => DemoCard(
    cardUid: json.text('cardUid'),
    situation: json.text('situation'),
    productName: json.textOrNull('productName'),
  );

  final String cardUid;

  /// `RUNNING`, `ENDED` ou `BLOCKED`.
  final String situation;
  final String? productName;
}
