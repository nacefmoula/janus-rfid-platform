import 'package:flutter_test/flutter_test.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_voyageur/data/reminders.dart';
import 'package:janus_voyageur/data/traveller.dart';
import 'package:janus_voyageur/ui/dates.dart';

import 'support/harness.dart';

void main() {
  const today = Day(2026, 12, 23);
  MyCards mine(List<Map<String, Object?>> cards) => MyCards.read(VoyageurHarness.myCards(cards: cards));
  Map<String, Object?> until(String last, {String? then}) => VoyageurHarness.card(
    contracts: [
      VoyageurHarness.contract('Réseau 30 jours', '2026-11-01', last),
      if (then != null) VoyageurHarness.contract('Réseau 30 jours', last, then),
    ],
  );

  test('un abonnement prévient quatorze jours avant, une seule fois, et jamais s’il est renouvelé', () {
    List<Reminder> of(String last, {String? then}) => remindersOf(mine([until(last, then: then)]), null, today);
    expect(of('2027-01-06'), isEmpty, reason: 'il reste quinze jours, aujourd’hui compris');
    expect((of('2027-01-05').single as ContractEnds).left, 13);
    expect((of('2026-12-23').single as ContractEnds).left, 0);
    expect(of('2026-12-22').single, isA<NoContract>());
  });

  test('l’abonnement suivant, déjà acheté, fait taire le rappel', () {
    final cards = mine([
      VoyageurHarness.card(
        contracts: [
          VoyageurHarness.contract('Réseau 30 jours', '2026-11-26', '2026-12-25'),
          VoyageurHarness.contract('Réseau 30 jours', '2026-12-26', '2027-01-24'),
        ],
      ),
    ]);
    expect(remindersOf(cards, null, today), isEmpty);
    expect(
      plannedNotices(
        cards,
        today,
        DateTime.utc(2026, 12, 23),
      ).map((notice) => notice.reminder).whereType<ContractEnds>().map((reminder) => reminder.day),
      [const Day(2027, 1, 24), const Day(2027, 1, 24)],
      reason: 'c’est la fin du renouvellement qui prévient',
    );
    final [current, next] = cards.current!.contracts;
    expect((current.runsOn(today), next.runsOn(today), cards.current!.best(today)), (true, false, current));
  });

  test('un renouvellement qui commence avant la fin compte aussi ; un trou, non', () {
    List<Object?> contracts(String first, String last) => [
      VoyageurHarness.contract('A', '2026-11-26', '2026-12-25'),
      VoyageurHarness.contract('B', first, last),
    ];
    MyCards of(String first, String last) => mine([VoyageurHarness.card(contracts: contracts(first, last))]);
    expect(remindersOf(of('2026-12-20', '2027-01-18'), null, today), isEmpty);
    final gap = of('2027-01-02', '2027-01-31');
    expect((remindersOf(gap, null, today).single as ContractEnds).contract.productName, 'A');
    expect(gap.current!.nextAfterGap(today)!.productName, 'B');
  });

  test('un abonnement acheté pour demain ne fait pas dire qu’il n’y en a pas', () {
    final cards = mine([
      VoyageurHarness.card(contracts: [VoyageurHarness.contract('A', '2026-12-24', '2027-01-22')]),
    ]);
    expect(remindersOf(cards, null, today), isEmpty);
    expect(
      plannedNotices(cards, today, DateTime.utc(2026, 12, 23, 9)).where((notice) => notice.reminder is ContractEnds),
      hasLength(2),
    );
  });

  test('une carte perdue passe avant tout, et se tait une fois remplacée', () {
    final lost = VoyageurHarness.card(uid: '04AA', state: 'LOST');
    final both = remindersOf(mine([until('2026-12-24'), lost]), null, today);
    expect(both.map((reminder) => reminder.runtimeType), [CardLost, ContractEnds]);
    expect(remindersOf(mine([VoyageurHarness.card(state: 'STOLEN', replacedBy: '04BB')]), null, today), isEmpty);
    expect(remindersOf(mine([VoyageurHarness.card(state: 'BLOCKED')]), null, today).single, isA<CardStopped>());
  });

  test('tarif réduit, carte et jour férié ont chacun leur délai', () {
    MyCards ends({String? fare, String? card}) => mine([VoyageurHarness.card(fareEnd: fare, cardEnd: card)]);
    expect(remindersOf(ends(fare: '2027-02-21'), null, today).single, isA<FareEnds>());
    expect(remindersOf(ends(fare: '2027-02-22'), null, today), isEmpty);
    expect((remindersOf(ends(fare: '2026-12-20'), null, today).single as FareEnds).left, -3);
    expect(remindersOf(ends(card: '2027-03-23'), null, today).single, isA<CardEnds>());
    expect(remindersOf(ends(card: '2027-03-24'), null, today), isEmpty);
    TravelNetwork holiday(String day) => TravelNetwork.read({
      'serviceDay': '2026-12-23',
      'lines': const <Object>[],
      'nextHoliday': {'day': day, 'name': 'Fête'},
    });
    expect(remindersOf(null, holiday('2027-01-13'), today).single, isA<HolidayComes>());
    expect(remindersOf(null, holiday('2027-01-14'), today), isEmpty);
  });

  test('les notifications tombent à 9 h à Tunis, trois jours avant puis le dernier jour', () {
    final now = DateTime.utc(2026, 12, 23, 9);
    final cards = mine([VoyageurHarness.card(fareEnd: '2027-03-01')]);
    final planned = plannedNotices(cards, today, now);
    expect(
      [for (final notice in planned) notice.at],
      [DateTime.utc(2027, 1, 5, 8), DateTime.utc(2027, 1, 8, 8), DateTime.utc(2027, 1, 30, 8)],
    );
    // Une heure déjà passée ne se prépare plus.
    expect(plannedNotices(mine([until('2026-12-23')]), today, now), hasLength(1), reason: 'seulement le tarif');
    expect(plannedNotices(mine([VoyageurHarness.card(state: 'BLOCKED')]), today, now), isEmpty);
    expect(plannedNotices(mine(const []), today, now), isEmpty);
  });

  test('la carte qui sert est la plus récente encore bonne', () {
    final cards = mine([VoyageurHarness.card(uid: '04AAAA', state: 'LOST'), VoyageurHarness.card(uid: '04BBBB')]);
    expect((cards.current!.uid, cards.others.single.uid), ('04BBBB', '04AAAA'));
    expect(mine([VoyageurHarness.card(uid: '04AAAA', state: 'LOST')]).current!.uid, '04AAAA');
    expect((cards.current!.end, VoyageurHarness.card()['cardUid']), ('BBBB', '04E5D8EB8A8B7A'));
    expect(TravelCard.read(Json(VoyageurHarness.card())).spaced, '04E5 D8EB 8A8B 7A');
  });

  test('les dates s’écrivent comme en Tunisie', () {
    const french = Dates('fr');
    const arabic = Dates('ar');
    expect(french.long(const Day(2027, 1, 1)), 'vendredi 1er janvier');
    expect(arabic.long(const Day(2027, 1, 1)), 'الجمعة 1 جانفي');
    expect(arabic.long(const Day(2026, 8, 13)), 'الخميس 13 أوت');
    expect(french.short(const Day(2027, 1, 8)), '\u206808/01/2027\u2069');
    // Vers minuit, la date est celle de Tunis, pas celle du temps universel.
    expect(french.dayOf(DateTime.utc(2026, 12, 23, 23, 30)), const Day(2026, 12, 24));
    expect(french.time(DateTime.utc(2026, 12, 23, 23, 30)), '\u206800:30\u2069');
  });
}
