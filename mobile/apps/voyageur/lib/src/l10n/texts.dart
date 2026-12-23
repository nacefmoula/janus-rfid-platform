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

  /// No description provided for @french.
  ///
  /// In fr, this message translates to:
  /// **'Français'**
  String get french;

  /// No description provided for @arabic.
  ///
  /// In fr, this message translates to:
  /// **'العربية'**
  String get arabic;

  /// No description provided for @helloAnyone.
  ///
  /// In fr, this message translates to:
  /// **'Bonjour'**
  String get helloAnyone;

  /// No description provided for @cardFlip.
  ///
  /// In fr, this message translates to:
  /// **'Retourner la carte'**
  String get cardFlip;

  /// No description provided for @cardNumber.
  ///
  /// In fr, this message translates to:
  /// **'Numéro'**
  String get cardNumber;

  /// No description provided for @cardPersonal.
  ///
  /// In fr, this message translates to:
  /// **'Carte personnelle : elle ne se prête pas.'**
  String get cardPersonal;

  /// No description provided for @cardNone.
  ///
  /// In fr, this message translates to:
  /// **'Aucune carte n’est à votre nom. Un guichet peut vous en faire une.'**
  String get cardNone;

  /// No description provided for @cardLostTitle.
  ///
  /// In fr, this message translates to:
  /// **'Carte bloquée pour toujours'**
  String get cardLostTitle;

  /// No description provided for @cardLostText.
  ///
  /// In fr, this message translates to:
  /// **'Passez à un guichet avec une pièce d’identité : vos abonnements seront remis sur une nouvelle carte.'**
  String get cardLostText;

  /// No description provided for @cardReplaced.
  ///
  /// In fr, this message translates to:
  /// **'Votre nouvelle carte est prête.'**
  String get cardReplaced;

  /// No description provided for @cardStoppedTitle.
  ///
  /// In fr, this message translates to:
  /// **'Votre carte est arrêtée'**
  String get cardStoppedTitle;

  /// No description provided for @cardStoppedText.
  ///
  /// In fr, this message translates to:
  /// **'Demandez la raison à un guichet : elle peut être remise en service.'**
  String get cardStoppedText;

  /// No description provided for @contractNoneTitle.
  ///
  /// In fr, this message translates to:
  /// **'Aucun abonnement en cours'**
  String get contractNoneTitle;

  /// No description provided for @contractNoneText.
  ///
  /// In fr, this message translates to:
  /// **'Il se vend au guichet, avec votre carte.'**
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
  /// **'Arrêtée'**
  String get stateStopped;

  /// No description provided for @stateLost.
  ///
  /// In fr, this message translates to:
  /// **'Bloquée pour toujours'**
  String get stateLost;

  /// No description provided for @lossOpen.
  ///
  /// In fr, this message translates to:
  /// **'J’ai perdu ma carte'**
  String get lossOpen;

  /// No description provided for @lossTitle.
  ///
  /// In fr, this message translates to:
  /// **'Bloquer votre carte ?'**
  String get lossTitle;

  /// No description provided for @lossText.
  ///
  /// In fr, this message translates to:
  /// **'C’est définitif : même retrouvée, elle ne marchera plus. Vos abonnements seront remis sur une nouvelle carte, au guichet.'**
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
  /// **'Vous n’avez pas été reconnu : la carte n’est pas bloquée.'**
  String get lossRefused;

  /// No description provided for @lossPassword.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone n’a ni empreinte ni code. Saisissez votre mot de passe Janus.'**
  String get lossPassword;

  /// No description provided for @lossOffline.
  ///
  /// In fr, this message translates to:
  /// **'Pas de réponse du serveur : votre carte n’est pas encore bloquée. Réessayez, ou appelez un guichet.'**
  String get lossOffline;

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
  /// **'Trois jours avant la fin de votre abonnement, puis le dernier jour. Le rappel est préparé ici : rien n’est envoyé ailleurs.'**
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
  /// **'Scanner l’accès remis au guichet'**
  String get accessScan;

  /// No description provided for @accessHint.
  ///
  /// In fr, this message translates to:
  /// **'Cadrez le code écrit sur le papier du guichet.'**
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
  /// **'Pas encore d’accès ? Un guichet vous en remet un, avec votre carte et une pièce d’identité.'**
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
  /// **'Fini depuis le {day}'**
  String ended(String day);

  /// No description provided for @remindersWaiting.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{Un rappel vous attend} other{{count} rappels vous attendent}}'**
  String remindersWaiting(int count);

  /// No description provided for @tripsAsOf.
  ///
  /// In fr, this message translates to:
  /// **'À jour à {time}. Les bornes envoient les passages par groupes : un trajet récent peut manquer.'**
  String tripsAsOf(String time);

  /// No description provided for @stops.
  ///
  /// In fr, this message translates to:
  /// **'{count, plural, one{1 arrêt} other{{count} arrêts}}'**
  String stops(int count);

  /// No description provided for @nextHoliday.
  ///
  /// In fr, this message translates to:
  /// **'Prochain jour férié : {name}, {day}.'**
  String nextHoliday(String name, String day);

  /// No description provided for @dataAt.
  ///
  /// In fr, this message translates to:
  /// **'Hors réseau : données du {day} à {time}.'**
  String dataAt(String day, String time);

  /// No description provided for @contractEndsTitle.
  ///
  /// In fr, this message translates to:
  /// **'{left, plural, =0{Votre abonnement finit aujourd’hui} =1{Votre abonnement finit demain} other{Votre abonnement finit dans {left} jours}}'**
  String contractEndsTitle(int left);

  /// No description provided for @contractEndsText.
  ///
  /// In fr, this message translates to:
  /// **'{name}, jusqu’au {day} compris. Le suivant se vend au guichet.'**
  String contractEndsText(String name, String day);

  /// No description provided for @fareEndsTitle.
  ///
  /// In fr, this message translates to:
  /// **'{left, plural, =0{Votre tarif réduit finit aujourd’hui} =1{Votre tarif réduit finit demain} other{Votre tarif réduit finit dans {left} jours}}'**
  String fareEndsTitle(int left);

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
  /// **'{left, plural, =0{Jour férié aujourd’hui} =1{Jour férié demain} other{Jour férié dans {left} jours}}'**
  String holidayTitle(int left);

  /// No description provided for @holidayText.
  ///
  /// In fr, this message translates to:
  /// **'{name}, {day}.'**
  String holidayText(String name, String day);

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
