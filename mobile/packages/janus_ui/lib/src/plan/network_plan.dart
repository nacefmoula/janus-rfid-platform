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
  const NetworkPlan({
    super.key,
    this.focus,
    this.drawn = 1,
    this.train,
    this.view,
    this.colors,
    this.numbered = false,
    required this.label,
  });

  /// Écrit le numéro de chaque ligne de métro à son bout, ou celui de la ligne en avant.

  /// Ligne en avant ; les autres pâlissent.
  final String? focus;

  /// Part déjà dessinée, de 0 à 1.
  final double drawn;

  /// Position de la rame sur la ligne en avant, de 0 à 1 ; absente si null.
  final double? train;

  /// Partie du plan à montrer ; tout le centre par défaut.
  final Rect? view;

  final bool numbered;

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
        painter: _PlanPainter(
          colors ?? JanusColors.of(context),
          focus,
          drawn,
          train,
          view ?? center,
          numbered ? Theme.of(context).textTheme.labelSmall : null,
        ),
      ),
    ),
  );
}

/// Mention due aux auteurs du plan, dans le coin bas du dessin.
class PlanCredit extends StatelessWidget {
  const PlanCredit({super.key});

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    return PositionedDirectional(
      end: 0,
      bottom: 0,
      child: Container(
        color: colors.surface,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
        child: Text(
          '© OpenStreetMap contributors',
          textDirection: TextDirection.ltr,
          style: Theme.of(context).textTheme.labelSmall!.copyWith(color: colors.inkSoft),
        ),
      ),
    );
  }
}

class _PlanPainter extends CustomPainter {
  const _PlanPainter(this.colors, this.focus, this.drawn, this.train, this.view, this.numbers);

  final JanusColors colors;
  final String? focus;
  final double drawn;
  final double? train;
  final Rect view;

  /// Style des numéros ; null pour ne pas les écrire.
  final TextStyle? numbers;

  @override
  void paint(Canvas canvas, Size size) {
    // Le plan entier remplit le cadre, quitte à couper les bords. Une ligne en avant, elle, se voit d'un bout à l'autre.
    final wide = size.width / view.width;
    final high = size.height / view.height;
    final scale = focus == null ? math.max(wide, high) : math.min(wide, high);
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
      final color = _onMap(line.color);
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
    if (numbers != null && focus == null && drawn == 1) {
      final shown = Rect.fromCenter(center: view.center, width: size.width * unit, height: size.height * unit);
      for (final line in planLines.where((line) => line.rail)) {
        _number(canvas, line, unit, shown.deflate(16 * unit));
      }
    }
    final front = focus == null ? null : planLines.where((line) => line.code == focus).firstOrNull;
    if (front == null || drawn < 1) {
      return;
    }
    final color = _onMap(front.color);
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

  /// Le numéro se pose sur le bout de la ligne le plus loin du centre : là, les lignes ne se croisent plus.
  void _number(Canvas canvas, PlanLine line, double unit, Rect shown) {
    final stops = [for (final (x, y) in line.stops) Offset(x.toDouble(), y.toDouble())];
    // Si ce bout sort du cadre, le numéro recule jusqu'au premier arrêt visible.
    final fromEnd = stops.first.distance > stops.last.distance ? stops : stops.reversed;
    final at = fromEnd.where(shown.contains).firstOrNull;
    if (at == null) {
      return;
    }
    final color = Color(line.color);
    final text = TextPainter(
      text: TextSpan(
        text: line.code,
        style: numbers!.copyWith(color: JanusColors.inkOn(color), fontSize: 11, height: 1, fontWeight: FontWeight.w700),
      ),
      textDirection: TextDirection.ltr,
    )..layout();
    final size = Size(math.max(18, text.width + 9), 18);
    canvas
      ..save()
      ..translate(at.dx, at.dy)
      ..scale(unit);
    final box = RRect.fromRectAndRadius(
      Rect.fromCenter(center: Offset.zero, width: size.width, height: size.height),
      const Radius.circular(6),
    );
    canvas
      ..drawRRect(box.inflate(1.5), Paint()..color = colors.land)
      ..drawRRect(box, Paint()..color = color);
    text.paint(canvas, Offset(-text.width / 2, -text.height / 2));
    canvas.restore();
    text.dispose();
  }

  /// Deux couleurs du réseau se perdent sur le fond du plan : l'orange de la ligne 3 le jour, le bleu des bus la nuit. Sur le plan
  /// seulement, elles changent de force ; le numéro de la ligne garde la vraie.
  Color _onMap(int color) {
    final night = colors.land.computeLuminance() < 0.2;
    return Color(switch (color) {
      0xFFF59A00 when !night => 0xFFB86E00,
      0xFF3346A8 when night => 0xFF6E80E0,
      _ => color,
    });
  }

  @override
  bool shouldRepaint(_PlanPainter old) =>
      old.colors != colors ||
      old.focus != focus ||
      old.drawn != drawn ||
      old.train != train ||
      old.view != view ||
      old.numbers != numbers;
}
