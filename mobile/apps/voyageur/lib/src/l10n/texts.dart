import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:material_ui/material_ui.dart' show GlobalMaterialLocalizations;
import 'package:intl/intl.dart' as intl;

import 'texts_ar.dart';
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
  static const List<Locale> supportedLocales = <Locale>[Locale('ar'), Locale('fr')];

  /// No description provided for @appName.
  ///
  /// In fr, this message translates to:
  /// **'Janus Voyageur'**
  String get appName;

  /// No description provided for @tabCard.
  ///
  /// In fr, this message translates to:
  /// **'Ma carte'**
  String get tabCard;

  /// No description provided for @tabTrips.
  ///
  /// In fr, this message translates to:
  /// **'Trajets'**
  String get tabTrips;

  /// No description provided for @tabLines.
  ///
  /// In fr, this message translates to:
  /// **'Lignes'**
  String get tabLines;

  /// No description provided for @tabReminders.
  ///
  /// In fr, this message translates to:
  /// **'Rappels'**
  String get tabReminders;

  /// No description provided for @account.
  ///
  /// In fr, this message translates to:
  /// **'Mon compte'**
  String get account;

  /// No description provided for @language.
  ///
  /// In fr, this message translates to:
  /// **'Langue'**
  String get language;

  /// No description provided for @helloAnyone.
  ///
  /// In fr, this message translates to:
  /// **'Bonjour'**
  String get helloAnyone;

  /// No description provided for @cardNumber.
  ///
  /// In fr, this message translates to:
  /// **'Numéro'**
  String get cardNumber;

  /// No description provided for @cardPersonal.
  ///
  /// In fr, this message translates to:
  /// **'Carte personnelle : elle ne se prête pas.'**
  String get cardPersonal;

  /// No description provided for @cardNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucune carte n’est à votre nom. Un guichet peut vous en faire une. Sur le site Janus, vous pouvez aussi vous abonner en ligne et voyager avec ce téléphone.'**
  String get cardNone;

  /// No description provided for @cardLostTitle.
  ///
  /// In fr, this message translates to:
  /// **'Carte bloquée définitivement'**
  String get cardLostTitle;

  /// No description provided for @cardLostText.
  ///
  /// In fr, this message translates to:
  /// **'Passez à un guichet avec une pièce d’identité : vos abonnements seront remis sur une nouvelle carte.'**
  String get cardLostText;

  /// No description provided for @cardReplaced.
  ///
  /// In fr, this message translates to:
  /// **'Votre nouvelle carte est prête.'**
  String get cardReplaced;

  /// No description provided for @cardStoppedTitle.
  ///
  /// In fr, this message translates to:
  /// **'Votre carte est suspendue'**
  String get cardStoppedTitle;

  /// No description provided for @cardStoppedText.
  ///
  /// In fr, this message translates to:
  /// **'Demandez la raison à un guichet : elle peut être remise en service.'**
  String get cardStoppedText;

  /// No description provided for @contractNoneTitle.
  ///
  /// In fr, this message translates to:
  /// **'Aucun abonnement en cours'**
  String get contractNoneTitle;

  /// No description provided for @contractNoneText.
  ///
  /// In fr, this message translates to:
  /// **'Achetez-en un au guichet, avec votre carte.'**
  String get contractNoneText;

  /// No description provided for @contracts.
  ///
  /// In fr, this message translates to:
  /// **'Mes abonnements'**
  String get contracts;

  /// No description provided for @wholeNetwork.
  ///
  /// In fr, this message translates to:
  /// **'Tout le réseau'**
  String get wholeNetwork;

  /// No description provided for @otherCards.
  ///
  /// In fr, this message translates to:
  /// **'Mes autres cartes'**
  String get otherCards;

  /// No description provided for @stateUsable.
  ///
  /// In fr, this message translates to:
  /// **'En service'**
  String get stateUsable;

  /// No description provided for @stateStopped.
  ///
  /// In fr, this message translates to:
  /// **'Suspendue'**
  String get stateStopped;

  /// No description provided for @stateLost.
  ///
  /// In fr, this message translates to:
  /// **'Bloquée définitivement'**
  String get stateLost;

  /// No description provided for @lossOpen.
  ///
  /// In fr, this message translates to:
  /// **'J’ai perdu ma carte'**
  String get lossOpen;

  /// No description provided for @lossTitle.
  ///
  /// In fr, this message translates to:
  /// **'Bloquer votre carte ?'**
  String get lossTitle;

  /// No description provided for @lossText.
  ///
  /// In fr, this message translates to:
  /// **'C’est définitif : même retrouvée, elle ne marchera plus. Vos abonnements seront remis sur une nouvelle carte, au guichet.'**
  String get lossText;

  /// No description provided for @lossWhy.
  ///
  /// In fr, this message translates to:
  /// **'Votre carte est'**
  String get lossWhy;

  /// No description provided for @lossLost.
  ///
  /// In fr, this message translates to:
  /// **'Perdue'**
  String get lossLost;

  /// No description provided for @lossStolen.
  ///
  /// In fr, this message translates to:
  /// **'Volée'**
  String get lossStolen;

  /// No description provided for @lossConfirm.
  ///
  /// In fr, this message translates to:
  /// **'Bloquer ma carte'**
  String get lossConfirm;

  /// No description provided for @lossBusy.
  ///
  /// In fr, this message translates to:
  /// **'Blocage en cours…'**
  String get lossBusy;

  /// No description provided for @cancel.
  ///
  /// In fr, this message translates to:
  /// **'Annuler'**
  String get cancel;

  /// No description provided for @lossReason.
  ///
  /// In fr, this message translates to:
  /// **'Confirmez que c’est bien vous avant de bloquer la carte.'**
  String get lossReason;

  /// No description provided for @lossRefused.
  ///
  /// In fr, this message translates to:
  /// **'Vous n’avez pas été reconnu : la carte n’est pas bloquée.'**
  String get lossRefused;

  /// No description provided for @lossPassword.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone ne peut pas vérifier que c’est vous. Saisissez votre mot de passe Janus.'**
  String get lossPassword;

  /// No description provided for @lossDone.
  ///
  /// In fr, this message translates to:
  /// **'Votre carte est bloquée. Plus personne ne peut s’en servir.'**
  String get lossDone;

  /// No description provided for @tripsTitle.
  ///
  /// In fr, this message translates to:
  /// **'Mes trajets'**
  String get tripsTitle;

  /// No description provided for @tripsNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucun trajet reçu pour vos cartes.'**
  String get tripsNone;

  /// No description provided for @linesTitle.
  ///
  /// In fr, this message translates to:
  /// **'Les lignes'**
  String get linesTitle;

  /// No description provided for @modeMetro.
  ///
  /// In fr, this message translates to:
  /// **'Métro'**
  String get modeMetro;

  /// No description provided for @modeTgm.
  ///
  /// In fr, this message translates to:
  /// **'TGM'**
  String get modeTgm;

  /// No description provided for @modeBus.
  ///
  /// In fr, this message translates to:
  /// **'Bus'**
  String get modeBus;

  /// No description provided for @linesAll.
  ///
  /// In fr, this message translates to:
  /// **'Voir tout le réseau'**
  String get linesAll;

  /// No description provided for @remindersTitle.
  ///
  /// In fr, this message translates to:
  /// **'Rappels'**
  String get remindersTitle;

  /// No description provided for @remindersNone.
  ///
  /// In fr, this message translates to:
  /// **'Rien à faire pour le moment.'**
  String get remindersNone;

  /// No description provided for @notifyTitle.
  ///
  /// In fr, this message translates to:
  /// **'Me prévenir sur ce téléphone'**
  String get notifyTitle;

  /// No description provided for @notifyText.
  ///
  /// In fr, this message translates to:
  /// **'Trois jours avant la fin de votre abonnement, puis le dernier jour. Trente jours avant la fin d’un tarif réduit. Le rappel reste sur votre téléphone.'**
  String get notifyText;

  /// No description provided for @notifyRefused.
  ///
  /// In fr, this message translates to:
  /// **'Android bloque les notifications de Janus. Autorisez-les dans les réglages du téléphone.'**
  String get notifyRefused;

  /// No description provided for @cardEndsTitle.
  ///
  /// In fr, this message translates to:
  /// **'Votre carte arrive à sa date de fin'**
  String get cardEndsTitle;

  /// No description provided for @accessScan.
  ///
  /// In fr, this message translates to:
  /// **'Scanner le code reçu au guichet'**
  String get accessScan;

  /// No description provided for @accessHint.
  ///
  /// In fr, this message translates to:
  /// **'Cadrez le code imprimé sur le papier du guichet.'**
  String get accessHint;

  /// No description provided for @accessWrong.
  ///
  /// In fr, this message translates to:
  /// **'Ce code n’est pas un accès Janus.'**
  String get accessWrong;

  /// No description provided for @accessNoCamera.
  ///
  /// In fr, this message translates to:
  /// **'L’appareil photo n’est pas disponible. Recopiez l’identifiant et le mot de passe du papier.'**
  String get accessNoCamera;

  /// No description provided for @accessHelp.
  ///
  /// In fr, this message translates to:
  /// **'Pas encore de code ? Demandez-le au guichet, avec votre carte et une pièce d’identité.'**
  String get accessHelp;

  /// No description provided for @today.
  ///
  /// In fr, this message translates to:
  /// **'Aujourd’hui'**
  String get today;

  /// No description provided for @hello.
  ///
  /// In fr, this message translates to:
  /// **'Bonjour {name}'**
  String hello(String name);

  /// No description provided for @cardEnd.
  ///
  /// In fr, this message translates to:
  /// **'Carte … {end}'**
  String cardEnd(String end);

  /// No description provided for @cardUntil.
  ///
  /// In fr, this message translates to:
  /// **'Valable jusqu’au {day}'**
  String cardUntil(String day);

  /// No description provided for @daysLeft.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{dernier jour} other{jours restants}}'**
  String daysLeft(int count);

  /// No description provided for @until.
  ///
  /// In fr, this message translates to:
  /// **'Jusqu’au {day} compris'**
  String until(String day);

  /// No description provided for @untilShort.
  ///
  /// In fr, this message translates to:
  /// **'Jusqu’au {day}'**
  String untilShort(String day);

  /// No description provided for @from.
  ///
  /// In fr, this message translates to:
  /// **'Commence le {day}'**
  String from(String day);

  /// No description provided for @ended.
  ///
  /// In fr, this message translates to:
  /// **'Fini le {day}'**
  String ended(String day);

  /// No description provided for @remindersWaiting.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{Un rappel vous attend} other{{count} rappels vous attendent}}'**
  String remindersWaiting(int count);

  /// No description provided for @tripsAsOf.
  ///
  /// In fr, this message translates to:
  /// **'À jour à {time}. Vos derniers trajets peuvent apparaître plus tard.'**
  String tripsAsOf(String time);

  /// No description provided for @stops.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 arrêt} other{{count} arrêts}}'**
  String stops(int count);

  /// No description provided for @nextHoliday.
  ///
  /// In fr, this message translates to:
  /// **'Prochain jour férié : {name}, {day}.'**
  String nextHoliday(String name, String day);

  /// No description provided for @dataAt.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau : données du {day} à {time}.'**
  String dataAt(String day, String time);

  /// No description provided for @contractEndsTitle.
  ///
  /// In fr, this message translates to:
  /// **'{left, plural, =0{Votre abonnement finit aujourd’hui} =1{Votre abonnement finit demain} other{Votre abonnement finit {day}}}'**
  String contractEndsTitle(int left, String day);

  /// No description provided for @contractEndsText.
  ///
  /// In fr, this message translates to:
  /// **'{name}, jusqu’au {day} compris. Renouvelez-le au guichet.'**
  String contractEndsText(String name, String day);

  /// No description provided for @fareEndsTitle.
  ///
  /// In fr, this message translates to:
  /// **'{left, plural, =0{Votre tarif réduit finit aujourd’hui} =1{Votre tarif réduit finit demain} other{Votre tarif réduit finit {day}}}'**
  String fareEndsTitle(int left, String day);

  /// No description provided for @fareEndedTitle.
  ///
  /// In fr, this message translates to:
  /// **'Votre tarif réduit est fini'**
  String get fareEndedTitle;

  /// No description provided for @fareEndsText.
  ///
  /// In fr, this message translates to:
  /// **'Tarif {name}, jusqu’au {day}. Apportez un nouveau document au guichet.'**
  String fareEndsText(String name, String day);

  /// No description provided for @cardEndsText.
  ///
  /// In fr, this message translates to:
  /// **'Elle marche jusqu’au {day}. Le guichet la remplacera.'**
  String cardEndsText(String day);

  /// No description provided for @holidayTitle.
  ///
  /// In fr, this message translates to:
  /// **'{left, plural, =0{Jour férié aujourd’hui} =1{Jour férié demain} other{Jour férié {day}}}'**
  String holidayTitle(int left, String day);

  /// No description provided for @holidayText.
  ///
  /// In fr, this message translates to:
  /// **'{name}. Les abonnements du dimanche servent aussi ce jour-là.'**
  String holidayText(String name);

  /// No description provided for @lostOn.
  ///
  /// In fr, this message translates to:
  /// **'Déclarée le {day} à {time}.'**
  String lostOn(String day, String time);

  /// No description provided for @modeAndStops.
  ///
  /// In fr, this message translates to:
  /// **'{mode}, {stops}'**
  String modeAndStops(String mode, String stops);

  /// No description provided for @cardShowNumber.
  ///
  /// In fr, this message translates to:
  /// **'Voir le numéro'**
  String get cardShowNumber;

  /// No description provided for @cardShowFront.
  ///
  /// In fr, this message translates to:
  /// **'Voir la carte'**
  String get cardShowFront;

  /// No description provided for @contractLater.
  ///
  /// In fr, this message translates to:
  /// **'Votre abonnement commence le {day}.'**
  String contractLater(String day);

  /// No description provided for @lossPasswordWrong.
  ///
  /// In fr, this message translates to:
  /// **'Mot de passe incorrect. Réessayez.'**
  String get lossPasswordWrong;

  /// No description provided for @lossUsePassword.
  ///
  /// In fr, this message translates to:
  /// **'Utiliser mon mot de passe'**
  String get lossUsePassword;

  /// No description provided for @lossUnknown.
  ///
  /// In fr, this message translates to:
  /// **'Nous ne savons pas encore si votre carte est bloquée : la réponse n’est pas arrivée. Réessayez dès que vous avez du réseau.'**
  String get lossUnknown;

  /// No description provided for @call.
  ///
  /// In fr, this message translates to:
  /// **'Appeler le {number}'**
  String call(String number);

  /// No description provided for @accessRefused.
  ///
  /// In fr, this message translates to:
  /// **'Android ne laisse pas Janus utiliser l’appareil photo. Autorisez-le, ou recopiez l’identifiant et le mot de passe du papier.'**
  String get accessRefused;

  /// No description provided for @openSettings.
  ///
  /// In fr, this message translates to:
  /// **'Ouvrir les réglages'**
  String get openSettings;

  /// No description provided for @forgotten.
  ///
  /// In fr, this message translates to:
  /// **'Un guichet vous remet un nouveau code, valable 72 heures.'**
  String get forgotten;

  /// No description provided for @suspended.
  ///
  /// In fr, this message translates to:
  /// **'Le service est arrêté pour le moment. Adressez-vous à un guichet.'**
  String get suspended;

  /// No description provided for @contractRenew.
  ///
  /// In fr, this message translates to:
  /// **'Renouvelez-le au guichet.'**
  String get contractRenew;

  /// No description provided for @fareRenew.
  ///
  /// In fr, this message translates to:
  /// **'Apportez un nouveau document au guichet.'**
  String get fareRenew;

  /// No description provided for @remindersCount.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 rappel} other{{count} rappels}}'**
  String remindersCount(int count);

  /// No description provided for @passTitle.
  ///
  /// In fr, this message translates to:
  /// **'Mon titre'**
  String get passTitle;

  /// No description provided for @passShow.
  ///
  /// In fr, this message translates to:
  /// **'Montrer mon titre'**
  String get passShow;

  /// No description provided for @passCode.
  ///
  /// In fr, this message translates to:
  /// **'Code de votre titre, à montrer au contrôleur'**
  String get passCode;

  /// No description provided for @passCodeHint.
  ///
  /// In fr, this message translates to:
  /// **'Montrez ce code au contrôleur. Il change tout seul : une capture d’écran ne marche pas.'**
  String get passCodeHint;

  /// No description provided for @passBlocked.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre est bloqué. Demandez la raison à un guichet.'**
  String get passBlocked;

  /// No description provided for @passElsewhere.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre est sur un autre téléphone, ou a été retiré de celui-ci.'**
  String get passElsewhere;

  /// No description provided for @passTake.
  ///
  /// In fr, this message translates to:
  /// **'Utiliser ce téléphone'**
  String get passTake;

  /// No description provided for @passTakeTitle.
  ///
  /// In fr, this message translates to:
  /// **'Installer le titre ici ?'**
  String get passTakeTitle;

  /// No description provided for @passTakeText.
  ///
  /// In fr, this message translates to:
  /// **'Il ne marchera plus sur l’autre téléphone. Vous pouvez changer trois fois en trente jours.'**
  String get passTakeText;

  /// No description provided for @passTooMany.
  ///
  /// In fr, this message translates to:
  /// **'Ce titre a changé de téléphone trop souvent. Un guichet peut vous l’imprimer.'**
  String get passTooMany;

  /// No description provided for @passRenew.
  ///
  /// In fr, this message translates to:
  /// **'Votre titre doit être renouvelé. Reliez le téléphone au réseau : cela prend une seconde, et vaut deux jours.'**
  String get passRenew;

  /// No description provided for @passRenewNow.
  ///
  /// In fr, this message translates to:
  /// **'Renouveler'**
  String get passRenewNow;

  /// No description provided for @passEndsText.
  ///
  /// In fr, this message translates to:
  /// **'{name} vaut jusqu’au {day}. Renouvelez-le sur le site Janus.'**
  String passEndsText(String name, String day);

  /// No description provided for @passBuyAgain.
  ///
  /// In fr, this message translates to:
  /// **'Renouvelez-le sur le site Janus.'**
  String get passBuyAgain;

  /// No description provided for @boardOpen.
  ///
  /// In fr, this message translates to:
  /// **'Je monte dans un bus'**
  String get boardOpen;

  /// No description provided for @boardScan.
  ///
  /// In fr, this message translates to:
  /// **'Scanner l’autocollant du bus'**
  String get boardScan;

  /// No description provided for @boardHint.
  ///
  /// In fr, this message translates to:
  /// **'L’autocollant est près de la porte.'**
  String get boardHint;

  /// No description provided for @boardWrong.
  ///
  /// In fr, this message translates to:
  /// **'Ce n’est pas l’autocollant d’un bus Janus.'**
  String get boardWrong;

  /// No description provided for @boardWhy.
  ///
  /// In fr, this message translates to:
  /// **'Votre passage aide à mieux répartir les bus. Il ne coûte rien.'**
  String get boardWhy;

  /// No description provided for @boardDone.
  ///
  /// In fr, this message translates to:
  /// **'Montée notée à {time}, bus {bus}.'**
  String boardDone(String bus, String time);

  /// No description provided for @boardWaiting.
  ///
  /// In fr, this message translates to:
  /// **'Montée notée à {time}, bus {bus}. Elle partira avec le réseau.'**
  String boardWaiting(String bus, String time);

  /// No description provided for @boardUnknown.
  ///
  /// In fr, this message translates to:
  /// **'Ce bus n’est pas connu du réseau. Votre titre reste valable.'**
  String get boardUnknown;

  /// No description provided for @boardRefused.
  ///
  /// In fr, this message translates to:
  /// **'La montée n’a pas pu être notée. Votre titre reste valable.'**
  String get boardRefused;

  /// No description provided for @cameraRefused.
  ///
  /// In fr, this message translates to:
  /// **'Permettez l’appareil photo à Janus dans les réglages d’Android.'**
  String get cameraRefused;

  /// No description provided for @cameraMissing.
  ///
  /// In fr, this message translates to:
  /// **'L’appareil photo de ce téléphone ne répond pas.'**
  String get cameraMissing;
}

class _TextsDelegate extends LocalizationsDelegate<Texts> {
  const _TextsDelegate();

  @override
  Future<Texts> load(Locale locale) {
    return SynchronousFuture<Texts>(lookupTexts(locale));
  }

  @override
  bool isSupported(Locale locale) => <String>['ar', 'fr'].contains(locale.languageCode);

  @override
  bool shouldReload(_TextsDelegate old) => false;
}

Texts lookupTexts(Locale locale) {
  // Lookup logic when only language code is specified.
  switch (locale.languageCode) {
    case 'ar':
      return TextsAr();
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
