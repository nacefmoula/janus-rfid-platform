import 'package:janus_core/janus_core.dart';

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
  const ContractEnds(this.productName, this.day, this.left);

  final String productName;
  final Day day;

  /// Jours jusqu'au dernier jour ; zéro le jour même.
  final int left;
}

final class FareEnds extends Reminder {
  const FareEnds(this.fareName, this.day, this.left);

  final String fareName;
  final Day day;
  final int left;
}

final class CardEnds extends Reminder {
  const CardEnds(this.day);

  final Day day;
}

final class HolidayComes extends Reminder {
  const HolidayComes(this.name, this.day, this.left);

  final String name;
  final Day day;
  final int left;
}

/// Jours avant la fin où chaque rappel apparaît, comme sur le site.
const int contractNotice = 14;
const int fareNotice = 60;
const int cardNotice = 90;
const int holidayNotice = 21;

/// Rappels du moment, le plus pressé d'abord.
List<Reminder> remindersOf(MyCards? cards, TravelNetwork? network) {
  final urgent = <Reminder>[];
  final soon = <Reminder>[];
  final today = cards?.today;
  if (today != null) {
    for (final card in cards!.cards) {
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
      final best = card.best(today);
      if (!card.hasNext(today)) {
        if (best == null) {
          soon.add(const NoContract());
        } else if (best.lastDay.since(today) < contractNotice) {
          soon.add(ContractEnds(best.productName, best.lastDay, best.lastDay.since(today)));
        }
      }
      if (card.fareLastDay case final day? when day.since(today) <= fareNotice) {
        soon.add(FareEnds(card.fareName ?? '', day, day.since(today)));
      }
      if (card.lastDay case final day? when day.since(today) <= cardNotice) {
        soon.add(CardEnds(day));
      }
    }
  }
  final holiday = network?.holiday;
  return [
    ...urgent,
    ...soon,
    if (holiday != null && holiday.day.since(network!.today) <= holidayNotice)
      HolidayComes(holiday.name, holiday.day, holiday.day.since(network.today)),
  ];
}

/// Une notification à montrer plus tard, à 9 h, heure de Tunis.
typedef PlannedNotice = ({DateTime at, Reminder reminder});

/// Notifications à préparer d'après les cartes : trois jours avant la fin d'un abonnement, puis le dernier jour ; trente jours avant la
/// fin d'un tarif réduit. Un abonnement déjà renouvelé ne prévient pas.
List<PlannedNotice> plannedNotices(MyCards cards, DateTime now) {
  final planned = <PlannedNotice>[];
  void add(Day day, int before, Reminder Function(int left) reminder) {
    final date = day.addDays(-before);
    // 9 h à Tunis, une heure de plus que le temps universel toute l'année.
    final at = DateTime.utc(date.year, date.month, date.date, 8);
    if (at.isAfter(now)) {
      planned.add((at: at, reminder: reminder(before)));
    }
  }

  final card = cards.current;
  if (card == null || !card.usable) {
    return const [];
  }
  final best = card.best(cards.today);
  if (best != null && !card.hasNext(cards.today)) {
    for (final before in const [3, 0]) {
      add(best.lastDay, before, (left) => ContractEnds(best.productName, best.lastDay, left));
    }
  }
  if (card.fareLastDay case final day?) {
    add(day, 30, (left) => FareEnds(card.fareName ?? '', day, left));
  }
  return planned;
}
