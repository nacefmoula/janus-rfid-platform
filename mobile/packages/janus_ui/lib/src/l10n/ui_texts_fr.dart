// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'ui_texts.dart';

// ignore_for_file: type=lint

/// The translations for French (`fr`).
class UiTextsFr extends UiTexts {
  UiTextsFr([String locale = 'fr']) : super(locale);

  @override
  String get signInTitle => 'Connexion';

  @override
  String get signInLogin => 'Identifiant';

  @override
  String get signInPassword => 'Mot de passe';

  @override
  String get signInCode => 'Code à 6 chiffres de votre application';

  @override
  String get signInEnter => 'Entrer';

  @override
  String get signInChecking => 'Vérification…';

  @override
  String get signInLoginMissing => 'Saisissez votre identifiant.';

  @override
  String get signInPasswordMissing => 'Saisissez votre mot de passe.';

  @override
  String get signInCodeMissing => 'Saisissez les 6 chiffres du code.';

  @override
  String get sessionEnded => 'Votre session est terminée. Connectez-vous de nouveau.';

  @override
  String get showPassword => 'Montrer le mot de passe';

  @override
  String get hidePassword => 'Cacher le mot de passe';

  @override
  String get planLabel => 'Plan des lignes de métro, de TGM et de bus du Grand Tunis';

  @override
  String get passwordTitle => 'Choisir un mot de passe';

  @override
  String get passwordProvisional => 'Votre mot de passe est provisoire. Remplacez-le pour continuer.';

  @override
  String get passwordAdvice =>
      'Quatre ou cinq mots suffisent : une phrase est facile à retenir et difficile à deviner.';

  @override
  String get passwordCurrent => 'Mot de passe actuel';

  @override
  String get passwordNew => 'Nouveau mot de passe';

  @override
  String get passwordRepeat => 'Le même, une seconde fois';

  @override
  String get passwordCurrentMissing => 'Saisissez votre mot de passe actuel.';

  @override
  String get passwordDifferent => 'Les deux saisies sont différentes.';

  @override
  String get passwordSave => 'Enregistrer le mot de passe';

  @override
  String get passwordSaving => 'Enregistrement…';

  @override
  String get passwordSaved => 'Votre mot de passe est changé. Vos autres appareils sont déconnectés.';

  @override
  String get accountTitle => 'Mon compte';

  @override
  String get accountLogin => 'Identifiant';

  @override
  String get accountCompany => 'Société';

  @override
  String get accountChangePassword => 'Changer le mot de passe';

  @override
  String get accountSignOut => 'Se déconnecter';

  @override
  String get devicesTitle => 'Appareils connectés';

  @override
  String get devicesThis => 'Cet appareil';

  @override
  String get devicesWeb => 'Navigateur web';

  @override
  String get devicesDisconnect => 'Déconnecter';

  @override
  String get loading => 'Lecture en cours…';

  @override
  String get retry => 'Réessayer';

  @override
  String get back => 'Retour';

  @override
  String get close => 'Fermer';

  @override
  String get failureNoConnection => 'Le serveur ne répond pas. Vérifiez le réseau, puis réessayez.';

  @override
  String get failureUntrusted =>
      'Ce réseau ne mène pas au vrai serveur de Janus. Changez de réseau avant de continuer.';

  @override
  String get failureVersion => 'Cette version de l’application n’est plus à jour. Installez la dernière.';

  @override
  String get failurePhone => 'Le téléphone n’a pas pu enregistrer. Libérez de la place, puis réessayez.';

  @override
  String get failureBusy => 'Le serveur est très demandé. Réessayez dans un instant.';

  @override
  String get failureCredentials =>
      'L’identifiant ou le mot de passe n’est pas le bon, ou il y a eu trop d’essais. Attendez quelques minutes.';

  @override
  String get failureCode => 'Ce code n’est pas valable. Attendez le suivant.';

  @override
  String get failureApplication => 'Ce compte n’utilise pas cette application.';

  @override
  String get failureSuspended => 'Votre société est suspendue. Contactez votre responsable.';

  @override
  String get failureClock => 'L’heure du téléphone n’a pas pu être vérifiée. Réessayez.';

  @override
  String get failureCurrentPassword =>
      'Le mot de passe actuel n’est pas le bon, ou il y a eu trop d’essais. Attendez quelques minutes.';

  @override
  String get failurePasswordCommon => 'Ce mot de passe est trop courant. Prenez une phrase.';

  @override
  String get failurePasswordLogin => 'Le mot de passe ne doit pas contenir votre identifiant.';

  @override
  String get failurePasswordSimple => 'Ce mot de passe répète les mêmes caractères. Prenez une phrase.';

  @override
  String get failurePasswordSame => 'Choisissez un mot de passe différent de l’actuel.';

  @override
  String get failurePasswordLong => 'Ce mot de passe est trop long : 128 caractères au plus.';

  @override
  String get failureDevice => 'Cet appareil n’est déjà plus connecté.';

  @override
  String passwordTooShort(int count) {
    return 'Il faut au moins $count caractères.';
  }

  @override
  String passwordLength(int length, int count) {
    return '$length caractères sur $count';
  }

  @override
  String devicesSeen(DateTime date, DateTime time) {
    final intl.DateFormat dateDateFormat = intl.DateFormat.yMd(localeName);
    final String dateString = dateDateFormat.format(date);
    final intl.DateFormat timeDateFormat = intl.DateFormat.Hm(localeName);
    final String timeString = timeDateFormat.format(time);

    return 'Vu le $dateString à $timeString';
  }

  @override
  String devicesDisconnected(String name) {
    return '$name est déconnecté.';
  }

  @override
  String devicesDisconnectName(String name) {
    return 'Déconnecter $name';
  }

  @override
  String failureOther(String code) {
    return 'La demande n’a pas abouti ($code).';
  }

  @override
  String get demoAccount => 'Compte de démonstration';
}
