import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';

/// Une application d'essai se reconnaît sur tous ses écrans : personne ne la prend pour la vraie.
class TrialBanner extends StatelessWidget {
  const TrialBanner({super.key, required this.enabled, required this.label, required this.child});

  final bool enabled;
  final String label;
  final Widget child;

  @override
  Widget build(BuildContext context) =>
      enabled ? Banner(message: label, location: BannerLocation.topEnd, color: JanusColors.no, child: child) : child;
}
