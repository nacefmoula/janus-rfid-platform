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
  String get signInCode => 'Code à 6 chiffres de l’application d’authentification';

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
      'Quatre ou cinq mots suffisent : une phrase est facile à retenir et difficile à deviner.';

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
  String get accountChangePassword => 'Mot de passe';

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
  String get failureNoConnection => 'Pas de connexion. Vérifiez votre réseau, puis réessayez.';

  @override
  String get failureUntrusted => 'Ce réseau n’est pas sûr : il ne mène pas au serveur de Janus. Changez de réseau.';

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
  String get failureApplication => 'Ce compte est prévu pour une autre application Janus.';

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
  String get failurePasswordLong => 'Ce mot de passe est trop long : 128 caractères au plus.';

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
  String devicesSeen(String date, String time) {
    return 'Vu le $date à $time';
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

  @override
  String get signInForgotten => 'Mot de passe oublié ?';

  @override
  String get accessGivenAgain => 'Votre accès a été refait. Connectez-vous avec le nouveau mot de passe.';

  @override
  String get eraseIncomplete =>
      'Ce téléphone n’a pas pu tout effacer. Votre accès n’y marche plus. Pour finir, effacez les données de l’application dans les réglages d’Android.';

  @override
  String get startProblem => 'Le téléphone n’a pas pu ouvrir la mémoire protégée de l’application.';

  @override
  String get lockTitle => 'Verrouillez d’abord ce téléphone';

  @override
  String get lockText =>
      'Cette application montre des données de la société. Choisissez un code, un schéma ou une empreinte dans les réglages.';

  @override
  String get lockOpen => 'Ouvrir les réglages';

  @override
  String get lockAdvice =>
      'Ce téléphone s’ouvre sans code : la personne qui le trouve voit votre carte et vos trajets.';

  @override
  String get signOutTitle => 'Se déconnecter ?';

  @override
  String get signOutText => 'Il faudra votre mot de passe pour revenir.';

  @override
  String get signOutStay => 'Rester';

  @override
  String get failureExpired =>
      'Ce mot de passe provisoire n’est plus valable : il servait pendant 72 heures. Demandez-en un autre.';

  @override
  String get failureTooMany => 'Trop de demandes en peu de temps. Attendez une minute, puis réessayez.';

  @override
  String lineSpoken(String code) {
    return 'Ligne $code';
  }

  @override
  String get passwordUnknown =>
      'Pas de réponse : votre mot de passe a peut-être déjà changé. Réessayez. Si l’application vous demande de vous reconnecter, essayez d’abord le nouveau.';
}
