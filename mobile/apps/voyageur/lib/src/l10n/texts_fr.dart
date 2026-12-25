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
  String get helloAnyone => 'Bonjour';

  @override
  String get cardNumber => 'Numéro';

  @override
  String get cardPersonal => 'Carte personnelle : elle ne se prête pas.';

  @override
  String get cardNone =>
      'Aucune carte n’est à votre nom. Un guichet peut vous en faire une. Sur le site Janus, vous pouvez aussi vous abonner en ligne et voyager avec ce téléphone.';

  @override
  String get cardLostTitle => 'Carte bloquée définitivement';

  @override
  String get cardLostText =>
      'Passez à un guichet avec une pièce d’identité : vos abonnements seront remis sur une nouvelle carte.';

  @override
  String get cardReplaced => 'Votre nouvelle carte est prête.';

  @override
  String get cardStoppedTitle => 'Votre carte est suspendue';

  @override
  String get cardStoppedText => 'Demandez la raison à un guichet : elle peut être remise en service.';

  @override
  String get contractNoneTitle => 'Aucun abonnement en cours';

  @override
  String get contractNoneText => 'Achetez-en un au guichet, avec votre carte.';

  @override
  String get contracts => 'Mes abonnements';

  @override
  String get wholeNetwork => 'Tout le réseau';

  @override
  String get otherCards => 'Mes autres cartes';

  @override
  String get stateUsable => 'En service';

  @override
  String get stateStopped => 'Suspendue';

  @override
  String get stateLost => 'Bloquée définitivement';

  @override
  String get lossOpen => 'J’ai perdu ma carte';

  @override
  String get lossTitle => 'Bloquer votre carte ?';

  @override
  String get lossText =>
      'C’est définitif : même retrouvée, elle ne marchera plus. Vos abonnements seront remis sur une nouvelle carte, au guichet.';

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
  String get lossRefused => 'Vous n’avez pas été reconnu : la carte n’est pas bloquée.';

  @override
  String get lossPassword => 'Ce téléphone ne peut pas vérifier que c’est vous. Saisissez votre mot de passe Janus.';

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
      'Trois jours avant la fin de votre abonnement, puis le dernier jour. Trente jours avant la fin d’un tarif réduit. Le rappel reste sur votre téléphone.';

  @override
  String get notifyRefused =>
      'Android bloque les notifications de Janus. Autorisez-les dans les réglages du téléphone.';

  @override
  String get cardEndsTitle => 'Votre carte arrive à sa date de fin';

  @override
  String get accessScan => 'Scanner le code reçu au guichet';

  @override
  String get accessHint => 'Cadrez le code imprimé sur le papier du guichet.';

  @override
  String get accessWrong => 'Ce code n’est pas un accès Janus.';

  @override
  String get accessNoCamera =>
      'L’appareil photo n’est pas disponible. Recopiez l’identifiant et le mot de passe du papier.';

  @override
  String get accessHelp => 'Pas encore de code ? Demandez-le au guichet, avec votre carte et une pièce d’identité.';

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
    return 'Fini le $day';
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
    return 'À jour à $time. Vos derniers trajets peuvent apparaître plus tard.';
  }

  @override
  String stops(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: '$count arrêts', one: '1 arrêt');
    return '$_temp0';
  }

  @override
  String nextHoliday(String name, String day) {
    return 'Prochain jour férié : $name, $day.';
  }

  @override
  String dataAt(String day, String time) {
    return 'Hors réseau : données du $day à $time.';
  }

  @override
  String contractEndsTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Votre abonnement finit $day',
      one: 'Votre abonnement finit demain',
      zero: 'Votre abonnement finit aujourd’hui',
    );
    return '$_temp0';
  }

  @override
  String contractEndsText(String name, String day) {
    return '$name, jusqu’au $day compris. Renouvelez-le au guichet.';
  }

  @override
  String fareEndsTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Votre tarif réduit finit $day',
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
  String holidayTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'Jour férié $day',
      one: 'Jour férié demain',
      zero: 'Jour férié aujourd’hui',
    );
    return '$_temp0';
  }

  @override
  String holidayText(String name) {
    return '$name. Les abonnements du dimanche servent aussi ce jour-là.';
  }

  @override
  String lostOn(String day, String time) {
    return 'Déclarée le $day à $time.';
  }

  @override
  String modeAndStops(String mode, String stops) {
    return '$mode, $stops';
  }

  @override
  String get cardShowNumber => 'Voir le numéro';

  @override
  String get cardShowFront => 'Voir la carte';

  @override
  String contractLater(String day) {
    return 'Votre abonnement commence le $day.';
  }

  @override
  String get lossPasswordWrong => 'Mot de passe incorrect. Réessayez.';

  @override
  String get lossUsePassword => 'Utiliser mon mot de passe';

  @override
  String get lossUnknown =>
      'Nous ne savons pas encore si votre carte est bloquée : la réponse n’est pas arrivée. Réessayez dès que vous avez du réseau.';

  @override
  String call(String number) {
    return 'Appeler le $number';
  }

  @override
  String get accessRefused =>
      'Android ne laisse pas Janus utiliser l’appareil photo. Autorisez-le, ou recopiez l’identifiant et le mot de passe du papier.';

  @override
  String get openSettings => 'Ouvrir les réglages';

  @override
  String get forgotten => 'Un guichet vous remet un nouveau code, valable 72 heures.';

  @override
  String get suspended => 'Le service est arrêté pour le moment. Adressez-vous à un guichet.';

  @override
  String get contractRenew => 'Renouvelez-le au guichet.';

  @override
  String get fareRenew => 'Apportez un nouveau document au guichet.';

  @override
  String remindersCount(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: '$count rappels', one: '1 rappel');
    return '$_temp0';
  }

  @override
  String get passTitle => 'Mon titre';

  @override
  String get passShow => 'Montrer mon titre';

  @override
  String get passCode => 'Code de votre titre, à montrer au contrôleur';

  @override
  String get passCodeHint => 'Montrez ce code au contrôleur. Il change tout seul : une capture d’écran ne marche pas.';

  @override
  String get passBlocked => 'Ce titre est bloqué. Demandez la raison à un guichet.';

  @override
  String get passElsewhere => 'Ce titre est sur un autre téléphone, ou a été retiré de celui-ci.';

  @override
  String get passTake => 'Utiliser ce téléphone';

  @override
  String get passTakeTitle => 'Installer le titre ici ?';

  @override
  String get passTakeText =>
      'Il ne marchera plus sur l’autre téléphone. Vous pouvez changer trois fois en trente jours.';

  @override
  String get passTooMany => 'Ce titre a changé de téléphone trop souvent. Un guichet peut vous l’imprimer.';

  @override
  String get passRenew =>
      'Votre titre doit être renouvelé. Reliez le téléphone au réseau : cela prend une seconde, et vaut deux jours.';

  @override
  String get passRenewNow => 'Renouveler';

  @override
  String passEndsText(String name, String day) {
    return '$name vaut jusqu’au $day. Renouvelez-le sur le site Janus.';
  }

  @override
  String get passBuyAgain => 'Renouvelez-le sur le site Janus.';

  @override
  String get boardOpen => 'Je monte dans un bus';

  @override
  String get boardScan => 'Scanner l’autocollant du bus';

  @override
  String get boardHint => 'L’autocollant est près de la porte.';

  @override
  String get boardWrong => 'Ce n’est pas l’autocollant d’un bus Janus.';

  @override
  String get boardWhy => 'Votre passage aide à mieux répartir les bus. Il ne coûte rien.';

  @override
  String boardDone(String bus, String time) {
    return 'Montée notée à $time, bus $bus.';
  }

  @override
  String boardWaiting(String bus, String time) {
    return 'Montée notée à $time, bus $bus. Elle partira avec le réseau.';
  }

  @override
  String get boardUnknown => 'Ce bus n’est pas connu du réseau. Votre titre reste valable.';

  @override
  String get boardRefused => 'La montée n’a pas pu être notée. Votre titre reste valable.';

  @override
  String get cameraRefused => 'Permettez l’appareil photo à Janus dans les réglages d’Android.';

  @override
  String get cameraMissing => 'L’appareil photo de ce téléphone ne répond pas.';
}
