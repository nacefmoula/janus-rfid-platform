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
    cards.addListener(_followCards);
    _sessions = services.sessions.changes.listen((state) {
      if (state is SignedOut) {
        _forget();
      }
    });
  }

  /// Une lecture plus récente que cela dit elle-même quelle journée on est. Au-delà, le temps a pu passer sans elle.
  static const Duration _fresh = Duration(hours: 1);

  final TravellerRepository repository;
  final JanusServices services;
  final AccessScanner scanner;
  final Presence presence;
  final Notifier notifier;

  late final Loader<Dated<MyCards>> cards = Loader(repository.cards);
  late final Loader<Dated<List<Trip>>> trips = Loader(repository.trips);
  late final Loader<Dated<TravelNetwork>> network = Loader(repository.network);

  late final StreamSubscription<SessionState> _sessions;
  final Map<String, String> _lossRequests = {};
  Dated<MyCards>? _planned;
  Texts? _texts;
  bool _wanted = false;
  bool _allowed = false;

  /// La personne veut être prévenue par une notification, et Android le permet encore.
  bool get notify => _wanted && _allowed;

  /// La personne le veut, mais Android ne le permet plus.
  bool get notifyBlocked => _wanted && !_allowed;

  /// Journée de service en cours. Sans réseau, les jours passent quand même : un abonnement fini hier ne court plus aujourd'hui.
  Day get today {
    final now = services.clock.now();
    final here = serviceDayOf(now);
    final read = cards.value;
    if (read == null) {
      return here;
    }
    final said = read.value.today;
    return said > here || now.difference(read.at) < _fresh ? said : here;
  }

  List<Reminder> get reminders => remindersOf(cards.value?.value, network.value?.value, today);

  /// Montre d'abord ce que le téléphone sait, puis relit le serveur.
  Future<void> start() async {
    try {
      if (await repository.savedCards() case final saved? when cards.value == null) {
        cards.show(saved);
      }
      if (await repository.savedNetwork() case final saved? when network.value == null) {
        network.show(saved);
      }
      if (await repository.savedTrips() case final saved? when trips.value == null) {
        trips.show(saved);
      }
      _wanted = await _readWish();
    } on PhoneFailure {
      // Rien à montrer d'avance : le serveur va répondre.
    }
    unawaited(checkNotices());
    await refresh();
  }

  Future<void> refresh() => Future.wait([cards.load(), trips.load(), network.load()]);

  // ---------------------------------------------------------------- rappels

  /// Le choix porte le nom de la personne : il lui revient après une nouvelle connexion, et ne vaut pour personne d'autre.
  Future<bool> _readWish() async => switch (await services.documents.readJson(SessionRepository.remindersDocument)) {
    {'login': final String login, 'on': final bool on} => on && login == services.sessions.session?.login,
    _ => false,
  };

  /// Relit la permission d'Android, et prépare ou retire les rappels.
  Future<void> checkNotices() async {
    _allowed = _wanted && await notifier.isAllowed();
    notifyListeners();
    if (notify) {
      await _plan();
    } else {
      // Les rappels d'une personne partie sans se déconnecter ne s'affichent pas chez la suivante.
      await notifier.clear();
    }
  }

  /// Les rappels parlent la langue de l'écran.
  void speak(Texts texts) {
    if (_texts?.localeName != texts.localeName) {
      _texts = texts;
      unawaited(_plan());
    }
  }

  /// De nouvelles cartes sont arrivées : une carte bloquée ou renouvelée change les rappels.
  void _followCards() {
    if (!identical(cards.value, _planned)) {
      unawaited(_plan());
    }
  }

  Future<void> _plan() async {
    final mine = cards.value;
    final texts = _texts;
    if (!notify || texts == null || mine == null || mine.fromPhone) {
      return;
    }
    _planned = mine;
    await notifier.plan([
      for (final notice in plannedNotices(mine.value, today, services.clock.now()))
        (at: notice.at, title: reminderTitle(texts, notice.reminder), body: noticeText(texts, notice.reminder)),
    ], channelName: texts.remindersTitle);
  }

  /// Active ou coupe les notifications ; faux si Android les refuse.
  Future<bool> setNotify({required bool wanted}) async {
    if (wanted && !await notifier.allow()) {
      return false;
    }
    _wanted = wanted;
    try {
      await services.documents.writeJson(SessionRepository.remindersDocument, {
        'login': services.sessions.session?.login,
        'on': wanted,
      });
    } on PhoneFailure {
      // Le choix vaut jusqu'à la fermeture de l'application.
    }
    await checkNotices();
    return true;
  }

  // ---------------------------------------------------------------- perte

  /// Le même identifiant pour une même carte, même si la feuille est fermée puis rouverte.
  String lossRequestOf(TravelCard card) => _lossRequests.putIfAbsent(card.uid, newRequestId);

  /// La personne s'en va, d'elle-même ou parce que sa session s'arrête : ni donnée ni rappel ne l'attend sur ce téléphone.
  void _forget() {
    _wanted = false;
    _allowed = false;
    _planned = null;
    _lossRequests.clear();
    for (final reading in [cards, trips, network]) {
      reading.reset();
    }
    unawaited(notifier.clear());
  }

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

String reminderTitle(Texts texts, Reminder reminder) {
  final dates = Dates(texts.localeName);
  return switch (reminder) {
    CardLost() => texts.cardLostTitle,
    CardStopped() => texts.cardStoppedTitle,
    NoContract() => texts.contractNoneTitle,
    ContractEnds(:final left, :final day) => texts.contractEndsTitle(left, dates.long(day)),
    FareEnds(:final left) when left < 0 => texts.fareEndedTitle,
    FareEnds(:final left, :final day) => texts.fareEndsTitle(left, dates.long(day)),
    CardEnds() => texts.cardEndsTitle,
    HolidayComes(:final left, :final holiday) => texts.holidayTitle(left, dates.long(holiday.day)),
  };
}

String reminderText(Texts texts, Reminder reminder) {
  final dates = Dates(texts.localeName);
  return switch (reminder) {
    CardLost(:final declaredAt?) =>
      '${texts.lostOn(dates.short(dates.dayOf(declaredAt)), dates.time(declaredAt))} ${texts.cardLostText}',
    CardLost() => texts.cardLostText,
    CardStopped() => texts.cardStoppedText,
    NoContract() => texts.contractNoneText,
    ContractEnds(:final contract, :final day) => texts.contractEndsText(
      isolate(contract.nameIn(texts.localeName)),
      dates.short(day),
    ),
    FareEnds(:final card, :final day) => texts.fareEndsText(
      isolate(card.fareIn(texts.localeName) ?? ''),
      dates.short(day),
    ),
    CardEnds(:final day) => texts.cardEndsText(dates.short(day)),
    HolidayComes(:final holiday) => texts.holidayText(isolate(holiday.nameIn(texts.localeName))),
  };
}

/// Texte d'une notification. Android la garde en clair jusqu'à son heure : elle ne dit ni l'abonnement, ni le tarif, ni la carte.
String noticeText(Texts texts, Reminder reminder) => reminder is FareEnds ? texts.fareRenew : texts.contractRenew;
