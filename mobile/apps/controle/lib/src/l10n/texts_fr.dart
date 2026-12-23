// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'texts.dart';

// ignore_for_file: type=lint

/// The translations for French (`fr`).
class TextsFr extends Texts {
  TextsFr([String locale = 'fr']) : super(locale);

  @override
  String get appName => 'Janus Contrôle';

  @override
  String get tabCheck => 'Contrôler';

  @override
  String get tabDay => 'Ma journée';

  @override
  String get tabReport => 'Signaler';

  @override
  String get tabMessages => 'Messages';

  @override
  String get account => 'Mon compte';

  @override
  String get dutyTitle => 'Commencer le service';

  @override
  String get dutyLine => 'Votre ligne';

  @override
  String get dutyStop => 'Où montez-vous ?';

  @override
  String get dutyStart => 'Commencer';

  @override
  String get dutyChangeLine => 'Changer de ligne';

  @override
  String get dutyEnd => 'Finir le service';

  @override
  String get dutyNoLine => 'Aucune ligne n’est en service aujourd’hui.';

  @override
  String get stopPrevious => 'Arrêt précédent';

  @override
  String get stopNext => 'Arrêt suivant';

  @override
  String get readerReady => 'Approchez une carte';

  @override
  String get readerHint => 'Posez-la au dos du téléphone et gardez-la une seconde.';

  @override
  String get readerOff => 'Le lecteur sans contact est éteint.';

  @override
  String get readerOffAction => 'L’allumer dans les réglages';

  @override
  String get readerMissing => 'Ce téléphone n’a pas de lecteur sans contact. Saisissez le numéro écrit sur la carte.';

  @override
  String get readerForeign => 'Ce n’est pas une carte Janus : c’est un téléphone, une carte bancaire ou un passeport.';

  @override
  String get readerChecking => 'Contrôle en cours…';

  @override
  String get manualOpen => 'Saisir le numéro';

  @override
  String get manualTitle => 'Numéro de la carte';

  @override
  String get manualHint => 'Le numéro écrit au dos : des chiffres et des lettres de A à F.';

  @override
  String get manualInvalid => 'Un numéro compte de 8 à 20 caractères, chiffres et lettres de A à F.';

  @override
  String get manualCheck => 'Contrôler';

  @override
  String get demoTitle => 'Cartes de démonstration';

  @override
  String get demoRunning => 'Abonnement en cours';

  @override
  String get demoEnded => 'Abonnement fini';

  @override
  String get demoBlocked => 'Carte bloquée';

  @override
  String get demoNone => 'Aucune carte de démonstration sur ce serveur.';

  @override
  String get verdictValid => 'En règle';

  @override
  String get verdictInvalid => 'Pas en règle';

  @override
  String get verdictBlocked => 'Carte bloquée';

  @override
  String get verdictUnverified => 'À vérifier';

  @override
  String get verdictRefused => 'Contrôle non enregistré';

  @override
  String get adviceValid => 'La personne peut voyager.';

  @override
  String get adviceUnverified =>
      'Pas de réseau : seul le serveur peut répondre. Le contrôle est gardé, sa réponse arrivera dans « Ma journée ».';

  @override
  String get adviceBlocked => 'Cette carte a été déclarée perdue ou volée, ou arrêtée par le responsable.';

  @override
  String get adviceOutside => 'L’abonnement ne comprend pas cette ligne.';

  @override
  String get advicePeriod => 'L’abonnement est fini, ou il n’a pas encore commencé.';

  @override
  String get adviceProfile => 'Le tarif réduit de cette carte est arrivé à sa fin.';

  @override
  String get adviceNone => 'Il n’y a pas d’abonnement sur cette carte.';

  @override
  String get adviceDay => 'L’abonnement ne sert que les dimanches et les jours fériés.';

  @override
  String get adviceExpired => 'La carte a dépassé sa date de fin.';

  @override
  String get adviceUnknown => 'Ce numéro n’est pas celui d’une carte de la société.';

  @override
  String get adviceOther => 'Cette carte ne donne pas accès au réseau.';

  @override
  String numberReadHint(String end) {
    return 'Numéro reconnu : … $end. Le téléphone ne prouve pas que la carte est authentique.';
  }

  @override
  String get detailTitle => 'Abonnement';

  @override
  String get detailEnd => 'Dernier jour';

  @override
  String get detailProfile => 'Tarif';

  @override
  String get detailPassage => 'Dernier passage';

  @override
  String get detailNoPassage => 'Aucun passage reçu aujourd’hui';

  @override
  String get detailCard => 'Carte';

  @override
  String get detailPlace => 'Contrôlée à';

  @override
  String get profileCheck => 'Tarif réduit : demandez le justificatif.';

  @override
  String get nextCard => 'Carte suivante';

  @override
  String get makeReport => 'Faire un constat';

  @override
  String get reportDone => 'Constat fait';

  @override
  String get offenceTitle => 'Constat';

  @override
  String get offenceNone => 'Pas de titre valable';

  @override
  String get offenceLine => 'Titre valable, mais pas sur cette ligne';

  @override
  String get offenceOther => 'Carte d’une autre personne';

  @override
  String get offenceDocument => 'Document absent pour un tarif réduit';

  @override
  String get noteLabel => 'Note (facultative)';

  @override
  String get noteRequired => 'Décrivez l’incident';

  @override
  String get noteHelp => 'Ni nom, ni numéro de téléphone.';

  @override
  String get noteMissing => 'Écrivez une note courte.';

  @override
  String get send => 'Envoyer';

  @override
  String get sending => 'Envoi…';

  @override
  String get reportSent => 'Constat envoyé.';

  @override
  String get reportWaiting => 'Constat gardé : il partira dès que le réseau revient.';

  @override
  String get incidentTitle => 'Signaler un incident';

  @override
  String get incidentDown => 'La borne ne répond pas';

  @override
  String get incidentDamaged => 'La borne est abîmée';

  @override
  String get incidentScreen => 'L’écran est illisible';

  @override
  String get incidentOther => 'Autre incident';

  @override
  String get incidentWhere => 'Lieu';

  @override
  String get incidentLineOnly => 'Toute la ligne';

  @override
  String get incidentSent => 'Signalement envoyé au responsable.';

  @override
  String get incidentWaiting => 'Signalement gardé : il partira dès que le réseau revient.';

  @override
  String get incidentNeedsPlace => 'Commencez votre service pour indiquer la ligne.';

  @override
  String get reportRefused => 'Ce contrôle a déjà son constat, ou le serveur l’a refusé.';

  @override
  String get dayNone => 'Aucun contrôle pour le moment.';

  @override
  String dayChecks(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: 'contrôles', one: 'contrôle');
    return '$_temp0';
  }

  @override
  String get dayInvalid => 'pas en règle';

  @override
  String dayReports(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: 'envois', one: 'envoi');
    return '$_temp0';
  }

  @override
  String get dayWaiting => 'Contrôles faits sans réseau';

  @override
  String get dayWaitingHint => 'Ils partiront seuls dès que le réseau revient. Vous pouvez fermer l’application.';

  @override
  String get dayList => 'Reçus par le serveur';

  @override
  String get dayReported => 'constat fait';

  @override
  String get daySendNow => 'Envoyer maintenant';

  @override
  String get dayStateWaiting => 'En attente d’envoi';

  @override
  String get messagesNone => 'Aucun message ces 30 derniers jours.';

  @override
  String get messagesNew => 'Nouveau';

  @override
  String get offline => 'Hors réseau';

  @override
  String get offlineListNever =>
      'Hors réseau, et la liste des cartes bloquées n’est jamais arrivée : toute carte est à vérifier.';

  @override
  String get dataOld => 'Hors réseau : données du téléphone.';

  @override
  String get signOutWaitingTitle => 'Des contrôles ne sont pas partis';

  @override
  String get signOutStay => 'Rester connecté';

  @override
  String get signOutLeave => 'Se déconnecter quand même';

  @override
  String get tooOld => 'Trop ancien : plus de 72 heures sans réseau.';

  @override
  String get today => 'Aujourd’hui';

  @override
  String waiting(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: '$count en attente', one: '1 en attente');
    return '$_temp0';
  }

  @override
  String offlineList(DateTime date, DateTime time) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Hors réseau. Cartes bloquées connues le $dateString à $timeString.';
  }

  @override
  String dataAt(DateTime date, DateTime time) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Hors réseau : données du $dateString à $timeString.';
  }

  @override
  String checkTime(DateTime time, String stop) {
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return '$timeString, $stop';
  }

  @override
  String cardEnd(String end) {
    return 'Carte … $end';
  }

  @override
  String passageAt(DateTime time, String line, String stop) {
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return '$timeString, ligne $line, $stop';
  }

  @override
  String signOutWaiting(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other:
          '$count contrôles attendent le réseau. Ils restent dans ce téléphone et partiront à votre prochaine connexion ici.',
      one: '1 contrôle attend le réseau. Il reste dans ce téléphone et partira à votre prochaine connexion ici.',
    );
    return '$_temp0';
  }

  @override
  String waitingForOther(int count, String login) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count envois de $login attendent sa connexion sur ce téléphone.',
      one: '1 envoi de $login attend sa connexion sur ce téléphone.',
    );
    return '$_temp0';
  }

  @override
  String stopOf(int index, int count) {
    return 'Arrêt $index sur $count';
  }

  @override
  String lineName(String code) {
    return 'Ligne $code';
  }

  @override
  String messageBy(DateTime date, DateTime time, String author) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return '$dateString à $timeString, $author';
  }

  @override
  String checkError(String code) {
    return 'Le serveur a refusé ce contrôle ($code).';
  }

  @override
  String dayDate(DateTime date) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMMMMEEEEd(localeName);
    final String dateString = dateDateFormat.format(date);

    return '$dateString';
  }
}
