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
  String get dutyStop => 'Où montez-vous ?';

  @override
  String get dutyChangeLine => 'Changer de ligne';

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
  String get readerOff => 'Lecteur éteint';

  @override
  String get readerOffAction => 'L’allumer';

  @override
  String get readerMissing => 'Saisissez le numéro';

  @override
  String get readerForeign => 'Ce n’est pas une carte Janus';

  @override
  String get readerChecking => 'Contrôle en cours…';

  @override
  String get manualOpen => 'Saisir le numéro';

  @override
  String get manualTitle => 'Numéro de la carte';

  @override
  String get manualHint => 'Le numéro écrit au dos : des chiffres et des lettres de A à F.';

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
      'Pas de réseau. La personne continue son trajet. La réponse arrivera dans « Ma journée ».';

  @override
  String get adviceBlocked => 'Cette carte a été déclarée perdue ou volée, ou suspendue par le responsable.';

  @override
  String get adviceOutside => 'L’abonnement ne comprend pas cette ligne.';

  @override
  String get advicePeriod => 'L’abonnement n’est pas valable aujourd’hui.';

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
    return 'Numéro reconnu : … $end. Seule la borne prouve que la carte est authentique.';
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
  String get detailPlace => 'Contrôlée à';

  @override
  String get nextCard => 'Carte suivante';

  @override
  String get makeReport => 'Faire un constat';

  @override
  String get reportDone => 'Constat fait';

  @override
  String get offenceNone => 'Pas d’abonnement valable';

  @override
  String get offenceLine => 'Abonnement valable, mais pas sur cette ligne';

  @override
  String get offenceOther => 'Carte ou titre d’une autre personne';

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
  String get reportWaiting => 'Constat gardé. Il partira avec le réseau.';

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
  String get incidentWaiting => 'Signalement gardé. Il partira avec le réseau.';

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
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: 'signalements', one: 'signalement');
    return '$_temp0';
  }

  @override
  String get dayWaiting => 'Faits sans réseau';

  @override
  String get dayWaitingHint =>
      'Ils partiront quand l’application sera ouverte avec du réseau. Ouvrez-la avant 72 heures.';

  @override
  String get dayList => 'Contrôles envoyés';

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
  String get offlineListNever => 'Hors réseau, et sans liste des cartes bloquées : toute carte est à vérifier.';

  @override
  String get tooOld => 'Trop ancien : plus de 72 heures sans réseau.';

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

    return 'Hors réseau. Liste des cartes bloquées reçue le $dateString à $timeString.';
  }

  @override
  String dataAt(DateTime date, DateTime time) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Hors réseau : données du $dateString à $timeString.';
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
          '$count envois attendent le réseau. Ils restent dans ce téléphone et partiront à votre prochaine connexion ici, avant 72 heures.',
      one: '1 envoi attend le réseau. Il reste dans ce téléphone et partira à votre prochaine connexion ici, avant 72 heures.',
    );
    return '$_temp0';
  }

  @override
  String waitingForOther(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count envois d’une autre personne attendent sa connexion sur ce téléphone.',
      one: '1 envoi d’une autre personne attend sa connexion sur ce téléphone.',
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
  String get stopChoose => 'Changer d’arrêt';

  @override
  String get placeTitle => 'Où êtes-vous ?';

  @override
  String get readerOffHint => 'Le lecteur sans contact du téléphone est coupé. Allumez-le, ou saisissez le numéro.';

  @override
  String get readerMissingHint =>
      'Ce téléphone n’a pas de lecteur sans contact. Le numéro est écrit au dos de la carte.';

  @override
  String get readerForeignHint => 'C’est un téléphone, une carte bancaire ou un passeport.';

  @override
  String get previousCheck => 'Contrôle précédent';

  @override
  String get adviceSlow =>
      'Le réseau est lent. La réponse s’affichera ici, ou dans « Ma journée » si vous passez à la carte suivante.';

  @override
  String get adviceUnreadable =>
      'Le contrôle est enregistré, mais cette version de l’application ne sait pas lire la réponse. Mettez-la à jour.';

  @override
  String adviceEnded(String day) {
    return 'Abonnement fini le $day.';
  }

  @override
  String get adviceNotStarted => 'L’abonnement n’a pas encore commencé.';

  @override
  String adviceProof(String fare) {
    return 'Demandez le justificatif : tarif $fare.';
  }

  @override
  String numberTypedHint(String end) {
    return 'Numéro saisi : … $end. Vérifiez qu’il est bien celui de la carte.';
  }

  @override
  String get offenceChoose => 'Choisissez un motif.';

  @override
  String offenceTitleCard(String end) {
    return 'Constat, carte … $end';
  }

  @override
  String get cancel => 'Annuler';

  @override
  String get daySending => 'Envoi…';

  @override
  String get dayStillOffline => 'Toujours pas de réseau.';

  @override
  String get dayOpen => 'Voir ce contrôle';

  @override
  String checkedAt(DateTime time) {
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Contrôle de $timeString';
  }

  @override
  String offlineWaiting(int count) {
    return 'Hors réseau · $count';
  }

  @override
  String offlineListOld(DateTime date, DateTime time) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Hors réseau. La liste des cartes bloquées date de plus de 24 heures ($dateString à $timeString) : une carte bloquée depuis peut passer pour une carte à vérifier.';
  }

  @override
  String messagesCount(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count nouveaux messages',
      one: '1 nouveau message',
    );
    return '$_temp0';
  }

  @override
  String messageToday(DateTime time, String author) {
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Aujourd’hui à $timeString, $author';
  }

  @override
  String get sound => 'Son à chaque contrôle';

  @override
  String get forgotten => 'Votre responsable vous en donne un autre, valable 72 heures.';

  @override
  String get scanPass => 'Scanner un titre';

  @override
  String get scanHint => 'Placez le code de la personne dans le cadre.';

  @override
  String get scanWrong => 'Ce n’est pas un titre Janus.';

  @override
  String get cameraMissing => 'L’appareil photo de ce téléphone ne répond pas.';

  @override
  String get cameraRefused => 'Permettez l’appareil photo à Janus Contrôle pour lire un titre.';

  @override
  String get openSettings => 'Ouvrir les réglages';

  @override
  String get nextPass => 'Titre suivant';

  @override
  String get verdictPassBlocked => 'Titre bloqué';

  @override
  String get advicePass => 'Comparez la personne avec la photo.';

  @override
  String get advicePassWaiting =>
      'Ce téléphone n’a pas encore reçu de quoi vérifier un titre. La réponse arrivera avec le réseau.';

  @override
  String get advicePassUnreadable => 'Ce code est abîmé ou incomplet. Scannez-le encore.';

  @override
  String get advicePassOrganization => 'Ce titre est celui d’une autre société de transport.';

  @override
  String get advicePassForged => 'Ce titre n’a pas été délivré par la société : il a été fabriqué ou modifié.';

  @override
  String get advicePassBlocked => 'Ce titre a été bloqué, ou installé sur un autre téléphone.';

  @override
  String get advicePassRenew =>
      'Le titre n’a pas été renouvelé depuis deux jours. La personne ouvre son application avec du réseau, puis montre le nouveau code.';

  @override
  String get advicePassDevice => 'Ce code ne vient pas du téléphone de la personne : c’est une copie.';

  @override
  String get advicePassStale =>
      'Ce code date de plus d’une minute, comme une capture d’écran. Demandez à la personne d’ouvrir son application devant vous.';

  @override
  String get advicePassEnded => 'L’abonnement est fini.';

  @override
  String get passShort => 'Titre numérique';

  @override
  String get offenceTitlePass => 'Constat, titre numérique';

  @override
  String get passBirthYear => 'Année de naissance';

  @override
  String get passPhone => 'Titre sur téléphone';

  @override
  String get passPaper => 'Titre imprimé';

  @override
  String get passNoPhoto => 'Sans réseau, la photo ne s’affiche pas.';

  @override
  String get passPhoto => 'Photo du titulaire';

  @override
  String get passShared => 'Le même titre vient d’être contrôlé sur une autre ligne. Comparez bien la photo.';

  @override
  String passSeen(DateTime time) {
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Vous avez déjà contrôlé ce titre à $timeString. Comparez bien la photo.';
  }

  @override
  String get advicePassOffline => 'Vérifiez son nom sur une pièce d’identité.';

  @override
  String get passPlace => 'Contrôlé à';

  @override
  String get advicePassOldList =>
      'Le titre imprimé est bien signé, mais ce téléphone n’a pas reçu la liste des titres bloqués depuis deux jours. Vérifiez une pièce d’identité.';
}
