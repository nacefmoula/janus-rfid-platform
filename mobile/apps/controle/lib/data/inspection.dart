import 'package:janus_core/janus_core.dart';

/// Où se trouve le contrôleur : sa ligne et l'arrêt où il est monté.
typedef Place = ({String line, String stop});

/// D'où vient le numéro d'une carte. Un numéro tapé se trompe plus facilement : le responsable doit pouvoir le savoir.
enum CardSource {
  reader('READER'),
  typed('TYPED');

  const CardSource(this.code);

  final String code;

  static CardSource of(Object? code) => values.firstWhere((source) => source.code == code, orElse: () => reader);
}

/// Personne à qui un titre numérique est délivré, d'après le code signé. Le contrôleur compare avec la photo.
final class PassHolder {
  const PassHolder({
    required this.passId,
    required this.name,
    required this.birthYear,
    required this.paper,
    required this.lastDay,
    this.shared = false,
    this.hasPhoto = false,
  });

  factory PassHolder.of(PassTicket ticket) => PassHolder(
    passId: ticket.passId,
    name: ticket.displayName,
    birthYear: ticket.birthYear,
    paper: ticket.paper,
    lastDay: ticket.lastDay,
  );

  static PassHolder? read(Json json) => json.textOrNull('displayName') == null
      ? null
      : PassHolder(
          passId: json.integerOrNull('passId') ?? 0,
          name: json.text('displayName'),
          birthYear: json.integer('birthYear'),
          paper: json.text('kind') == 'PAPER',
          lastDay: json.day('lastServiceDay'),
          shared: json.flag('shared'),
          hasPhoto: json.flag('hasPhoto'),
        );

  final int passId;

  /// Prénom et initiale.
  final String name;
  final int birthYear;

  /// Imprimé : une copie est possible, seule la photo la trahit.
  final bool paper;
  final Day lastDay;

  /// Le même titre vient d'être contrôlé sur une autre ligne.
  final bool shared;

  /// Le serveur peut montrer sa photo.
  final bool hasPhoto;
}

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
    this.brief = false,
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

  /// L'abonnement était fini le jour du contrôle ; faux s'il n'a pas commencé, ou si le serveur ne donne pas de date.
  bool get isOver => lastServiceDay != null && lastServiceDay! < serviceDayOf(checkedAt);

  /// Tarif réduit ou gratuit : la personne doit présenter son justificatif.
  final bool needsProof;
  final ({DateTime at, String line, String stop})? lastPassage;

  /// Le serveur n'a donné que oui ou non et la raison.
  final bool brief;
}

/// Ce que l'écran montre d'une carte approchée.
enum Verdict {
  /// Le serveur a répondu : la personne peut voyager.
  valid,

  /// Le serveur a répondu : elle ne peut pas voyager.
  invalid,

  /// Carte bloquée, d'après le serveur ou, sans réseau, d'après la dernière liste reçue.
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
    this.waiting = false,
    this.source = CardSource.reader,
    this.owner,
    this.isPass = false,
    this.holder,
    this.reason,
    this.seenAt,
  });

  /// Contrôle d'un titre numérique. Contrairement à une carte, le téléphone peut répondre sans réseau : la signature du serveur est
  /// dans le code. [known] est sa réponse ; null après un redémarrage, où seul le serveur la redira.
  factory Inspection.ofPass(OutboxItem item, PassDecision? known, {DateTime? seenAt, bool unsure = false}) {
    final answer = _passAnswerOf(item);
    final reason = answer?.reason ?? known?.reason.code;
    return Inspection(
      requestId: item.id,
      cardUid: '',
      place: (line: item.body['lineCode'] as String? ?? '', stop: item.body['sectionCode'] as String? ?? ''),
      at: item.occurredAt,
      verdict: item.state == SendState.refused && known == null
          ? Verdict.refused
          : switch (reason) {
              null => Verdict.unverified,
              // Bien signé, mais la liste des titres bloqués est trop ancienne pour une feuille imprimée.
              'VALID' when unsure && answer == null => Verdict.unverified,
              'VALID' => Verdict.valid,
              'BLOCKED' => Verdict.blocked,
              _ => Verdict.invalid,
            },
      answer: answer,
      error: item.state == SendState.sent && answer == null ? OutboxItem.unreadable : item.error,
      late: item.late,
      waiting: item.state == SendState.waiting,
      owner: item.owner,
      isPass: true,
      holder:
          _holderOf(item) ??
          switch (known?.ticket) {
            final ticket? => PassHolder.of(ticket),
            null => null,
          },
      reason: reason,
      seenAt: seenAt,
    );
  }

  factory Inspection.of(OutboxItem item, {required bool knownBlocked}) {
    final answer = _answerOf(item);
    return Inspection(
      requestId: item.id,
      cardUid: item.body['cardUid'] as String? ?? '',
      place: (line: item.body['lineCode'] as String? ?? '', stop: item.body['sectionCode'] as String? ?? ''),
      at: item.occurredAt,
      verdict: switch (item.state) {
        SendState.sent when answer != null => _verdictOf(answer),
        SendState.refused => Verdict.refused,
        _ => knownBlocked ? Verdict.blocked : Verdict.unverified,
      },
      answer: answer,
      error: item.state == SendState.sent && answer == null ? OutboxItem.unreadable : item.error,
      late: item.late,
      waiting: item.state == SendState.waiting,
      source: CardSource.of(item.body['source']),
      owner: item.owner,
    );
  }

  /// Un contrôle de la journée que ce téléphone n'a plus : le serveur n'en donne que l'essentiel.
  factory Inspection.ofDay(DayItem item) => Inspection(
    requestId: '',
    cardUid: item.cardEnd,
    place: item.place,
    at: item.at,
    verdict: item.accepted
        ? Verdict.valid
        : item.reason == _blockedReason || item.reason == 'BLOCKED'
        ? Verdict.blocked
        : Verdict.invalid,
    answer: CheckAnswer(id: item.id, checkedAt: item.at, accepted: item.accepted, reason: item.reason, brief: true),
    isPass: item.passId != null,
    reason: item.reason,
  );

  static CheckAnswer? _passAnswerOf(OutboxItem item) {
    try {
      return switch (item.result) {
        final Map<String, Object?> result => CheckAnswer(
          id: Json(result).integer('id'),
          checkedAt: Json(result).instant('checkedAt'),
          accepted: Json(result).flag('accepted'),
          reason: Json(result).text('reason'),
          lastServiceDay: Json(result).dayOrNull('lastServiceDay'),
        ),
        null => null,
      };
    } on Unreadable {
      return null;
    }
  }

  static PassHolder? _holderOf(OutboxItem item) {
    try {
      return item.result == null ? null : PassHolder.read(Json(item.result!));
    } on Unreadable {
      return null;
    }
  }

  static const String _blockedReason = 'CARD_OPPOSED';

  static Verdict _verdictOf(CheckAnswer answer) => answer.accepted
      ? Verdict.valid
      : answer.reason == _blockedReason
      ? Verdict.blocked
      : Verdict.invalid;

  /// Null aussi quand le serveur, plus récent, répond dans une forme inconnue : le contrôle est enregistré, et l'écran le dit.
  static CheckAnswer? _answerOf(OutboxItem item) {
    try {
      return item.result == null ? null : CheckAnswer.read(Json(item.result!));
    } on Unreadable {
      return null;
    }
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

  /// Pas encore de réponse : en route, ou en attente du réseau.
  final bool waiting;
  final CardSource source;

  /// Qui a fait ce contrôle sur ce téléphone ; null s'il vient de la journée du serveur.
  final String? owner;

  /// Titre numérique, et non une carte.
  final bool isPass;

  /// Null si le code est faux ou illisible : rien de ce qu'il dit ne se montre.
  final PassHolder? holder;

  /// Raison de la réponse, du serveur ou de ce téléphone.
  final String? reason;

  /// Ce contrôleur a déjà vu ce titre il y a quelques minutes : une copie circule peut-être dans le véhicule.
  final DateTime? seenAt;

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
    this.passId,
  });

  factory DayItem.read(Json json) => DayItem(
    id: json.integer('id'),
    at: json.instant('checkedAt'),
    cardEnd: json.text('cardEnd'),
    place: (line: json.text('lineCode'), stop: json.text('sectionCode')),
    accepted: json.flag('accepted'),
    reason: json.text('reason'),
    reported: json.flag('reported'),
    passId: json.integerOrNull('passId'),
  );

  final int id;
  final DateTime at;
  final String cardEnd;
  final Place place;
  final bool accepted;
  final String reason;
  final bool reported;

  /// Titre numérique à la place d'une carte ; 0 si son code était faux ou illisible.
  final int? passId;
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
    author: json.textOrNull('authorName') ?? json.text('createdBy'),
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

  /// Constats possibles après un contrôle. Quand le titre est valable, on ne peut pas écrire qu'il manque.
  static List<ReportKind> possibleFor(Inspection inspection) => [
    for (final kind in values)
      if (kind.offence && (inspection.verdict != Verdict.valid || kind == otherPerson || kind == missingDocument)) kind,
  ];

  /// Constat que la réponse du serveur montre ; null si le contrôleur doit choisir. Il engage la personne contrôlée : l'application ne
  /// le devine jamais.
  static ReportKind? shownBy(Inspection inspection) => switch (inspection.reason ?? inspection.answer?.reason) {
    'OUTSIDE_PERIMETER' || 'PLACE_NOT_COVERED' => wrongLine,
    'NO_SUBSCRIPTION' ||
    'SUBSCRIPTION_NOT_IN_PERIOD' ||
    'DAY_NOT_COVERED' ||
    'CARD_EXPIRED' ||
    'NOT_STARTED' ||
    'EXPIRED' ||
    'FORGED' => noValidTicket,
    'PROFILE_EXPIRED' => missingDocument,
    _ => null,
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
