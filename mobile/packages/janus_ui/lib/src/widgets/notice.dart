import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';

/// Ton d'un message.
enum Tone { info, good, warning, problem }

/// Message à lire : ce qui se passe, puis ce qu'on peut faire. L'icône et le texte portent le sens, jamais la couleur seule.
class Notice extends StatelessWidget {
  const Notice(this.text, {super.key, this.tone = Tone.info, this.action, this.onAction});

  final String text;
  final Tone tone;
  final String? action;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final (ink, ground, icon) = switch (tone) {
      Tone.info => (colors.ink, colors.info, Icons.info_outline_rounded),
      Tone.good => (colors.ok, colors.okGround, Icons.check_circle_outline_rounded),
      Tone.warning => (colors.warn, colors.warnGround, Icons.error_outline_rounded),
      Tone.problem => (colors.bad, colors.badGround, Icons.warning_amber_rounded),
    };
    return Semantics(
      liveRegion: tone != Tone.info,
      container: true,
      child: DecoratedBox(
        decoration: BoxDecoration(color: ground, borderRadius: BorderRadius.circular(Shape.control)),
        child: Padding(
          padding: const EdgeInsetsDirectional.fromSTEB(14, 12, 14, 12),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Icon(icon, color: ink, size: 22),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      text,
                      style: Theme.of(context).textTheme.bodyMedium!.copyWith(color: ink, fontWeight: FontWeight.w500),
                    ),
                    if (action case final action?)
                      TextButton(
                        onPressed: onAction,
                        style: TextButton.styleFrom(
                          padding: EdgeInsets.zero,
                          foregroundColor: ink,
                          alignment: AlignmentDirectional.centerStart,
                        ),
                        child: Text(action, style: const TextStyle(decoration: TextDecoration.underline)),
                      ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
