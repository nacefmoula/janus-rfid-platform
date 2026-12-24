import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../theme/janus_colors.dart';

/// Couleur écrite par le serveur (`#0f7b3c`) ; un gris si elle est illisible.
Color lineColor(String hex) {
  final value = RegExp(r'^#[0-9a-fA-F]{6}$').hasMatch(hex) ? int.parse(hex.substring(1), radix: 16) : 0x4A566F;
  return Color(0xFF000000 | value);
}

/// Pastille d'une ligne : sa couleur est celle du plan, son numéro est toujours écrit.
class LineBadge extends StatelessWidget {
  const LineBadge({super.key, required this.code, required this.color, this.size = 32, this.spoken});

  /// Ce que lit un lecteur d'écran : « Ligne 4 », et non « 4 ».
  final String? spoken;

  final String code;
  final Color color;
  final double size;

  @override
  Widget build(BuildContext context) => Container(
    constraints: BoxConstraints(minWidth: size, minHeight: size),
    padding: EdgeInsets.symmetric(horizontal: size * 0.25, vertical: size * 0.12),
    decoration: BoxDecoration(
      color: color,
      borderRadius: BorderRadius.circular(code.length > 2 ? size / 2 : size * 0.28),
    ),
    child: Center(
      widthFactor: 1,
      heightFactor: 1,
      child: Text(
        code,
        semanticsLabel: spoken ?? UiTexts.of(context).lineSpoken(code),
        // Un code de ligne s'écrit de gauche à droite dans toutes les langues.
        textDirection: TextDirection.ltr,
        style: Theme.of(context).textTheme.labelLarge!.copyWith(
          color: JanusColors.inkOn(color),
          fontSize: size * (code.length > 2 ? 0.44 : 0.5),
          fontWeight: FontWeight.w700,
          height: 1.1,
        ),
      ),
    ),
  );
}
