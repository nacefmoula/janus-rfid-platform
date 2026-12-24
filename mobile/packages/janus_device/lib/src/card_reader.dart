import 'dart:async';

import 'package:flutter/services.dart';

import 'phone.dart';

/// Ce que le lecteur a vu.
sealed class CardSeen {
  const CardSeen();
}

/// Une carte à numéro fixe. Le numéro est reconnu, la carte n'est pas prouvée authentique : un numéro se copie.
final class NumberSeen extends CardSeen {
  const NumberSeen(this.number);

  final String number;
}

/// Un objet sans contact qui change de numéro à chaque lecture : téléphone, carte bancaire, passeport.
final class ForeignSeen extends CardSeen {
  const ForeignSeen();
}

/// État du lecteur.
enum ReaderState { ready, off, missing }

/// Lecteur de cartes. Le vrai et le simulé se remplacent l'un l'autre sans rien changer à l'application.
abstract interface class CardReader {
  /// Cartes approchées, tant que quelqu'un écoute.
  Stream<CardSeen> get cards;

  Future<ReaderState> state();

  /// Ouvre le réglage du téléphone qui rallume le lecteur.
  Future<void> openSettings();
}

/// Lecteur sans contact du téléphone.
class PhoneCardReader implements CardReader {
  const PhoneCardReader();

  static const EventChannel _cards = EventChannel('janus/cards');
  static const MethodChannel _phone = MethodChannel('janus/phone');

  @override
  Stream<CardSeen> get cards => _cards.receiveBroadcastStream().map(
    (event) => event is String && event.isNotEmpty ? NumberSeen(event) : const ForeignSeen(),
  );

  @override
  Future<ReaderState> state() async =>
      ReaderState.values.asNameMap()[await _phone.invokeMethod<String>('readerState')] ?? ReaderState.missing;

  @override
  Future<void> openSettings() => const Phone().openSettings(PhoneSettings.reader);
}

/// Lecteur simulé : une carte est « approchée » en la choisissant à l'écran.
class SimulatedCardReader implements CardReader {
  final StreamController<CardSeen> _controller = StreamController.broadcast();

  void present(String number) => _controller.add(NumberSeen(number));

  void presentForeign() => _controller.add(const ForeignSeen());

  @override
  Stream<CardSeen> get cards => _controller.stream;

  @override
  Future<ReaderState> state() async => ReaderState.ready;

  @override
  Future<void> openSettings() async {}

  Future<void> close() => _controller.close();
}
