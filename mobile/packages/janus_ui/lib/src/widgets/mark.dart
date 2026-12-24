import 'package:material_ui/material_ui.dart';

/// Marque Janus : un disque ouvert en son milieu, comme deux vantaux.
class JanusMark extends StatelessWidget {
  const JanusMark({super.key, this.size = 28, this.color = Colors.white, this.opening = 0});

  final double size;
  final Color color;

  /// De 0 (fermé) à 1 (ouvert) : les vantaux s'écartent quand quelqu'un passe.
  final double opening;

  @override
  Widget build(BuildContext context) => ExcludeSemantics(
    child: CustomPaint(size: Size.square(size), painter: _MarkPainter(color, opening)),
  );
}

class _MarkPainter extends CustomPainter {
  const _MarkPainter(this.color, this.opening);

  final Color color;
  final double opening;

  @override
  void paint(Canvas canvas, Size size) {
    canvas.scale(size.width / 40);
    final paint = Paint()..color = color;
    final gap = 2.5 + 3.5 * opening;
    final disc = Rect.fromCircle(center: const Offset(20, 20), radius: 16.2);
    for (final side in const [-1.0, 1.0]) {
      canvas
        ..save()
        ..translate(side * (gap - 2.5), 0)
        ..clipRect(side < 0 ? const Rect.fromLTRB(0, 0, 17.5, 40) : const Rect.fromLTRB(22.5, 0, 40, 40))
        ..drawOval(disc, paint)
        ..restore();
    }
  }

  @override
  bool shouldRepaint(_MarkPainter old) => old.color != color || old.opening != opening;
}
