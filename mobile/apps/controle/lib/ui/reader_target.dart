import 'dart:async';
import 'dart:math' as math;

import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

/// Cible du lecteur : les deux vantaux de Janus, entourés d'ondes tant que le téléphone écoute.
class ReaderTarget extends StatefulWidget {
  const ReaderTarget({super.key, required this.busy, required this.listening, this.size = 208});

  final bool busy;
  final bool listening;
  final double size;

  @override
  State<ReaderTarget> createState() => _ReaderTargetState();
}

class _ReaderTargetState extends State<ReaderTarget> with SingleTickerProviderStateMixin {
  late final AnimationController _wave = AnimationController(vsync: this, duration: const Duration(milliseconds: 2600));

  void _follow() {
    if (widget.listening && !MediaQuery.disableAnimationsOf(context) && TickerMode.valuesOf(context).enabled) {
      if (!_wave.isAnimating) {
        unawaited(_wave.repeat());
      }
    } else {
      _wave.stop();
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _follow();
  }

  @override
  void didUpdateWidget(ReaderTarget old) {
    super.didUpdateWidget(old);
    _follow();
  }

  @override
  void dispose() {
    _wave.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    return ExcludeSemantics(
      child: RepaintBoundary(
        child: SizedBox.square(
          dimension: widget.size,
          child: AnimatedBuilder(
            animation: _wave,
            builder: (context, child) => CustomPaint(
              painter: _WavePainter(
                color: colors.ink,
                ground: colors.bar,
                progress: _wave.value,
                listening: widget.listening,
              ),
              child: child,
            ),
            child: Center(
              child: TweenAnimationBuilder<double>(
                tween: Tween(end: widget.busy ? 1 : 0),
                duration: const Duration(milliseconds: 260),
                curve: Curves.easeOutBack,
                builder: (context, opening, _) =>
                    JanusMark(size: widget.size * 0.34, color: colors.onBar, opening: math.max(0, opening)),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _WavePainter extends CustomPainter {
  const _WavePainter({required this.color, required this.ground, required this.progress, required this.listening});

  final Color color;
  final Color ground;
  final double progress;
  final bool listening;

  @override
  void paint(Canvas canvas, Size size) {
    final center = size.center(Offset.zero);
    final inner = size.width * 0.29;
    final outer = size.width * 0.5;
    if (listening) {
      for (var wave = 0; wave < 3; wave++) {
        final part = (progress + wave / 3) % 1;
        canvas.drawCircle(
          center,
          inner + (outer - inner) * Curves.easeOut.transform(part),
          Paint()
            ..style = PaintingStyle.stroke
            ..strokeWidth = 2.5
            ..color = color.withValues(alpha: 0.34 * (1 - part)),
        );
      }
    }
    canvas.drawCircle(center, inner, Paint()..color = ground);
  }

  @override
  bool shouldRepaint(_WavePainter old) =>
      old.progress != progress || old.listening != listening || old.color != color || old.ground != ground;
}
