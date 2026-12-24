import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';

/// Un choix entre deux ou trois réponses courtes, toutes visibles, assez hautes pour le doigt.
class ChoiceRow<T> extends StatelessWidget {
  const ChoiceRow({super.key, required this.options, required this.chosen, required this.onChosen});

  final Map<T, String> options;
  final T chosen;

  /// Null pendant une attente : le choix reste visible, sans pouvoir changer.
  final ValueChanged<T>? onChosen;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final style = Theme.of(context).textTheme.labelLarge!;
    return IntrinsicHeight(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 8,
        children: [
          for (final MapEntry(key: value, value: label) in options.entries)
            Expanded(
              child: Semantics(
                button: true,
                selected: value == chosen,
                inMutuallyExclusiveGroup: true,
                child: Material(
                  color: value == chosen ? colors.action : colors.fill,
                  borderRadius: BorderRadius.circular(Shape.control),
                  clipBehavior: Clip.antiAlias,
                  child: InkWell(
                    onTap: onChosen == null ? null : () => onChosen!(value),
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(minHeight: 52),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
                        child: Center(
                          child: Text(
                            label,
                            textAlign: TextAlign.center,
                            style: style.copyWith(color: value == chosen ? colors.onAction : colors.ink),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }
}
