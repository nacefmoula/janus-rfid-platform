/// Heure de Tunis, quel que soit le réglage du téléphone : une heure de plus que le temps universel, toute l'année.
///
/// La Tunisie n'a plus d'heure d'été depuis 2009. Le serveur, lui, garde la règle officielle du fuseau.
DateTime tunisTime(DateTime instant) => instant.toUtc().add(const Duration(hours: 1));
