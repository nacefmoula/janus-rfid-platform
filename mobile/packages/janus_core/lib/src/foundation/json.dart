import 'failure.dart';

/// Lecture stricte d'un objet JSON du serveur. Un champ absent ou d'un autre type donne [Unreadable] avec son nom, jamais une
/// valeur devinée.
extension type const Json(Map<String, Object?> _map) {
  /// Objet lu, ou [Unreadable].
  factory Json.from(Object? value, [String name = 'body']) =>
      value is Map<String, Object?> ? Json(value) : throw Unreadable(name);

  T _read<T>(String name) {
    final value = _map[name];
    return value is T ? value : throw Unreadable(name);
  }

  String text(String name) => _read(name);
  String? textOrNull(String name) => _read(name);
  int integer(String name) => _read(name);
  int? integerOrNull(String name) => _read(name);
  bool flag(String name) => _read(name);

  DateTime instant(String name) => DateTime.tryParse(text(name))?.toUtc() ?? (throw Unreadable(name));
  DateTime? instantOrNull(String name) => _map[name] == null ? null : instant(name);

  /// Journée civile, sans heure ni fuseau : « 2026-12-23 ».
  Day day(String name) => Day.tryParse(text(name)) ?? (throw Unreadable(name));
  Day? dayOrNull(String name) => _map[name] == null ? null : day(name);

  Json object(String name) => Json.from(_map[name], name);
  Json? objectOrNull(String name) => _map[name] == null ? null : object(name);

  List<T> list<T>(String name, T Function(Json item) read) => listOf(_map[name], read, name);

  List<String> texts(String name) => [
    for (final item in _read<List<Object?>>(name)) item is String ? item : throw Unreadable(name),
  ];

  /// Liste d'objets, à la racine d'une réponse ou dans un champ.
  static List<T> listOf<T>(Object? value, T Function(Json item) read, [String name = 'body']) => value is List<Object?>
      ? List.unmodifiable(value.map((item) => read(Json.from(item, name))))
      : throw Unreadable(name);
}

/// Journée de service. Une date sans heure n'a pas de fuseau : la comparer à une heure serait une erreur.
final class Day implements Comparable<Day> {
  const Day(this.year, this.month, this.date);

  static final RegExp _shape = RegExp(r'^(\d{4})-(\d{2})-(\d{2})$');

  static Day? tryParse(String text) {
    final match = _shape.firstMatch(text);
    if (match == null) {
      return null;
    }
    final day = Day(int.parse(match[1]!), int.parse(match[2]!), int.parse(match[3]!));
    return day.toString() == text && day._utc.month == day.month && day._utc.day == day.date ? day : null;
  }

  final int year;
  final int month;
  final int date;

  DateTime get _utc => DateTime.utc(year, month, date);

  /// Minuit universel de cette journée : pour écrire la date, jamais pour la comparer à une heure.
  DateTime get forDisplay => _utc;

  /// Nombre de jours de [other] à cette journée.
  int since(Day other) => _utc.difference(other._utc).inDays;

  Day addDays(int days) {
    final moved = _utc.add(Duration(days: days));
    return Day(moved.year, moved.month, moved.day);
  }

  bool operator <(Day other) => compareTo(other) < 0;
  bool operator >(Day other) => compareTo(other) > 0;

  @override
  int compareTo(Day other) => _utc.compareTo(other._utc);

  @override
  bool operator ==(Object other) => other is Day && other.year == year && other.month == month && other.date == date;

  @override
  int get hashCode => Object.hash(year, month, date);

  @override
  String toString() => '${'$year'.padLeft(4, '0')}-${'$month'.padLeft(2, '0')}-${'$date'.padLeft(2, '0')}';
}
