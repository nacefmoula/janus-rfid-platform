import 'package:material_ui/material_ui.dart';

/// Action principale. Pendant l'attente, elle garde sa place et dit ce qui se passe.
class BusyButton extends StatelessWidget {
  const BusyButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.busy = false,
    this.busyLabel,
    this.style,
    this.icon,
  });

  final String label;
  final String? busyLabel;
  final VoidCallback? onPressed;
  final bool busy;
  final ButtonStyle? style;
  final IconData? icon;

  @override
  Widget build(BuildContext context) => SizedBox(
    width: double.infinity,
    child: FilledButton(
      onPressed: busy ? null : onPressed,
      style: style,
      child: Row(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (busy)
            const Padding(
              padding: EdgeInsetsDirectional.only(end: 12),
              child: SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2.4)),
            )
          else if (icon != null)
            Padding(padding: const EdgeInsetsDirectional.only(end: 10), child: Icon(icon, size: 22)),
          Flexible(child: Text(busy ? busyLabel ?? label : label, textAlign: TextAlign.center)),
        ],
      ),
    ),
  );
}
