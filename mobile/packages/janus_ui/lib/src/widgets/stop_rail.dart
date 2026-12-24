import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';

/// Morceau de ligne à côté du nom d'un arrêt : mis bout à bout, ils dessinent toute la ligne.
class StopRail extends StatelessWidget {
  const StopRail({super.key, required this.color, required this.first, required this.last, this.width = 36});

  final Color color;
  final bool first;
  final bool last;
  final double width;

  @override
  Widget build(BuildContext context) => ExcludeSemantics(
    child: SizedBox(
      width: width,
      child: CustomPaint(
        size: Size.infinite,
        painter: _StopPainter(color: color, ground: JanusColors.of(context).surface, first: first, last: last),
      ),
    ),
  );
}

class _StopPainter extends CustomPainter {
  const _StopPainter({required this.color, required this.ground, required this.first, required this.last});

  final Color color;
  final Color ground;
  final bool first;
  final bool last;

  @override
  void paint(Canvas canvas, Size size) {
    final center = size.center(Offset.zero);
    final rail = Paint()
      ..color = color
      ..strokeWidth = 6;
    if (!first) {
      canvas.drawLine(Offset(center.dx, 0), center, rail);
    }
    if (!last) {
      canvas.drawLine(center, Offset(center.dx, size.height), rail);
    }
    final end = first || last;
    canvas
      ..drawCircle(center, end ? 11 : 8, Paint()..color = color)
      ..drawCircle(center, end ? 5.5 : 4.5, Paint()..color = ground);
  }

  @override
  bool shouldRepaint(_StopPainter old) =>
      old.color != color || old.first != first || old.last != last || old.ground != ground;
}
