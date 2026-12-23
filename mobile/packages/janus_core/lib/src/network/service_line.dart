import '../foundation/json.dart';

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
    stops: json.list('stops', (stop) => (code: stop.text('code'), name: stop.text('name'))),
  );

  final String code;
  final String name;
  final String mode;
  final String color;
  final List<({String code, String name})> stops;

  String stopName(String code) => stops.where((stop) => stop.code == code).firstOrNull?.name ?? code;
}
