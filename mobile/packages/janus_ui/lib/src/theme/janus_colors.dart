import 'package:material_ui/material_ui.dart';

/// Couleurs de Janus. L'interface reste neutre : la couleur appartient aux lignes du réseau et aux réponses oui ou non.
@immutable
class JanusColors extends ThemeExtension<JanusColors> {
  const JanusColors({
    required this.ink,
    required this.inkSoft,
    required this.ground,
    required this.surface,
    required this.fill,
    required this.info,
    required this.rule,
    required this.action,
    required this.onAction,
    required this.bar,
    required this.onBar,
    required this.link,
    required this.ok,
    required this.okGround,
    required this.bad,
    required this.badGround,
    required this.warn,
    required this.warnGround,
    required this.water,
    required this.land,
  });

  static const JanusColors light = JanusColors(
    ink: Color(0xFF0E1A33),
    inkSoft: Color(0xFF4A566F),
    ground: Color(0xFFE9EDF3),
    surface: Color(0xFFFFFFFF),
    fill: Color(0xFFE5EAF2),
    info: Color(0xFFD9E5F7),
    rule: Color(0xFFDCE2EB),
    action: Color(0xFF0E1F4D),
    onAction: Color(0xFFFFFFFF),
    bar: Color(0xFF0E1F4D),
    onBar: Color(0xFFFFFFFF),
    link: Color(0xFF0B57C4),
    ok: Color(0xFF07652F),
    okGround: Color(0xFFE0F4E8),
    bad: Color(0xFFA81E1E),
    badGround: Color(0xFFFCE9E8),
    warn: Color(0xFF8A5200),
    warnGround: Color(0xFFFDF1DA),
    water: Color(0xFFCFE1EC),
    land: Color(0xFFEEF1F6),
  );

  /// La nuit, dans une rame : le fond s'assombrit, les réponses gardent leur couleur.
  static const JanusColors dark = JanusColors(
    ink: Color(0xFFEFF3FA),
    inkSoft: Color(0xFFAEB9CE),
    ground: Color(0xFF070E20),
    surface: Color(0xFF121C36),
    fill: Color(0xFF1D2A4A),
    info: Color(0xFF1B2F57),
    rule: Color(0xFF263455),
    action: Color(0xFFDCE6FB),
    onAction: Color(0xFF0B1735),
    bar: Color(0xFF0B1735),
    onBar: Color(0xFFFFFFFF),
    link: Color(0xFF9CC2FF),
    ok: Color(0xFF7FE0A4),
    okGround: Color(0xFF0D3320),
    bad: Color(0xFFFFB0AB),
    badGround: Color(0xFF45161A),
    warn: Color(0xFFFFCF80),
    warnGround: Color(0xFF3D2A08),
    water: Color(0xFF10233C),
    land: Color(0xFF0A1429),
  );

  /// Plein écran d'une réponse : les mêmes de jour et de nuit, lisibles à bout de bras.
  static const Color yes = Color(0xFF07652F);
  static const Color no = Color(0xFFB02020);
  static const Color unsure = Color(0xFFF2B33D);
  static const Color onUnsure = Color(0xFF241700);

  final Color ink;
  final Color inkSoft;
  final Color ground;
  final Color surface;
  final Color fill;
  final Color info;
  final Color rule;
  final Color action;
  final Color onAction;
  final Color bar;
  final Color onBar;
  final Color link;
  final Color ok;
  final Color okGround;
  final Color bad;
  final Color badGround;
  final Color warn;
  final Color warnGround;
  final Color water;
  final Color land;

  static JanusColors of(BuildContext context) => Theme.of(context).extension<JanusColors>()!;

  /// Texte le plus lisible sur la couleur d'une ligne : blanc ou encre.
  static Color inkOn(Color color) {
    final luminance = color.computeLuminance();
    const inkLuminance = 0.0103;
    return 1.05 / (luminance + 0.05) >= (luminance + 0.05) / (inkLuminance + 0.05) ? Colors.white : light.ink;
  }

  @override
  JanusColors copyWith() => this;

  @override
  JanusColors lerp(JanusColors? other, double t) => t < 0.5 || other == null ? this : other;
}
