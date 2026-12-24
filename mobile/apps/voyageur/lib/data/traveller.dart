import 'package:janus_core/janus_core.dart';

/// Abonnement porté par une carte.
final class Contract {
  const Contract({
    required this.productName,
    required this.wholeNetwork,
    required this.lines,
    required this.firstDay,
    required this.lastDay,
    this.arabicName,
  });

  factory Contract.read(Json json) => Contract(
    productName: json.text('productName'),
    arabicName: json.textOrNull('productArabicName'),
    wholeNetwork: json.flag('wholeNetwork'),
    lines: json.texts('lines'),
    firstDay: json.day('firstServiceDay'),
    lastDay: json.day('lastServiceDay'),
  );

  final String productName;
  final String? arabicName;
  final bool wholeNetwork;
  final List<String> lines;
  final Day firstDay;
  final Day lastDay;

  String nameIn(String language) => language == 'ar' ? arabicName ?? productName : productName;

  bool runsOn(Day day) => firstDay.compareTo(day) <= 0 && lastDay.compareTo(day) >= 0;
}

/// Famille d'un tarif : elle choisit le dessin de la carte.
enum FareFamily {
  civil('CIVIL', 'civil'),
  school('SCHOOL', 'sco'),
  university('UNIVERSITY', 'uni'),
  free('FREE', 'grat');

  const FareFamily(this.code, this.picture);

  final String code;
  final String picture;

  static FareFamily of(String? code) => values.firstWhere((family) => family.code == code, orElse: () => civil);
}

/// Carte du voyageur.
final class TravelCard {
  const TravelCard({
    required this.uid,
    required this.state,
    required this.family,
    required this.contracts,
    this.declaredAt,
    this.replacedBy,
    this.fareName,
    this.fareArabicName,
    this.fareLastDay,
    this.lastDay,
  });

  factory TravelCard.read(Json json) => TravelCard(
    uid: json.text('cardUid'),
    state: json.text('state'),
    family: FareFamily.of(json.textOrNull('profileNature')),
    contracts: json.list('contracts', Contract.read),
    declaredAt: json.instantOrNull('declaredAt'),
    replacedBy: json.textOrNull('replacedBy'),
    fareName: json.textOrNull('profileName'),
    fareArabicName: json.textOrNull('profileArabicName'),
    fareLastDay: json.dayOrNull('profileLastServiceDay'),
    lastDay: json.dayOrNull('cardLastServiceDay'),
  );

  final String uid;

  /// `USABLE`, `BLOCKED`, `LOST` ou `STOLEN`.
  final String state;
  final FareFamily family;
  final List<Contract> contracts;
  final DateTime? declaredAt;
  final String? replacedBy;
  final String? fareName;
  final String? fareArabicName;
  final Day? fareLastDay;
  final Day? lastDay;

  String? fareIn(String language) => language == 'ar' ? fareArabicName ?? fareName : fareName;

  bool get usable => state == 'USABLE';

  /// Déclarée perdue ou volée : elle ne revient jamais en service.
  bool get lost => state == 'LOST' || state == 'STOLEN';

  String get end => uid.length > 4 ? uid.substring(uid.length - 4) : uid;

  /// Numéro par groupes de quatre, facile à dicter au guichet.
  String get spaced => uid.replaceAllMapped(RegExp('(.{4})(?=.)'), (match) => '${match[1]} ');

  /// Abonnement en cours qui va le plus loin.
  Contract? best(Day today) {
    final running = [
      for (final contract in contracts)
        if (contract.runsOn(today)) contract,
    ]..sort((a, b) => b.lastDay.compareTo(a.lastDay));
    return running.firstOrNull;
  }

  /// Dernier abonnement d'une suite sans trou à partir d'aujourd'hui ou de demain : c'est sa fin qui compte. Null si rien ne court.
  Contract? lastInRow(Day today) {
    var last = best(today);
    var covered = last?.lastDay ?? today;
    for (var moved = true; moved;) {
      moved = false;
      for (final contract in contracts) {
        if (contract.lastDay > covered && !(contract.firstDay > covered.addDays(1))) {
          last = contract;
          covered = contract.lastDay;
          moved = true;
        }
      }
    }
    return last;
  }

  /// Premier abonnement déjà acheté qui commencera plus tard, après un trou.
  Contract? nextAfterGap(Day today) {
    final covered = lastInRow(today)?.lastDay ?? today;
    final later = [
      for (final contract in contracts)
        if (contract.firstDay > covered) contract,
    ]..sort((a, b) => a.firstDay.compareTo(b.firstDay));
    return later.firstOrNull;
  }
}

/// Les cartes de la personne, telles que le serveur les connaît une journée donnée.
final class MyCards {
  const MyCards({required this.today, required this.firstName, required this.cards});

  factory MyCards.read(Object? body) {
    final json = Json.from(body);
    return MyCards(
      today: json.day('serviceDay'),
      firstName: json.textOrNull('firstName'),
      cards: json.list('cards', TravelCard.read),
    );
  }

  final Day today;
  final String? firstName;
  final List<TravelCard> cards;

  /// La carte qui sert : la plus récente qui n'est ni perdue ni volée, sinon la plus récente.
  TravelCard? get current => cards.where((card) => !card.lost).firstOrNull ?? cards.firstOrNull;
  List<TravelCard> get others => [
    for (final card in cards)
      if (card != current) card,
  ];
}

/// Trajet accepté par une borne.
final class Trip {
  const Trip({required this.at, required this.day, required this.line, required this.stop});

  factory Trip.read(Json json) => Trip(
    at: json.instant('at'),
    day: json.day('serviceDay'),
    line: json.text('lineCode'),
    stop: json.text('sectionCode'),
  );

  final DateTime at;
  final Day day;
  final String line;
  final String stop;
}

/// Jour férié à venir.
final class Holiday {
  const Holiday({required this.day, required this.name, this.arabicName});

  factory Holiday.read(Json json) =>
      Holiday(day: json.day('day'), name: json.text('name'), arabicName: json.textOrNull('arabicName'));

  final Day day;
  final String name;
  final String? arabicName;

  String nameIn(String language) => language == 'ar' ? arabicName ?? name : name;
}

/// Le réseau du jour, et le prochain jour férié.
final class TravelNetwork {
  const TravelNetwork({required this.today, required this.lines, this.holiday});

  factory TravelNetwork.read(Object? body) {
    final json = Json.from(body);
    return TravelNetwork(
      today: json.day('serviceDay'),
      lines: json.list('lines', ServiceLine.read),
      holiday: switch (json.objectOrNull('nextHoliday')) {
        final holiday? => Holiday.read(holiday),
        null => null,
      },
    );
  }

  final Day today;
  final List<ServiceLine> lines;
  final Holiday? holiday;

  ServiceLine? lineOf(String code) => lines.where((line) => line.code == code).firstOrNull;
}

/// Pourquoi une carte est bloquée par la personne.
enum LossReason {
  lost('LOST'),
  stolen('STOLEN');

  const LossReason(this.code);

  final String code;
}
