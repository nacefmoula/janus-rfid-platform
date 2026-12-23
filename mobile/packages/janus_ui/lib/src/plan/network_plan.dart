import 'dart:math' as math;
import 'dart:ui' as ui;

import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';
import 'plan.g.dart';
import 'plan_line.dart';

/// Tracés lus une seule fois : ils servent à toutes les images d'une animation.
final Path _water = parsePlanPath(planWater);
final Map<String, Path> _paths = {for (final line in planLines) line.code: parsePlanPath(line.path)};
final Map<String, List<ui.PathMetric>> _metrics = {
  for (final entry in _paths.entries) entry.key: entry.value.computeMetrics().toList(),
};

/// Le vrai plan des douze lignes du Grand Tunis. Une ligne peut être mise en avant, et une rame la parcourir.
class NetworkPlan extends StatelessWidget {
  const NetworkPlan({super.key, this.focus, this.drawn = 1, this.train, this.view, this.colors, required this.label});

  /// Ligne en avant ; les autres pâlissent.
  final String? focus;

  /// Part déjà dessinée, de 0 à 1.
  final double drawn;

  /// Position de la rame sur la ligne en avant, de 0 à 1 ; absente si null.
  final double? train;

  /// Partie du plan à montrer ; tout le centre par défaut.
  final Rect? view;

  /// Couleurs du fond ; celles du thème par défaut.
  final JanusColors? colors;
  final String label;

  static const Rect center = Rect.fromLTRB(-1150, -1080, 1330, 1050);

  /// Cadre d'une ligne, avec un peu d'air.
  static Rect around(String code) => (_paths[code]?.getBounds() ?? center).inflate(120);

  @override
  Widget build(BuildContext context) => Semantics(
    image: true,
    label: label,
    child: RepaintBoundary(
      child: CustomPaint(
        size: Size.infinite,
        painter: _PlanPainter(colors ?? JanusColors.of(context), focus, drawn, train, view ?? center),
      ),
    ),
  );
}

class _PlanPainter extends CustomPainter {
  const _PlanPainter(this.colors, this.focus, this.drawn, this.train, this.view);

  final JanusColors colors;
  final String? focus;
  final double drawn;
  final double? train;
  final Rect view;

  @override
  void paint(Canvas canvas, Size size) {
    // Le plan remplit le cadre : ce qui dépasse est coupé, rien n'est déformé.
    final scale = math.max(size.width / view.width, size.height / view.height);
    canvas
      ..clipRect(Offset.zero & size)
      ..drawColor(colors.land, BlendMode.src)
      ..translate(size.width / 2, size.height / 2)
      ..scale(scale)
      ..translate(-view.center.dx, -view.center.dy)
      ..drawPath(_water, Paint()..color = colors.water);
    final unit = 1 / scale;
    for (final (index, line) in planLines.indexed) {
      final strong = focus == null || line.code == focus;
      final part = ((drawn * 1.6) - index * 0.05).clamp(0.0, 1.0);
      if (part == 0) {
        continue;
      }
      final color = Color(line.color);
      final stroke = Paint()
        ..style = PaintingStyle.stroke
        ..strokeCap = StrokeCap.round
        ..strokeJoin = StrokeJoin.round
        ..strokeWidth = (line.rail ? 4.2 : 2.2) * unit * (strong && focus != null ? 1.5 : 1)
        ..color = strong ? color : color.withValues(alpha: 0.22);
      if (part == 1) {
        canvas.drawPath(_paths[line.code]!, stroke);
      } else {
        for (final metric in _metrics[line.code]!) {
          canvas.drawPath(metric.extractPath(0, metric.length * part), stroke);
        }
      }
    }
    final front = focus == null ? null : planLines.where((line) => line.code == focus).firstOrNull;
    if (front == null || drawn < 1) {
      return;
    }
    final color = Color(front.color);
    for (final (x, y) in front.stops) {
      final at = Offset(x.toDouble(), y.toDouble());
      canvas
        ..drawCircle(at, 4.6 * unit, Paint()..color = color)
        ..drawCircle(at, 2.8 * unit, Paint()..color = Colors.white);
    }
    if (train case final position?) {
      final metric = _metrics[front.code]!.first;
      final tangent = metric.getTangentForOffset(metric.length * position.clamp(0, 1));
      if (tangent != null) {
        canvas
          ..save()
          ..translate(tangent.position.dx, tangent.position.dy)
          ..rotate(-tangent.angle);
        final body = RRect.fromRectAndRadius(
          Rect.fromCenter(center: Offset.zero, width: 26 * unit, height: 11 * unit),
          Radius.circular(5.5 * unit),
        );
        canvas
          ..drawRRect(body.inflate(2.5 * unit), Paint()..color = colors.surface)
          ..drawRRect(body, Paint()..color = colors.ink)
          ..restore();
      }
    }
  }

  @override
  bool shouldRepaint(_PlanPainter old) =>
      old.colors != colors || old.focus != focus || old.drawn != drawn || old.train != train || old.view != view;
}
