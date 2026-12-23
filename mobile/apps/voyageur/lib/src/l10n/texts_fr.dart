// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'texts.dart';

// ignore_for_file: type=lint

/// The translations for French (`fr`).
class TextsFr extends Texts {
  TextsFr([String locale = 'fr']) : super(locale);

  @override
  String get appName => 'Janus Voyageur';

  @override
  String get tabCard => 'Ma carte';

  @override
  String get tabTrips => 'Trajets';

  @override
  String get tabLines => 'Lignes';

  @override
  String get tabReminders => 'Rappels';

  @override
  String get account => 'Mon compte';

  @override
  String get language => 'Langue';

  @override
  String get french => 'Français';

  @override
  String get arabic => 'العربية';

  @override
  String get helloAnyone => 'Bonjour';

  @override
  String get cardFlip => 'Retourner la carte';

  @override
  String get cardNumber => 'Numéro';

  @override
  String get cardPersonal => 'Carte personnelle : elle ne se prête pas.';

  @override
  String get cardNone => 'Aucune carte n’est à votre nom. Un guichet peut vous en faire une.';

  @override
  String get cardLostTitle => 'Carte bloquée pour toujours';

  @override
  String get cardLostText =>
      'Passez à un guichet avec une pièce d’identité : vos abonnements seront remis sur une nouvelle carte.';

  @override
  String get cardReplaced => 'Votre nouvelle carte est prête.';

  @override
  String get cardStoppedTitle => 'Votre carte est arrêtée';

  @override
  String get cardStoppedText => 'Demandez la raison à un guichet : elle peut être remise en service.';

  @override
  String get contractNoneTitle => 'Aucun abonnement en cours';

  @override
  String get contractNoneText => 'Il se vend au guichet, avec votre carte.';

  @override
  String get contracts => 'Mes abonnements';

  @override
  String get wholeNetwork => 'Tout le réseau';

  @override
  String get otherCards => 'Mes autres cartes';

  @override
  String get stateUsable => 'En service';

  @override
  String get stateStopped => 'Arrêtée';

  @override
  String get stateLost => 'Bloquée pour toujours';

  @override
  String get lossOpen => 'J’ai perdu ma carte';

  @override
  String get lossTitle => 'Bloquer votre carte ?';

  @override
  String get lossText =>
      'C’est définitif : même retrouvée, elle ne marchera plus. Vos abonnements seront remis sur une nouvelle carte, au guichet.';

  @override
  String get lossWhy => 'Votre carte est';

  @override
  String get lossLost => 'Perdue';

  @override
  String get lossStolen => 'Volée';

  @override
  String get lossConfirm => 'Bloquer ma carte';

  @override
  String get lossBusy => 'Blocage en cours…';

  @override
  String get cancel => 'Annuler';

  @override
  String get lossReason => 'Confirmez que c’est bien vous avant de bloquer la carte.';

  @override
  String get lossRefused => 'Vous n’avez pas été reconnu : la carte n’est pas bloquée.';

  @override
  String get lossPassword => 'Ce téléphone n’a ni empreinte ni code. Saisissez votre mot de passe Janus.';

  @override
  String get lossOffline =>
      'Pas de réponse du serveur : votre carte n’est pas encore bloquée. Réessayez, ou appelez un guichet.';

  @override
  String get lossDone => 'Votre carte est bloquée. Plus personne ne peut s’en servir.';

  @override
  String get tripsTitle => 'Mes trajets';

  @override
  String get tripsNone => 'Aucun trajet reçu pour vos cartes.';

  @override
  String get linesTitle => 'Les lignes';

  @override
  String get modeMetro => 'Métro';

  @override
  String get modeTgm => 'TGM';

  @override
  String get modeBus => 'Bus';

  @override
  String get linesAll => 'Voir tout le réseau';

  @override
  String get remindersTitle => 'Rappels';

  @override
  String get remindersNone => 'Rien à faire pour le moment.';

  @override
  String get notifyTitle => 'Me prévenir sur ce téléphone';

  @override
  String get notifyText =>
      'Trois jours avant la fin de votre abonnement, puis le dernier jour. Le rappel est préparé ici : rien n’est envoyé ailleurs.';

  @override
  String get notifyRefused =>
      'Android bloque les notifications de Janus. Autorisez-les dans les réglages du téléphone.';

  @override
  String get cardEndsTitle => 'Votre carte arrive à sa date de fin';

  @override
  String get accessScan => 'Scanner l’accès remis au guichet';

  @override
  String get accessHint => 'Cadrez le code écrit sur le papier du guichet.';

  @override
  String get accessWrong => 'Ce code n’est pas un accès Janus.';

  @override
  String get accessNoCamera =>
      'L’appareil photo n’est pas disponible. Recopiez l’identifiant et le mot de passe du papier.';

  @override
  String get accessHelp =>
      'Pas encore d’accès ? Un guichet vous en remet un, avec votre carte et une pièce d’identité.';

  @override
  String get today => 'Aujourd’hui';

  @override
  String hello(String name) {
    return 'Bonjour $name';
  }

  @override
  String cardEnd(String end) {
    return 'Carte … $end';
  }

  @override
  String cardUntil(String day) {
    return 'Valable jusqu’au $day';
  }

  @override
  String daysLeft(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: 'jours restants', one: 'dernier jour');
    return '$_temp0';
  }

  @override
  String until(String day) {
    return 'Jusqu’au $day compris';
  }

  @override
  String untilShort(String day) {
    return 'Jusqu’au $day';
  }

  @override
  String from(String day) {
    return 'Commence le $day';
  }

  @override
  String ended(String day) {
    return 'Fini depuis le $day';
  }

  @override
  String remindersWaiting(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count rappels vous attendent',
      one: 'Un rappel vous attend',
    );
    return '$_temp0';
  }

  @override
  String tripsAsOf(String time) {
    return 'À jour à $time. Les bornes envoient les passages par groupes : un trajet récent peut manquer.';
  }

  @override
  String stops(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: '$count arrêts', one: '1 arrêt');
    return '$_temp0';
  }

  @override
  String nextHoliday(String name, String day) {
    return 'Prochain jour férié : $name, $day.';
  }

  @override
  String dataAt(String day, String time) {
    return 'Hors réseau : données du $day à $time.';
  }

  @override
  String contractEndsTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Votre abonnement finit dans $left jours',
      one: 'Votre abonnement finit demain',
      zero: 'Votre abonnement finit aujourd’hui',
    );
    return '$_temp0';
  }

  @override
  String contractEndsText(String name, String day) {
    return '$name, jusqu’au $day compris. Le suivant se vend au guichet.';
  }

  @override
  String fareEndsTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Votre tarif réduit finit dans $left jours',
      one: 'Votre tarif réduit finit demain',
      zero: 'Votre tarif réduit finit aujourd’hui',
    );
    return '$_temp0';
  }

  @override
  String get fareEndedTitle => 'Votre tarif réduit est fini';

  @override
  String fareEndsText(String name, String day) {
    return 'Tarif $name, jusqu’au $day. Apportez un nouveau document au guichet.';
  }

  @override
  String cardEndsText(String day) {
    return 'Elle marche jusqu’au $day. Le guichet la remplacera.';
  }

  @override
  String holidayTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Jour férié dans $left jours',
      one: 'Jour férié demain',
      zero: 'Jour férié aujourd’hui',
    );
    return '$_temp0';
  }

  @override
  String holidayText(String name, String day) {
    return '$name, $day.';
  }

  @override
  String lostOn(String day, String time) {
    return 'Déclarée le $day à $time.';
  }

  @override
  String modeAndStops(String mode, String stops) {
    return '$mode, $stops';
  }
}
