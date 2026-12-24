import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:material_ui/material_ui.dart' show GlobalMaterialLocalizations;
import 'package:intl/intl.dart' as intl;

import 'ui_texts_ar.dart';
import 'ui_texts_fr.dart';

// ignore_for_file: type=lint

/// Callers can lookup localized strings with an instance of UiTexts
/// returned by `UiTexts.of(context)`.
///
/// Applications need to include `UiTexts.delegate()` in their app's
/// `localizationDelegates` list, and the locales they support in the app's
/// `supportedLocales` list. For example:
///
/// ```dart
/// import 'l10n/ui_texts.dart';
///
/// return MaterialApp(
///   localizationsDelegates: UiTexts.localizationsDelegates,
///   supportedLocales: UiTexts.supportedLocales,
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
/// be consistent with the languages listed in the UiTexts.supportedLocales
/// property.
abstract class UiTexts {
  UiTexts(String locale) : localeName = intl.Intl.canonicalizedLocale(locale.toString());

  final String localeName;

  static UiTexts of(BuildContext context) {
    return Localizations.of<UiTexts>(context, UiTexts)!;
  }

  static const LocalizationsDelegate<UiTexts> delegate = _UiTextsDelegate();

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

  /// No description provided for @signInTitle.
  ///
  /// In fr, this message translates to:
  /// **'Connexion'**
  String get signInTitle;

  /// No description provided for @signInLogin.
  ///
  /// In fr, this message translates to:
  /// **'Identifiant'**
  String get signInLogin;

  /// No description provided for @signInPassword.
  ///
  /// In fr, this message translates to:
  /// **'Mot de passe'**
  String get signInPassword;

  /// No description provided for @signInCode.
  ///
  /// In fr, this message translates to:
  /// **'Code à 6 chiffres de l’application d’authentification'**
  String get signInCode;

  /// No description provided for @signInEnter.
  ///
  /// In fr, this message translates to:
  /// **'Entrer'**
  String get signInEnter;

  /// No description provided for @signInChecking.
  ///
  /// In fr, this message translates to:
  /// **'Vérification…'**
  String get signInChecking;

  /// No description provided for @signInLoginMissing.
  ///
  /// In fr, this message translates to:
  /// **'Saisissez votre identifiant.'**
  String get signInLoginMissing;

  /// No description provided for @signInPasswordMissing.
  ///
  /// In fr, this message translates to:
  /// **'Saisissez votre mot de passe.'**
  String get signInPasswordMissing;

  /// No description provided for @signInCodeMissing.
  ///
  /// In fr, this message translates to:
  /// **'Saisissez les 6 chiffres du code.'**
  String get signInCodeMissing;

  /// No description provided for @sessionEnded.
  ///
  /// In fr, this message translates to:
  /// **'Votre session est terminée. Connectez-vous de nouveau.'**
  String get sessionEnded;

  /// No description provided for @showPassword.
  ///
  /// In fr, this message translates to:
  /// **'Montrer le mot de passe'**
  String get showPassword;

  /// No description provided for @hidePassword.
  ///
  /// In fr, this message translates to:
  /// **'Cacher le mot de passe'**
  String get hidePassword;

  /// No description provided for @planLabel.
  ///
  /// In fr, this message translates to:
  /// **'Plan des lignes de métro, de TGM et de bus du Grand Tunis'**
  String get planLabel;

  /// No description provided for @passwordTitle.
  ///
  /// In fr, this message translates to:
  /// **'Choisir un mot de passe'**
  String get passwordTitle;

  /// No description provided for @passwordProvisional.
  ///
  /// In fr, this message translates to:
  /// **'Votre mot de passe est provisoire. Remplacez-le pour continuer.'**
  String get passwordProvisional;

  /// No description provided for @passwordAdvice.
  ///
  /// In fr, this message translates to:
  /// **'Quatre ou cinq mots suffisent : une phrase est facile à retenir et difficile à deviner.'**
  String get passwordAdvice;

  /// No description provided for @passwordCurrent.
  ///
  /// In fr, this message translates to:
  /// **'Mot de passe actuel'**
  String get passwordCurrent;

  /// No description provided for @passwordNew.
  ///
  /// In fr, this message translates to:
  /// **'Nouveau mot de passe'**
  String get passwordNew;

  /// No description provided for @passwordRepeat.
  ///
  /// In fr, this message translates to:
  /// **'Le même, une seconde fois'**
  String get passwordRepeat;

  /// No description provided for @passwordCurrentMissing.
  ///
  /// In fr, this message translates to:
  /// **'Saisissez votre mot de passe actuel.'**
  String get passwordCurrentMissing;

  /// No description provided for @passwordDifferent.
  ///
  /// In fr, this message translates to:
  /// **'Les deux saisies sont différentes.'**
  String get passwordDifferent;

  /// No description provided for @passwordSave.
  ///
  /// In fr, this message translates to:
  /// **'Enregistrer le mot de passe'**
  String get passwordSave;

  /// No description provided for @passwordSaving.
  ///
  /// In fr, this message translates to:
  /// **'Enregistrement…'**
  String get passwordSaving;

  /// No description provided for @passwordSaved.
  ///
  /// In fr, this message translates to:
  /// **'Votre mot de passe est changé. Vos autres appareils sont déconnectés.'**
  String get passwordSaved;

  /// No description provided for @accountTitle.
  ///
  /// In fr, this message translates to:
  /// **'Mon compte'**
  String get accountTitle;

  /// No description provided for @accountChangePassword.
  ///
  /// In fr, this message translates to:
  /// **'Mot de passe'**
  String get accountChangePassword;

  /// No description provided for @accountSignOut.
  ///
  /// In fr, this message translates to:
  /// **'Se déconnecter'**
  String get accountSignOut;

  /// No description provided for @devicesTitle.
  ///
  /// In fr, this message translates to:
  /// **'Appareils connectés'**
  String get devicesTitle;

  /// No description provided for @devicesThis.
  ///
  /// In fr, this message translates to:
  /// **'Cet appareil'**
  String get devicesThis;

  /// No description provided for @devicesWeb.
  ///
  /// In fr, this message translates to:
  /// **'Navigateur web'**
  String get devicesWeb;

  /// No description provided for @devicesDisconnect.
  ///
  /// In fr, this message translates to:
  /// **'Déconnecter'**
  String get devicesDisconnect;

  /// No description provided for @loading.
  ///
  /// In fr, this message translates to:
  /// **'Lecture en cours…'**
  String get loading;

  /// No description provided for @retry.
  ///
  /// In fr, this message translates to:
  /// **'Réessayer'**
  String get retry;

  /// No description provided for @failureNoConnection.
  ///
  /// In fr, this message translates to:
  /// **'Pas de connexion. Vérifiez votre réseau, puis réessayez.'**
  String get failureNoConnection;

  /// No description provided for @failureUntrusted.
  ///
  /// In fr, this message translates to:
  /// **'Ce réseau n’est pas sûr : il ne mène pas au serveur de Janus. Changez de réseau.'**
  String get failureUntrusted;

  /// No description provided for @failureVersion.
  ///
  /// In fr, this message translates to:
  /// **'Cette version de l’application n’est plus à jour. Installez la dernière.'**
  String get failureVersion;

  /// No description provided for @failurePhone.
  ///
  /// In fr, this message translates to:
  /// **'Le téléphone n’a pas pu enregistrer. Libérez de la place, puis réessayez.'**
  String get failurePhone;

  /// No description provided for @failureBusy.
  ///
  /// In fr, this message translates to:
  /// **'Le serveur est très demandé. Réessayez dans un instant.'**
  String get failureBusy;

  /// No description provided for @failureCredentials.
  ///
  /// In fr, this message translates to:
  /// **'L’identifiant ou le mot de passe n’est pas le bon, ou il y a eu trop d’essais. Attendez quelques minutes.'**
  String get failureCredentials;

  /// No description provided for @failureCode.
  ///
  /// In fr, this message translates to:
  /// **'Ce code n’est pas valable. Attendez le suivant.'**
  String get failureCode;

  /// No description provided for @failureApplication.
  ///
  /// In fr, this message translates to:
  /// **'Ce compte est prévu pour une autre application Janus.'**
  String get failureApplication;

  /// No description provided for @failureSuspended.
  ///
  /// In fr, this message translates to:
  /// **'Votre société est suspendue. Contactez votre responsable.'**
  String get failureSuspended;

  /// No description provided for @failureClock.
  ///
  /// In fr, this message translates to:
  /// **'L’heure du téléphone n’a pas pu être vérifiée. Réessayez.'**
  String get failureClock;

  /// No description provided for @failureCurrentPassword.
  ///
  /// In fr, this message translates to:
  /// **'Le mot de passe actuel n’est pas le bon, ou il y a eu trop d’essais. Attendez quelques minutes.'**
  String get failureCurrentPassword;

  /// No description provided for @failurePasswordCommon.
  ///
  /// In fr, this message translates to:
  /// **'Ce mot de passe est trop courant. Prenez une phrase.'**
  String get failurePasswordCommon;

  /// No description provided for @failurePasswordLogin.
  ///
  /// In fr, this message translates to:
  /// **'Le mot de passe ne doit pas contenir votre identifiant.'**
  String get failurePasswordLogin;

  /// No description provided for @failurePasswordSimple.
  ///
  /// In fr, this message translates to:
  /// **'Ce mot de passe répète les mêmes caractères. Prenez une phrase.'**
  String get failurePasswordSimple;

  /// No description provided for @failurePasswordSame.
  ///
  /// In fr, this message translates to:
  /// **'Choisissez un mot de passe différent de l’actuel.'**
  String get failurePasswordSame;

  /// No description provided for @failurePasswordLong.
  ///
  /// In fr, this message translates to:
  /// **'Ce mot de passe est trop long : 128 caractères au plus.'**
  String get failurePasswordLong;

  /// No description provided for @failureDevice.
  ///
  /// In fr, this message translates to:
  /// **'Cet appareil n’est déjà plus connecté.'**
  String get failureDevice;

  /// No description provided for @passwordTooShort.
  ///
  /// In fr, this message translates to:
  /// **'Il faut au moins {count} caractères.'**
  String passwordTooShort(int count);

  /// No description provided for @passwordLength.
  ///
  /// In fr, this message translates to:
  /// **'{length} caractères sur {count}'**
  String passwordLength(int length, int count);

  /// No description provided for @devicesSeen.
  ///
  /// In fr, this message translates to:
  /// **'Vu le {date} à {time}'**
  String devicesSeen(String date, String time);

  /// No description provided for @devicesDisconnected.
  ///
  /// In fr, this message translates to:
  /// **'{name} est déconnecté.'**
  String devicesDisconnected(String name);

  /// No description provided for @devicesDisconnectName.
  ///
  /// In fr, this message translates to:
  /// **'Déconnecter {name}'**
  String devicesDisconnectName(String name);

  /// No description provided for @failureOther.
  ///
  /// In fr, this message translates to:
  /// **'La demande n’a pas abouti ({code}).'**
  String failureOther(String code);

  /// No description provided for @demoAccount.
  ///
  /// In fr, this message translates to:
  /// **'Compte de démonstration'**
  String get demoAccount;

  /// No description provided for @signInForgotten.
  ///
  /// In fr, this message translates to:
  /// **'Mot de passe oublié ?'**
  String get signInForgotten;

  /// No description provided for @accessGivenAgain.
  ///
  /// In fr, this message translates to:
  /// **'Votre accès a été refait. Connectez-vous avec le nouveau mot de passe.'**
  String get accessGivenAgain;

  /// No description provided for @eraseIncomplete.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone n’a pas pu tout effacer. Votre accès n’y marche plus. Pour finir, effacez les données de l’application dans les réglages d’Android.'**
  String get eraseIncomplete;

  /// No description provided for @startProblem.
  ///
  /// In fr, this message translates to:
  /// **'Le téléphone n’a pas pu ouvrir la mémoire protégée de l’application.'**
  String get startProblem;

  /// No description provided for @lockTitle.
  ///
  /// In fr, this message translates to:
  /// **'Verrouillez d’abord ce téléphone'**
  String get lockTitle;

  /// No description provided for @lockText.
  ///
  /// In fr, this message translates to:
  /// **'Cette application montre des données de la société. Choisissez un code, un schéma ou une empreinte dans les réglages.'**
  String get lockText;

  /// No description provided for @lockOpen.
  ///
  /// In fr, this message translates to:
  /// **'Ouvrir les réglages'**
  String get lockOpen;

  /// No description provided for @lockAdvice.
  ///
  /// In fr, this message translates to:
  /// **'Ce téléphone s’ouvre sans code : la personne qui le trouve voit votre carte et vos trajets.'**
  String get lockAdvice;

  /// No description provided for @signOutTitle.
  ///
  /// In fr, this message translates to:
  /// **'Se déconnecter ?'**
  String get signOutTitle;

  /// No description provided for @signOutText.
  ///
  /// In fr, this message translates to:
  /// **'Il faudra votre mot de passe pour revenir.'**
  String get signOutText;

  /// No description provided for @signOutStay.
  ///
  /// In fr, this message translates to:
  /// **'Rester'**
  String get signOutStay;

  /// No description provided for @failureExpired.
  ///
  /// In fr, this message translates to:
  /// **'Ce mot de passe provisoire n’est plus valable : il servait pendant 72 heures. Demandez-en un autre.'**
  String get failureExpired;

  /// No description provided for @failureTooMany.
  ///
  /// In fr, this message translates to:
  /// **'Trop de demandes en peu de temps. Attendez une minute, puis réessayez.'**
  String get failureTooMany;

  /// No description provided for @lineSpoken.
  ///
  /// In fr, this message translates to:
  /// **'Ligne {code}'**
  String lineSpoken(String code);

  /// No description provided for @passwordUnknown.
  ///
  /// In fr, this message translates to:
  /// **'Pas de réponse : votre mot de passe a peut-être déjà changé. Réessayez. Si l’application vous demande de vous reconnecter, essayez d’abord le nouveau.'**
  String get passwordUnknown;
}

class _UiTextsDelegate extends LocalizationsDelegate<UiTexts> {
  const _UiTextsDelegate();

  @override
  Future<UiTexts> load(Locale locale) {
    return SynchronousFuture<UiTexts>(lookupUiTexts(locale));
  }

  @override
  bool isSupported(Locale locale) => <String>['ar', 'fr'].contains(locale.languageCode);

  @override
  bool shouldReload(_UiTextsDelegate old) => false;
}

UiTexts lookupUiTexts(Locale locale) {
  // Lookup logic when only language code is specified.
  switch (locale.languageCode) {
    case 'ar':
      return UiTextsAr();
    case 'fr':
      return UiTextsFr();
  }

  throw FlutterError(
    'UiTexts.delegate failed to load unsupported locale "$locale". This is likely '
    'an issue with the localizations generation tool. Please file an issue '
    'on GitHub with a reproducible sample app and the gen-l10n configuration '
    'that was used.',
  );
}
