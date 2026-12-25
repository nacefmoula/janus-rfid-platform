import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:material_ui/material_ui.dart' show GlobalMaterialLocalizations;
import 'package:intl/intl.dart' as intl;

import 'texts_fr.dart';

// ignore_for_file: type=lint

/// Callers can lookup localized strings with an instance of Texts
/// returned by `Texts.of(context)`.
///
/// Applications need to include `Texts.delegate()` in their app's
/// `localizationDelegates` list, and the locales they support in the app's
/// `supportedLocales` list. For example:
///
/// ```dart
/// import 'l10n/texts.dart';
///
/// return MaterialApp(
///   localizationsDelegates: Texts.localizationsDelegates,
///   supportedLocales: Texts.supportedLocales,
///   home: MyApplicationHome(),
/// );
/// ```
///
/// ## Update pubspec.yaml
///
/// Please make sure to update your pubspec.yaml to include the following
/// packages:
///
/// ```yaml
/// dependencies:
///   # Internationalization support.
///   flutter_localizations:
///     sdk: flutter
///   intl: any # Use the pinned version from flutter_localizations
///
///   # Rest of dependencies
/// ```
///
/// ## iOS Applications
///
/// iOS applications define key application metadata, including supported
/// locales, in an Info.plist file that is built into the application bundle.
/// To configure the locales supported by your app, you’ll need to edit this
/// file.
///
/// First, open your project’s ios/Runner.xcworkspace Xcode workspace file.
/// Then, in the Project Navigator, open the Info.plist file under the Runner
/// project’s Runner folder.
///
/// Next, select the Information Property List item, select Add Item from the
/// Editor menu, then select Localizations from the pop-up menu.
///
/// Select and expand the newly-created Localizations item then, for each
/// locale your application supports, add a new item and select the locale
/// you wish to add from the pop-up menu in the Value field. This list should
/// be consistent with the languages listed in the Texts.supportedLocales
/// property.
abstract class Texts {
  Texts(String locale) : localeName = intl.Intl.canonicalizedLocale(locale.toString());

  final String localeName;

  static Texts of(BuildContext context) {
    return Localizations.of<Texts>(context, Texts)!;
  }

  static const LocalizationsDelegate<Texts> delegate = _TextsDelegate();

  /// A list of this localizations delegate along with the default localizations
  /// delegates.
  ///
  /// Returns a list of localizations delegates containing this delegate along with
  /// GlobalMaterialLocalizations.delegates.
  ///
  /// Additional delegates can be added by appending to this list in
  /// MaterialApp. This list does not have to be used at all if a custom list
  /// of delegates is preferred or required.
  static const List<LocalizationsDelegate<dynamic>> localizationsDelegates = <LocalizationsDelegate<dynamic>>[
    delegate,
    ...GlobalMaterialLocalizations.delegates,
  ];

  /// A list of this localizations delegate's supported locales.
  static const List<Locale> supportedLocales = <Locale>[Locale('fr')];

  /// No description provided for @appName.
  ///
  /// In fr, this message translates to:
  /// **'Janus Contrôle'**
  String get appName;

  /// No description provided for @tabCheck.
  ///
  /// In fr, this message translates to:
  /// **'Contrôler'**
  String get tabCheck;

  /// No description provided for @tabDay.
  ///
  /// In fr, this message translates to:
  /// **'Ma journée'**
  String get tabDay;

  /// No description provided for @tabReport.
  ///
  /// In fr, this message translates to:
  /// **'Signaler'**
  String get tabReport;

  /// No description provided for @tabMessages.
  ///
  /// In fr, this message translates to:
  /// **'Messages'**
  String get tabMessages;

  /// No description provided for @account.
  ///
  /// In fr, this message translates to:
  /// **'Mon compte'**
  String get account;

  /// No description provided for @dutyTitle.
  ///
  /// In fr, this message translates to:
  /// **'Commencer le service'**
  String get dutyTitle;

  /// No description provided for @dutyLine.
  ///
  /// In fr, this message translates to:
  /// **'Votre ligne'**
  String get dutyLine;

  /// No description provided for @dutyStop.
  ///
  /// In fr, this message translates to:
  /// **'Où montez-vous ?'**
  String get dutyStop;

  /// No description provided for @dutyChangeLine.
  ///
  /// In fr, this message translates to:
  /// **'Changer de ligne'**
  String get dutyChangeLine;

  /// No description provided for @dutyNoLine.
  ///
  /// In fr, this message translates to:
  /// **'Aucune ligne n’est en service aujourd’hui.'**
  String get dutyNoLine;

  /// No description provided for @stopPrevious.
  ///
  /// In fr, this message translates to:
  /// **'Arrêt précédent'**
  String get stopPrevious;

  /// No description provided for @stopNext.
  ///
  /// In fr, this message translates to:
  /// **'Arrêt suivant'**
  String get stopNext;

  /// No description provided for @readerReady.
  ///
  /// In fr, this message translates to:
  /// **'Approchez une carte'**
  String get readerReady;

  /// No description provided for @readerHint.
  ///
  /// In fr, this message translates to:
  /// **'Posez-la au dos du téléphone et gardez-la une seconde.'**
  String get readerHint;

  /// No description provided for @readerOff.
  ///
  /// In fr, this message translates to:
  /// **'Lecteur éteint'**
  String get readerOff;

  /// No description provided for @readerOffAction.
  ///
  /// In fr, this message translates to:
  /// **'L’allumer'**
  String get readerOffAction;

  /// No description provided for @readerMissing.
  ///
  /// In fr, this message translates to:
  /// **'Saisissez le numéro'**
  String get readerMissing;

  /// No description provided for @readerForeign.
  ///
  /// In fr, this message translates to:
  /// **'Ce n’est pas une carte Janus'**
  String get readerForeign;

  /// No description provided for @readerChecking.
  ///
  /// In fr, this message translates to:
  /// **'Contrôle en cours…'**
  String get readerChecking;

  /// No description provided for @manualOpen.
  ///
  /// In fr, this message translates to:
  /// **'Saisir le numéro'**
  String get manualOpen;

  /// No description provided for @manualTitle.
  ///
  /// In fr, this message translates to:
  /// **'Numéro de la carte'**
  String get manualTitle;

  /// No description provided for @manualHint.
  ///
  /// In fr, this message translates to:
  /// **'Le numéro écrit au dos : des chiffres et des lettres de A à F.'**
  String get manualHint;

  /// No description provided for @manualInvalid.
  ///
  /// In fr, this message translates to:
  /// **'Un numéro compte de 8 à 20 caractères, chiffres et lettres de A à F.'**
  String get manualInvalid;

  /// No description provided for @manualCheck.
  ///
  /// In fr, this message translates to:
  /// **'Contrôler'**
  String get manualCheck;

  /// No description provided for @demoTitle.
  ///
  /// In fr, this message translates to:
  /// **'Cartes de démonstration'**
  String get demoTitle;

  /// No description provided for @demoRunning.
  ///
  /// In fr, this message translates to:
  /// **'Abonnement en cours'**
  String get demoRunning;

  /// No description provided for @demoEnded.
  ///
  /// In fr, this message translates to:
  /// **'Abonnement fini'**
  String get demoEnded;

  /// No description provided for @demoBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Carte bloquée'**
  String get demoBlocked;

  /// No description provided for @demoNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucune carte de démonstration sur ce serveur.'**
  String get demoNone;

  /// No description provided for @verdictValid.
  ///
  /// In fr, this message translates to:
  /// **'En règle'**
  String get verdictValid;

  /// No description provided for @verdictInvalid.
  ///
  /// In fr, this message translates to:
  /// **'Pas en règle'**
  String get verdictInvalid;

  /// No description provided for @verdictBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Carte bloquée'**
  String get verdictBlocked;

  /// No description provided for @verdictUnverified.
  ///
  /// In fr, this message translates to:
  /// **'À vérifier'**
  String get verdictUnverified;

  /// No description provided for @verdictRefused.
  ///
  /// In fr, this message translates to:
  /// **'Contrôle non enregistré'**
  String get verdictRefused;

  /// No description provided for @adviceValid.
  ///
  /// In fr, this message translates to:
  /// **'La personne peut voyager.'**
  String get adviceValid;

  /// No description provided for @adviceUnverified.
  ///
  /// In fr, this message translates to:
  /// **'Pas de réseau. La personne continue son trajet. La réponse arrivera dans « Ma journée ».'**
  String get adviceUnverified;

  /// No description provided for @adviceBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Cette carte a été déclarée perdue ou volée, ou suspendue par le responsable.'**
  String get adviceBlocked;

  /// No description provided for @adviceOutside.
  ///
  /// In fr, this message translates to:
  /// **'L’abonnement ne comprend pas cette ligne.'**
  String get adviceOutside;

  /// No description provided for @advicePeriod.
  ///
  /// In fr, this message translates to:
  /// **'L’abonnement n’est pas valable aujourd’hui.'**
  String get advicePeriod;

  /// No description provided for @adviceProfile.
  ///
  /// In fr, this message translates to:
  /// **'Le tarif réduit de cette carte est arrivé à sa fin.'**
  String get adviceProfile;

  /// No description provided for @adviceNone.
  ///
  /// In fr, this message translates to:
  /// **'Il n’y a pas d’abonnement sur cette carte.'**
  String get adviceNone;

  /// No description provided for @adviceDay.
  ///
  /// In fr, this message translates to:
  /// **'L’abonnement ne sert que les dimanches et les jours fériés.'**
  String get adviceDay;

  /// No description provided for @adviceExpired.
  ///
  /// In fr, this message translates to:
  /// **'La carte a dépassé sa date de fin.'**
  String get adviceExpired;

  /// No description provided for @adviceUnknown.
  ///
  /// In fr, this message translates to:
  /// **'Ce numéro n’est pas celui d’une carte de la société.'**
  String get adviceUnknown;

  /// No description provided for @adviceOther.
  ///
  /// In fr, this message translates to:
  /// **'Cette carte ne donne pas accès au réseau.'**
  String get adviceOther;

  /// No description provided for @numberReadHint.
  ///
  /// In fr, this message translates to:
  /// **'Numéro reconnu : … {end}. Seule la borne prouve que la carte est authentique.'**
  String numberReadHint(String end);

  /// No description provided for @detailTitle.
  ///
  /// In fr, this message translates to:
  /// **'Abonnement'**
  String get detailTitle;

  /// No description provided for @detailEnd.
  ///
  /// In fr, this message translates to:
  /// **'Dernier jour'**
  String get detailEnd;

  /// No description provided for @detailProfile.
  ///
  /// In fr, this message translates to:
  /// **'Tarif'**
  String get detailProfile;

  /// No description provided for @detailPassage.
  ///
  /// In fr, this message translates to:
  /// **'Dernier passage'**
  String get detailPassage;

  /// No description provided for @detailNoPassage.
  ///
  /// In fr, this message translates to:
  /// **'Aucun passage reçu aujourd’hui'**
  String get detailNoPassage;

  /// No description provided for @detailPlace.
  ///
  /// In fr, this message translates to:
  /// **'Contrôlée à'**
  String get detailPlace;

  /// No description provided for @nextCard.
  ///
  /// In fr, this message translates to:
  /// **'Carte suivante'**
  String get nextCard;

  /// No description provided for @makeReport.
  ///
  /// In fr, this message translates to:
  /// **'Faire un constat'**
  String get makeReport;

  /// No description provided for @reportDone.
  ///
  /// In fr, this message translates to:
  /// **'Constat fait'**
  String get reportDone;

  /// No description provided for @offenceNone.
  ///
  /// In fr, this message translates to:
  /// **'Pas d’abonnement valable'**
  String get offenceNone;

  /// No description provided for @offenceLine.
  ///
  /// In fr, this message translates to:
  /// **'Abonnement valable, mais pas sur cette ligne'**
  String get offenceLine;

  /// No description provided for @offenceOther.
  ///
  /// In fr, this message translates to:
  /// **'Carte ou titre d’une autre personne'**
  String get offenceOther;

  /// No description provided for @offenceDocument.
  ///
  /// In fr, this message translates to:
  /// **'Document absent pour un tarif réduit'**
  String get offenceDocument;

  /// No description provided for @noteLabel.
  ///
  /// In fr, this message translates to:
  /// **'Note (facultative)'**
  String get noteLabel;

  /// No description provided for @noteRequired.
  ///
  /// In fr, this message translates to:
  /// **'Décrivez l’incident'**
  String get noteRequired;

  /// No description provided for @noteHelp.
  ///
  /// In fr, this message translates to:
  /// **'Ni nom, ni numéro de téléphone.'**
  String get noteHelp;

  /// No description provided for @noteMissing.
  ///
  /// In fr, this message translates to:
  /// **'Écrivez une note courte.'**
  String get noteMissing;

  /// No description provided for @send.
  ///
  /// In fr, this message translates to:
  /// **'Envoyer'**
  String get send;

  /// No description provided for @sending.
  ///
  /// In fr, this message translates to:
  /// **'Envoi…'**
  String get sending;

  /// No description provided for @reportSent.
  ///
  /// In fr, this message translates to:
  /// **'Constat envoyé.'**
  String get reportSent;

  /// No description provided for @reportWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Constat gardé. Il partira avec le réseau.'**
  String get reportWaiting;

  /// No description provided for @incidentTitle.
  ///
  /// In fr, this message translates to:
  /// **'Signaler un incident'**
  String get incidentTitle;

  /// No description provided for @incidentDown.
  ///
  /// In fr, this message translates to:
  /// **'La borne ne répond pas'**
  String get incidentDown;

  /// No description provided for @incidentDamaged.
  ///
  /// In fr, this message translates to:
  /// **'La borne est abîmée'**
  String get incidentDamaged;

  /// No description provided for @incidentScreen.
  ///
  /// In fr, this message translates to:
  /// **'L’écran est illisible'**
  String get incidentScreen;

  /// No description provided for @incidentOther.
  ///
  /// In fr, this message translates to:
  /// **'Autre incident'**
  String get incidentOther;

  /// No description provided for @incidentWhere.
  ///
  /// In fr, this message translates to:
  /// **'Lieu'**
  String get incidentWhere;

  /// No description provided for @incidentLineOnly.
  ///
  /// In fr, this message translates to:
  /// **'Toute la ligne'**
  String get incidentLineOnly;

  /// No description provided for @incidentSent.
  ///
  /// In fr, this message translates to:
  /// **'Signalement envoyé au responsable.'**
  String get incidentSent;

  /// No description provided for @incidentWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Signalement gardé. Il partira avec le réseau.'**
  String get incidentWaiting;

  /// No description provided for @incidentNeedsPlace.
  ///
  /// In fr, this message translates to:
  /// **'Commencez votre service pour indiquer la ligne.'**
  String get incidentNeedsPlace;

  /// No description provided for @reportRefused.
  ///
  /// In fr, this message translates to:
  /// **'Ce contrôle a déjà son constat, ou le serveur l’a refusé.'**
  String get reportRefused;

  /// No description provided for @dayNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucun contrôle pour le moment.'**
  String get dayNone;

  /// No description provided for @dayChecks.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{contrôle} other{contrôles}}'**
  String dayChecks(int count);

  /// No description provided for @dayInvalid.
  ///
  /// In fr, this message translates to:
  /// **'pas en règle'**
  String get dayInvalid;

  /// No description provided for @dayReports.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{signalement} other{signalements}}'**
  String dayReports(int count);

  /// No description provided for @dayWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Faits sans réseau'**
  String get dayWaiting;

  /// No description provided for @dayWaitingHint.
  ///
  /// In fr, this message translates to:
  /// **'Ils partiront quand l’application sera ouverte avec du réseau. Ouvrez-la avant 72 heures.'**
  String get dayWaitingHint;

  /// No description provided for @dayList.
  ///
  /// In fr, this message translates to:
  /// **'Contrôles envoyés'**
  String get dayList;

  /// No description provided for @dayReported.
  ///
  /// In fr, this message translates to:
  /// **'constat fait'**
  String get dayReported;

  /// No description provided for @daySendNow.
  ///
  /// In fr, this message translates to:
  /// **'Envoyer maintenant'**
  String get daySendNow;

  /// No description provided for @dayStateWaiting.
  ///
  /// In fr, this message translates to:
  /// **'En attente d’envoi'**
  String get dayStateWaiting;

  /// No description provided for @messagesNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucun message ces 30 derniers jours.'**
  String get messagesNone;

  /// No description provided for @messagesNew.
  ///
  /// In fr, this message translates to:
  /// **'Nouveau'**
  String get messagesNew;

  /// No description provided for @offline.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau'**
  String get offline;

  /// No description provided for @offlineListNever.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau, et sans liste des cartes bloquées : toute carte est à vérifier.'**
  String get offlineListNever;

  /// No description provided for @tooOld.
  ///
  /// In fr, this message translates to:
  /// **'Trop ancien : plus de 72 heures sans réseau.'**
  String get tooOld;

  /// No description provided for @waiting.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 en attente} other{{count} en attente}}'**
  String waiting(int count);

  /// No description provided for @offlineList.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau. Liste des cartes bloquées reçue le {date} à {time}.'**
  String offlineList(DateTime date, DateTime time);

  /// No description provided for @dataAt.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau : données du {date} à {time}.'**
  String dataAt(DateTime date, DateTime time);

  /// No description provided for @checkTime.
  ///
  /// In fr, this message translates to:
  /// **'{time}, {stop}'**
  String checkTime(DateTime time, String stop);

  /// No description provided for @cardEnd.
  ///
  /// In fr, this message translates to:
  /// **'Carte … {end}'**
  String cardEnd(String end);

  /// No description provided for @passageAt.
  ///
  /// In fr, this message translates to:
  /// **'{time}, ligne {line}, {stop}'**
  String passageAt(DateTime time, String line, String stop);

  /// No description provided for @signOutWaiting.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 envoi attend le réseau. Il reste dans ce téléphone et partira à votre prochaine connexion ici, avant 72 heures.} other{{count} envois attendent le réseau. Ils restent dans ce téléphone et partiront à votre prochaine connexion ici, avant 72 heures.}}'**
  String signOutWaiting(int count);

  /// No description provided for @waitingForOther.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 envoi d’une autre personne attend sa connexion sur ce téléphone.} other{{count} envois d’une autre personne attendent sa connexion sur ce téléphone.}}'**
  String waitingForOther(int count);

  /// No description provided for @stopOf.
  ///
  /// In fr, this message translates to:
  /// **'Arrêt {index} sur {count}'**
  String stopOf(int index, int count);

  /// No description provided for @lineName.
  ///
  /// In fr, this message translates to:
  /// **'Ligne {code}'**
  String lineName(String code);

  /// No description provided for @messageBy.
  ///
  /// In fr, this message translates to:
  /// **'{date} à {time}, {author}'**
  String messageBy(DateTime date, DateTime time, String author);

  /// No description provided for @checkError.
  ///
  /// In fr, this message translates to:
  /// **'Le serveur a refusé ce contrôle ({code}).'**
  String checkError(String code);

  /// No description provided for @stopChoose.
  ///
  /// In fr, this message translates to:
  /// **'Changer d’arrêt'**
  String get stopChoose;

  /// No description provided for @placeTitle.
  ///
  /// In fr, this message translates to:
  /// **'Où êtes-vous ?'**
  String get placeTitle;

  /// No description provided for @readerOffHint.
  ///
  /// In fr, this message translates to:
  /// **'Le lecteur sans contact du téléphone est coupé. Allumez-le, ou saisissez le numéro.'**
  String get readerOffHint;

  /// No description provided for @readerMissingHint.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone n’a pas de lecteur sans contact. Le numéro est écrit au dos de la carte.'**
  String get readerMissingHint;

  /// No description provided for @readerForeignHint.
  ///
  /// In fr, this message translates to:
  /// **'C’est un téléphone, une carte bancaire ou un passeport.'**
  String get readerForeignHint;

  /// No description provided for @previousCheck.
  ///
  /// In fr, this message translates to:
  /// **'Contrôle précédent'**
  String get previousCheck;

  /// No description provided for @adviceSlow.
  ///
  /// In fr, this message translates to:
  /// **'Le réseau est lent. La réponse s’affichera ici, ou dans « Ma journée » si vous passez à la carte suivante.'**
  String get adviceSlow;

  /// No description provided for @adviceUnreadable.
  ///
  /// In fr, this message translates to:
  /// **'Le contrôle est enregistré, mais cette version de l’application ne sait pas lire la réponse. Mettez-la à jour.'**
  String get adviceUnreadable;

  /// No description provided for @adviceEnded.
  ///
  /// In fr, this message translates to:
  /// **'Abonnement fini le {day}.'**
  String adviceEnded(String day);

  /// No description provided for @adviceNotStarted.
  ///
  /// In fr, this message translates to:
  /// **'L’abonnement n’a pas encore commencé.'**
  String get adviceNotStarted;

  /// No description provided for @adviceProof.
  ///
  /// In fr, this message translates to:
  /// **'Demandez le justificatif : tarif {fare}.'**
  String adviceProof(String fare);

  /// No description provided for @numberTypedHint.
  ///
  /// In fr, this message translates to:
  /// **'Numéro saisi : … {end}. Vérifiez qu’il est bien celui de la carte.'**
  String numberTypedHint(String end);

  /// No description provided for @offenceChoose.
  ///
  /// In fr, this message translates to:
  /// **'Choisissez un motif.'**
  String get offenceChoose;

  /// No description provided for @offenceTitleCard.
  ///
  /// In fr, this message translates to:
  /// **'Constat, carte … {end}'**
  String offenceTitleCard(String end);

  /// No description provided for @cancel.
  ///
  /// In fr, this message translates to:
  /// **'Annuler'**
  String get cancel;

  /// No description provided for @daySending.
  ///
  /// In fr, this message translates to:
  /// **'Envoi…'**
  String get daySending;

  /// No description provided for @dayStillOffline.
  ///
  /// In fr, this message translates to:
  /// **'Toujours pas de réseau.'**
  String get dayStillOffline;

  /// No description provided for @dayOpen.
  ///
  /// In fr, this message translates to:
  /// **'Voir ce contrôle'**
  String get dayOpen;

  /// No description provided for @checkedAt.
  ///
  /// In fr, this message translates to:
  /// **'Contrôle de {time}'**
  String checkedAt(DateTime time);

  /// No description provided for @offlineWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau · {count}'**
  String offlineWaiting(int count);

  /// No description provided for @offlineListOld.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau. La liste des cartes bloquées date de plus de 24 heures ({date} à {time}) : une carte bloquée depuis peut passer pour une carte à vérifier.'**
  String offlineListOld(DateTime date, DateTime time);

  /// No description provided for @messagesCount.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 nouveau message} other{{count} nouveaux messages}}'**
  String messagesCount(int count);

  /// No description provided for @messageToday.
  ///
  /// In fr, this message translates to:
  /// **'Aujourd’hui à {time}, {author}'**
  String messageToday(DateTime time, String author);

  /// No description provided for @sound.
  ///
  /// In fr, this message translates to:
  /// **'Son à chaque contrôle'**
  String get sound;

  /// No description provided for @forgotten.
  ///
  /// In fr, this message translates to:
  /// **'Votre responsable vous en donne un autre, valable 72 heures.'**
  String get forgotten;

  /// No description provided for @scanPass.
  ///
  /// In fr, this message translates to:
  /// **'Scanner un titre'**
  String get scanPass;

  /// No description provided for @scanHint.
  ///
  /// In fr, this message translates to:
  /// **'Placez le code de la personne dans le cadre.'**
  String get scanHint;

  /// No description provided for @scanWrong.
  ///
  /// In fr, this message translates to:
  /// **'Ce n’est pas un titre Janus.'**
  String get scanWrong;

  /// No description provided for @cameraMissing.
  ///
  /// In fr, this message translates to:
  /// **'L’appareil photo de ce téléphone ne répond pas.'**
  String get cameraMissing;

  /// No description provided for @cameraRefused.
  ///
  /// In fr, this message translates to:
  /// **'Permettez l’appareil photo à Janus Contrôle pour lire un titre.'**
  String get cameraRefused;

  /// No description provided for @openSettings.
  ///
  /// In fr, this message translates to:
  /// **'Ouvrir les réglages'**
  String get openSettings;

  /// No description provided for @nextPass.
  ///
  /// In fr, this message translates to:
  /// **'Titre suivant'**
  String get nextPass;

  /// No description provided for @verdictPassBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Titre bloqué'**
  String get verdictPassBlocked;

  /// No description provided for @advicePass.
  ///
  /// In fr, this message translates to:
  /// **'Comparez la personne avec la photo.'**
  String get advicePass;

  /// No description provided for @advicePassWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone n’a pas encore reçu de quoi vérifier un titre. La réponse arrivera avec le réseau.'**
  String get advicePassWaiting;

  /// No description provided for @advicePassUnreadable.
  ///
  /// In fr, this message translates to:
  /// **'Ce code est abîmé ou incomplet. Scannez-le encore.'**
  String get advicePassUnreadable;

  /// No description provided for @advicePassOrganization.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre est celui d’une autre société de transport.'**
  String get advicePassOrganization;

  /// No description provided for @advicePassForged.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre n’a pas été délivré par la société : il a été fabriqué ou modifié.'**
  String get advicePassForged;

  /// No description provided for @advicePassBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre a été bloqué, ou installé sur un autre téléphone.'**
  String get advicePassBlocked;

  /// No description provided for @advicePassRenew.
  ///
  /// In fr, this message translates to:
  /// **'Le titre n’a pas été renouvelé depuis deux jours. La personne ouvre son application avec du réseau, puis montre le nouveau code.'**
  String get advicePassRenew;

  /// No description provided for @advicePassDevice.
  ///
  /// In fr, this message translates to:
  /// **'Ce code ne vient pas du téléphone de la personne : c’est une copie.'**
  String get advicePassDevice;

  /// No description provided for @advicePassStale.
  ///
  /// In fr, this message translates to:
  /// **'Ce code date de plus d’une minute, comme une capture d’écran. Demandez à la personne d’ouvrir son application devant vous.'**
  String get advicePassStale;

  /// No description provided for @advicePassEnded.
  ///
  /// In fr, this message translates to:
  /// **'L’abonnement est fini.'**
  String get advicePassEnded;

  /// No description provided for @passShort.
  ///
  /// In fr, this message translates to:
  /// **'Titre numérique'**
  String get passShort;

  /// No description provided for @offenceTitlePass.
  ///
  /// In fr, this message translates to:
  /// **'Constat, titre numérique'**
  String get offenceTitlePass;

  /// No description provided for @passBirthYear.
  ///
  /// In fr, this message translates to:
  /// **'Année de naissance'**
  String get passBirthYear;

  /// No description provided for @passPhone.
  ///
  /// In fr, this message translates to:
  /// **'Titre sur téléphone'**
  String get passPhone;

  /// No description provided for @passPaper.
  ///
  /// In fr, this message translates to:
  /// **'Titre imprimé'**
  String get passPaper;

  /// No description provided for @passNoPhoto.
  ///
  /// In fr, this message translates to:
  /// **'Sans réseau, la photo ne s’affiche pas.'**
  String get passNoPhoto;

  /// No description provided for @passPhoto.
  ///
  /// In fr, this message translates to:
  /// **'Photo du titulaire'**
  String get passPhoto;

  /// No description provided for @passShared.
  ///
  /// In fr, this message translates to:
  /// **'Le même titre vient d’être contrôlé sur une autre ligne. Comparez bien la photo.'**
  String get passShared;

  /// No description provided for @passSeen.
  ///
  /// In fr, this message translates to:
  /// **'Vous avez déjà contrôlé ce titre à {time}. Comparez bien la photo.'**
  String passSeen(DateTime time);

  /// No description provided for @advicePassOffline.
  ///
  /// In fr, this message translates to:
  /// **'Vérifiez son nom sur une pièce d’identité.'**
  String get advicePassOffline;

  /// No description provided for @passPlace.
  ///
  /// In fr, this message translates to:
  /// **'Contrôlé à'**
  String get passPlace;

  /// No description provided for @advicePassOldList.
  ///
  /// In fr, this message translates to:
  /// **'Le titre imprimé est bien signé, mais ce téléphone n’a pas reçu la liste des titres bloqués depuis deux jours. Vérifiez une pièce d’identité.'**
  String get advicePassOldList;
}

class _TextsDelegate extends LocalizationsDelegate<Texts> {
  const _TextsDelegate();

  @override
  Future<Texts> load(Locale locale) {
    return SynchronousFuture<Texts>(lookupTexts(locale));
  }

  @override
  bool isSupported(Locale locale) => <String>['fr'].contains(locale.languageCode);

  @override
  bool shouldReload(_TextsDelegate old) => false;
}

Texts lookupTexts(Locale locale) {
  // Lookup logic when only language code is specified.
  switch (locale.languageCode) {
    case 'fr':
      return TextsFr();
  }

  throw FlutterError(
    'Texts.delegate failed to load unsupported locale "$locale". This is likely '
    'an issue with the localizations generation tool. Please file an issue '
    'on GitHub with a reproducible sample app and the gen-l10n configuration '
    'that was used.',
  );
}
