import 'package:janus_core/janus_core.dart';

import 'pass.dart';
import 'traveller.dart';

/// Ce que le voyageur doit savoir ou faire. L'écran et les notifications choisissent les mots.
sealed class Reminder {
  const Reminder();
}

/// Carte perdue ou volée, pas encore remplacée.
final class CardLost extends Reminder {
  const CardLost(this.declaredAt);

  final DateTime? declaredAt;
}

/// Carte arrêtée par le réseau.
final class CardStopped extends Reminder {
  const CardStopped();
}

/// Aucun abonnement, ni en cours ni à venir.
final class NoContract extends Reminder {
  const NoContract();
}

final class ContractEnds extends Reminder {
  const ContractEnds(this.contract, this.left);

  final Contract contract;

  /// Jours jusqu'au dernier jour ; zéro le jour même.
  final int left;

  Day get day => contract.lastDay;
}

/// Fin d'un titre numérique : il se renouvelle en ligne.
final class PassEnds extends Reminder {
  const PassEnds(this.pass, this.left);

  final DigitalPass pass;
  final int left;

  Day get day => pass.lastDay;
}

final class FareEnds extends Reminder {
  const FareEnds(this.card, this.day, this.left);

  final TravelCard card;
  final Day day;
  final int left;
}

final class CardEnds extends Reminder {
  const CardEnds(this.day);

  final Day day;
}

final class HolidayComes extends Reminder {
  const HolidayComes(this.holiday, this.left);

  final Holiday holiday;
  final int left;
}

/// Jours avant la fin où chaque rappel apparaît, comme sur le site.
const int contractNotice = 14;
const int fareNotice = 60;
const int cardNotice = 90;
const int holidayNotice = 21;

/// Rappels d'une journée, le plus pressé d'abord. [today] peut suivre la dernière lecture : sans réseau, les jours passent quand même.
List<Reminder> remindersOf(MyCards? cards, TravelNetwork? network, Day today, {List<DigitalPass> passes = const []}) {
  final pass = lastPassInRow(passes, today);
  final urgent = <Reminder>[];
  final soon = <Reminder>[];
  for (final card in cards?.cards ?? const <TravelCard>[]) {
    if (card.lost) {
      if (card.replacedBy == null) {
        urgent.add(CardLost(card.declaredAt));
      }
      continue;
    }
    if (!card.usable) {
      urgent.add(const CardStopped());
      continue;
    }
    final last = card.lastInRow(today);
    if (last == null) {
      // Un titre sur le téléphone suffit pour voyager : la carte vide n'est pas un problème.
      if (card.nextAfterGap(today) == null && pass == null) {
        soon.add(const NoContract());
      }
    } else if (last.lastDay.since(today) < contractNotice) {
      soon.add(ContractEnds(last, last.lastDay.since(today)));
    }
    if (card.fareLastDay case final day? when day.since(today) <= fareNotice) {
      soon.add(FareEnds(card, day, day.since(today)));
    }
    if (card.lastDay case final day? when day.since(today) <= cardNotice) {
      soon.add(CardEnds(day));
    }
  }
  if (pass != null && pass.lastDay.since(today) < contractNotice) {
    soon.add(PassEnds(pass, pass.lastDay.since(today)));
  }
  return [
    ...urgent,
    ...soon,
    if (network?.holiday case final holiday?
        when holiday.day.since(today) >= 0 && holiday.day.since(today) <= holidayNotice)
      HolidayComes(holiday, holiday.day.since(today)),
  ];
}

/// Dernier titre d'une suite sans trou à partir d'aujourd'hui ou de demain ; null si rien ne court.
DigitalPass? lastPassInRow(List<DigitalPass> passes, Day today) {
  final usable = [
    for (final pass in passes)
      if (!pass.blocked && !pass.isOver(today)) pass,
  ]..sort((a, b) => a.firstDay.compareTo(b.firstDay));
  DigitalPass? last;
  var covered = today;
  for (final pass in usable) {
    if (!(pass.firstDay > covered.addDays(1)) && !(pass.lastDay < covered)) {
      last = pass;
      covered = pass.lastDay;
    }
  }
  return last;
}

/// Une notification à montrer plus tard, à 9 h, heure de Tunis.
typedef PlannedNotice = ({DateTime at, Reminder reminder});

/// Notifications à préparer d'après les cartes : trois jours avant la fin d'un abonnement, puis le dernier jour ; trente jours avant la
/// fin d'un tarif réduit. Quand l'abonnement est déjà renouvelé, c'est la fin du renouvellement qui prévient.
List<PlannedNotice> plannedNotices(MyCards cards, Day today, DateTime now, {List<DigitalPass> passes = const []}) {
  final planned = <PlannedNotice>[];
  void add(Day day, int before, Reminder Function(int left) reminder) {
    final date = day.addDays(-before);
    // 9 h à Tunis, une heure de plus que le temps universel toute l'année.
    final at = DateTime.utc(date.year, date.month, date.date, 8);
    if (at.isAfter(now)) {
      planned.add((at: at, reminder: reminder(before)));
    }
  }

  if (lastPassInRow(passes, today) case final pass?) {
    for (final before in const [3, 0]) {
      add(pass.lastDay, before, (left) => PassEnds(pass, left));
    }
  }
  final card = cards.current;
  if (card == null || !card.usable) {
    return planned;
  }
  if (card.lastInRow(today) case final last?) {
    for (final before in const [3, 0]) {
      add(last.lastDay, before, (left) => ContractEnds(last, left));
    }
  }
  if (card.fareLastDay case final day?) {
    add(day, 30, (left) => FareEnds(card, day, left));
  }
  return planned;
}
