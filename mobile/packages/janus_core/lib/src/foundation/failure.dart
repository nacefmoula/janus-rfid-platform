/// Ce qui a empêché une demande d'aboutir. L'écran choisit ses mots ; ici, seulement la nature du problème.
sealed class Failure implements Exception {
  const Failure();

  /// Recommencer plus tard, sans rien changer, peut réussir.
  bool get canRetry;
}

/// Aucune réponse du serveur : pas de réseau, serveur arrêté ou trop lent. La demande a pu arriver quand même.
final class NoConnection extends Failure {
  const NoConnection();

  @override
  bool get canRetry => true;

  @override
  String toString() => 'NoConnection';
}

/// Le serveur ne prouve pas son identité : certificat refusé. On n'envoie rien.
final class UntrustedServer extends Failure {
  const UntrustedServer();

  @override
  bool get canRetry => true;

  @override
  String toString() => 'UntrustedServer';
}

/// La session est finie ou a été coupée : il faut se reconnecter.
final class SessionEnded extends Failure {
  const SessionEnded({this.givenAgain = false});

  /// L'accès a été refait, au guichet ou par un responsable. Si la personne ne l'a pas demandé, elle doit le savoir.
  final bool givenAgain;

  @override
  bool get canRetry => false;

  @override
  String toString() => 'SessionEnded';
}

/// Le serveur a répondu non, avec sa raison.
final class Refused extends Failure {
  const Refused(this.status, this.code, {this.retryAfter});

  /// Statut HTTP.
  final int status;

  /// Raison bornée du serveur (`card_not_found`…).
  final String code;

  /// Attente demandée par le serveur.
  final Duration? retryAfter;

  @override
  bool get canRetry => status == 429 || status >= 500;

  /// Le même envoi serait toujours refusé. Un 401 ou un 403 parle du compte, pas de l'envoi : il se règle, puis l'envoi repart.
  bool get isFinal => status >= 400 && status < 500 && !const {401, 403, 408, 425, 429}.contains(status);

  @override
  String toString() => 'Refused($status, $code)';
}

/// Réponse illisible : l'application et le serveur n'ont pas la même version.
final class Unreadable extends Failure {
  const Unreadable(this.detail);

  /// Ce qui manque, sans contenu personnel.
  final String detail;

  @override
  bool get canRetry => false;

  @override
  String toString() => 'Unreadable($detail)';
}

/// Le téléphone lui-même ne suit pas : plus de place, mémoire abîmée ou coffre indisponible.
final class PhoneFailure extends Failure {
  const PhoneFailure(this.detail);

  final String detail;

  @override
  bool get canRetry => false;

  @override
  String toString() => 'PhoneFailure($detail)';
}
