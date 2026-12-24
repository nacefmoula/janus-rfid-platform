import 'json.dart';

/// Heure de Tunis, quel que soit le réglage du téléphone : une heure de plus que le temps universel, toute l'année.
///
/// La Tunisie n'a plus d'heure d'été depuis 2009. Le serveur, lui, garde la règle officielle du fuseau.
DateTime tunisTime(DateTime instant) => instant.toUtc().add(const Duration(hours: 1));

/// Heure à laquelle une journée de service se termine. Le réseau peut la régler ; le serveur la connaît, et chaque réponse porte la
/// journée. Ici, elle ne sert qu'aux moments sans réseau.
const int _serviceDayEnd = 3;

/// Journée de service d'un instant : le dernier métro après minuit appartient encore à la veille.
Day serviceDayOf(DateTime instant) {
  final local = tunisTime(instant).subtract(const Duration(hours: _serviceDayEnd));
  return Day(local.year, local.month, local.day);
}
