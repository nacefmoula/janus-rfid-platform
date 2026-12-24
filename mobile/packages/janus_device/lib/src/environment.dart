import 'package:flutter/foundation.dart';

/// Réglages écrits dans l'application à sa construction (`--dart-define-from-file`). Rien n'est modifiable sur le téléphone : un
/// réglage qui changerait l'adresse du serveur serait une porte pour un faux serveur.
@immutable
class JanusEnvironment {
  const JanusEnvironment({
    required this.server,
    this.authority = '',
    this.simulation = false,
    this.screenshots = false,
    this.trial = false,
    this.helpPhone = '',
    this.release = kReleaseMode,
  });

  /// Réglages de la construction en cours.
  factory JanusEnvironment.current() => JanusEnvironment(
    server: Uri.tryParse(const String.fromEnvironment('JANUS_SERVER')) ?? Uri(),
    authority: const String.fromEnvironment('JANUS_AUTHORITY'),
    simulation: const bool.fromEnvironment('JANUS_SIMULATION'),
    screenshots: const bool.fromEnvironment('JANUS_SCREENSHOTS'),
    trial: const bool.fromEnvironment('JANUS_TRIAL'),
    helpPhone: const String.fromEnvironment('JANUS_PHONE'),
  );

  final Uri server;

  /// Certificat de l'autorité de l'exploitant (PEM en base64) ; vide pour celles d'Android.
  final String authority;

  /// Cartes de démonstration à l'écran, sans lecteur ni carte.
  final bool simulation;

  /// Autorise les captures d'écran, pour préparer une présentation.
  final bool screenshots;

  /// Application d'essai, qui se présente comme telle. Sans elle, une application publiée refuse les cartes de démonstration et les
  /// captures d'écran.
  final bool trial;

  /// Numéro que le voyageur appelle quand sa carte ne se bloque pas ; vide si l'exploitant n'en donne pas.
  final String helpPhone;
  final bool release;

  /// Ce qui empêche l'application de démarrer ; null si tout est bon.
  String? get problem {
    if (!server.hasScheme || server.host.isEmpty) {
      return 'JANUS_SERVER manque : construisez l’application avec --dart-define-from-file.';
    }
    if (server.scheme != 'https' && (release || server.scheme != 'http')) {
      return 'JANUS_SERVER doit commencer par https:// dans une application publiée.';
    }
    if (server.hasQuery || server.hasFragment || server.userInfo.isNotEmpty) {
      return 'JANUS_SERVER est une adresse simple, sans identifiant ni paramètre.';
    }
    if (release && !trial && (simulation || screenshots)) {
      return 'JANUS_SIMULATION et JANUS_SCREENSHOTS sont réservés aux essais (JANUS_TRIAL).';
    }
    return null;
  }
}
