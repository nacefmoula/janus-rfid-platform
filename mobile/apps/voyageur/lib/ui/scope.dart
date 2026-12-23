import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/phone_services.dart';
import '../data/reminders.dart';
import '../data/traveller.dart';
import '../data/traveller_repository.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';

/// Ce que le voyageur lit de lui-même, partagé par ses quatre écrans, et les services de son téléphone.
class Traveller extends ChangeNotifier {
  Traveller({
    required this.repository,
    required this.services,
    required this.scanner,
    required this.presence,
    required this.notifier,
  }) {
    for (final reading in [cards, trips, network]) {
      reading.addListener(notifyListeners);
    }
    _sessions = services.sessions.changes.listen((state) {
      // Une autre personne peut se connecter ensuite : rien de la précédente ne reste en mémoire.
      if (state is SignedOut) {
        _notify = false;
        for (final reading in [cards, trips, network]) {
          reading.reset();
        }
      }
    });
  }

  static const String _notifications = 'notifications';

  final TravellerRepository repository;
  final JanusServices services;
  final AccessScanner scanner;
  final Presence presence;
  final Notifier notifier;

  late final Loader<Dated<MyCards>> cards = Loader(repository.cards);
  late final Loader<Dated<List<Trip>>> trips = Loader(repository.trips);
  late final Loader<Dated<TravelNetwork>> network = Loader(repository.network);

  late final StreamSubscription<SessionState> _sessions;
  bool _notify = false;

  /// La personne veut être prévenue par une notification.
  bool get notify => _notify;

  List<Reminder> get reminders => remindersOf(cards.value?.value, network.value?.value);

  /// Montre d'abord ce que le téléphone sait, puis relit le serveur.
  Future<void> start() async {
    if (await repository.savedCards() case final saved? when cards.value == null) {
      cards.show(saved);
    }
    if (await repository.savedNetwork() case final saved? when network.value == null) {
      network.show(saved);
    }
    if (await repository.savedTrips() case final saved? when trips.value == null) {
      trips.show(saved);
    }
    _notify = await services.documents.read(_notifications) == 'on';
    if (!_notify) {
      // Les rappels d'une personne partie sans se déconnecter ne s'affichent pas chez la suivante.
      await notifier.clear();
    }
    await refresh();
  }

  Future<void> refresh() => Future.wait([cards.load(), trips.load(), network.load()]);

  /// Prépare les notifications d'après les cartes les plus récentes, dans la langue de l'écran.
  Future<void> planNotices(Texts texts) async {
    final mine = cards.value;
    if (!_notify || mine == null || mine.fromPhone) {
      return;
    }
    await notifier.plan([
      for (final notice in plannedNotices(mine.value, services.clock.now()))
        (at: notice.at, title: reminderTitle(texts, notice.reminder), body: reminderText(texts, notice.reminder)),
    ], channelName: texts.remindersTitle);
  }

  /// Active ou coupe les notifications ; faux si Android les refuse.
  Future<bool> setNotify(bool wanted, Texts texts) async {
    if (wanted && !await notifier.allow()) {
      return false;
    }
    _notify = wanted;
    await services.documents.write(_notifications, wanted ? 'on' : 'off');
    if (wanted) {
      await planNotices(texts);
    } else {
      await notifier.clear();
    }
    notifyListeners();
    return true;
  }

  /// La personne s'en va : aucun rappel ne l'attend plus sur ce téléphone.
  Future<void> forget() => notifier.clear();

  @override
  void dispose() {
    unawaited(_sessions.cancel());
    cards.dispose();
    trips.dispose();
    network.dispose();
    super.dispose();
  }
}

class VoyageurScope extends InheritedNotifier<Traveller> {
  const VoyageurScope({super.key, required Traveller traveller, required super.child}) : super(notifier: traveller);

  static Traveller of(BuildContext context) => context.dependOnInheritedWidgetOfExactType<VoyageurScope>()!.notifier!;
}

String reminderTitle(Texts texts, Reminder reminder) => switch (reminder) {
  CardLost() => texts.cardLostTitle,
  CardStopped() => texts.cardStoppedTitle,
  NoContract() => texts.contractNoneTitle,
  ContractEnds(:final left) => texts.contractEndsTitle(left),
  FareEnds(:final left) => left < 0 ? texts.fareEndedTitle : texts.fareEndsTitle(left),
  CardEnds() => texts.cardEndsTitle,
  HolidayComes(:final left) => texts.holidayTitle(left),
};

String reminderText(Texts texts, Reminder reminder) {
  final dates = Dates(texts.localeName);
  return switch (reminder) {
    CardLost(:final declaredAt?) =>
      '${texts.lostOn(dates.short(dates.dayOf(declaredAt)), dates.time(declaredAt))} ${texts.cardLostText}',
    CardLost() => texts.cardLostText,
    CardStopped() => texts.cardStoppedText,
    NoContract() => texts.contractNoneText,
    ContractEnds(:final productName, :final day) => texts.contractEndsText(isolate(productName), dates.short(day)),
    FareEnds(:final fareName, :final day) => texts.fareEndsText(isolate(fareName), dates.short(day)),
    CardEnds(:final day) => texts.cardEndsText(dates.short(day)),
    HolidayComes(:final name, :final day) => texts.holidayText(isolate(name), dates.long(day)),
  };
}
