import '../foundation/json.dart';

/// Arrêt d'une ligne. Son nom arabe peut manquer : le français, toujours là, le remplace.
final class Stop {
  const Stop({required this.code, required this.name, this.arabicName});

  factory Stop.read(Json json) =>
      Stop(code: json.text('code'), name: json.text('name'), arabicName: json.textOrNull('arabicName'));

  final String code;
  final String name;
  final String? arabicName;

  String nameIn(String language) => language == 'ar' ? arabicName ?? name : name;
}

/// Ligne en service, avec ses arrêts dans l'ordre.
final class ServiceLine {
  const ServiceLine({
    required this.code,
    required this.name,
    required this.mode,
    required this.color,
    required this.stops,
  });

  factory ServiceLine.read(Json json) => ServiceLine(
    code: json.text('code'),
    name: json.text('name'),
    mode: json.text('mode'),
    color: json.text('color'),
    stops: json.list('stops', Stop.read),
  );

  final String code;
  final String name;
  final String mode;
  final String color;
  final List<Stop> stops;

  /// Nom d'un arrêt ; son code s'il n'est plus sur la ligne.
  String stopName(String code, [String language = 'fr']) =>
      stops.where((stop) => stop.code == code).firstOrNull?.nameIn(language) ?? code;
}
