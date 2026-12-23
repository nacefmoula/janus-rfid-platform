import '../foundation/json.dart';

/// Application Janus sur un téléphone ; le serveur n'admet qu'un rôle dans chacune.
enum JanusApp {
  inspector('CONTROLE'),
  traveller('VOYAGEUR');

  const JanusApp(this.client);

  final String client;
}

/// Personne connectée, telle que le serveur la décrit.
final class Session {
  const Session({
    required this.login,
    required this.displayName,
    required this.organizationName,
    required this.mustChangePassword,
    required this.expiresAt,
  });

  factory Session.read(Json json) => Session(
    login: json.text('login'),
    displayName: json.text('displayName'),
    organizationName: json.textOrNull('organizationName'),
    mustChangePassword: json.textOrNull('pendingStep') == 'password_change_required',
    expiresAt: json.instant('expiresAt'),
  );

  final String login;
  final String displayName;
  final String? organizationName;

  /// Mot de passe provisoire : rien d'autre n'est possible avant de l'avoir remplacé.
  final bool mustChangePassword;
  final DateTime expiresAt;

  Map<String, Object?> toJson() => {
    'login': login,
    'displayName': displayName,
    'organizationName': organizationName,
    'pendingStep': mustChangePassword ? 'password_change_required' : null,
    'expiresAt': expiresAt.toIso8601String(),
  };
}

/// Appareil connecté au compte.
final class ConnectedDevice {
  const ConnectedDevice({
    required this.id,
    required this.client,
    required this.name,
    required this.lastSeenAt,
    required this.current,
  });

  factory ConnectedDevice.read(Json json) => ConnectedDevice(
    id: json.integer('id'),
    client: json.text('client'),
    name: json.textOrNull('deviceName'),
    lastSeenAt: json.instant('lastSeenAt'),
    current: json.flag('current'),
  );

  final int id;

  /// `WEB`, `CONTROLE` ou `VOYAGEUR`.
  final String client;

  /// Nom du téléphone ; absent pour le site.
  final String? name;
  final DateTime lastSeenAt;
  final bool current;
}
