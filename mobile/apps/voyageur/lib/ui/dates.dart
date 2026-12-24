import 'package:janus_core/janus_core.dart';

/// Dates écrites comme en Tunisie : mêmes chiffres dans les deux langues, et les noms de mois du pays (جانفي, et non يناير).
class Dates {
  const Dates(this.language);

  static const _days = {
    'fr': ['lundi', 'mardi', 'mercredi', 'jeudi', 'vendredi', 'samedi', 'dimanche'],
    'ar': ['الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة', 'السبت', 'الأحد'],
  };
  static const _months = {
    'fr': [
      'janvier',
      'février',
      'mars',
      'avril',
      'mai',
      'juin',
      'juillet',
      'août',
      'septembre',
      'octobre',
      'novembre',
      'décembre',
    ],
    'ar': ['جانفي', 'فيفري', 'مارس', 'أفريل', 'ماي', 'جوان', 'جويلية', 'أوت', 'سبتمبر', 'أكتوبر', 'نوفمبر', 'ديسمبر'],
  };

  final String language;

  /// « 08/01/2027 », lu de gauche à droite dans les deux langues.
  String short(Day day) => isolate('${_two(day.date)}/${_two(day.month)}/${day.year}');

  /// « vendredi 8 janvier », « الجمعة 8 جانفي ».
  String long(Day day) {
    final date = day.date == 1 && language == 'fr' ? '1er' : '${day.date}';
    return '${_days[language]![day.forDisplay.weekday - 1]} $date ${_months[language]![day.month - 1]}';
  }

  /// Heure de Tunis.
  String time(DateTime instant) {
    final local = tunisTime(instant);
    return isolate('${_two(local.hour)}:${_two(local.minute)}');
  }

  Day dayOf(DateTime instant) {
    final local = tunisTime(instant);
    return Day(local.year, local.month, local.day);
  }

  static String _two(int number) => '$number'.padLeft(2, '0');
}

/// Chaque langue de l'application, écrite dans cette langue.
const Map<String, String> languageNames = {'fr': 'Français', 'ar': 'العربية'};

/// Garde un texte d'une autre écriture entier dans une phrase arabe : « Réseau 30 jours » ne se mélange pas au reste.
String isolate(String text) => '\u2068$text\u2069';
