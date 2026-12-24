import 'dart:async';
import 'dart:math' as math;

import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/traveller.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';

/// La carte telle qu'elle est imprimée. Toucher la carte la retourne : le numéro entier est au dos, pour le dicter au guichet.
class CardPicture extends StatefulWidget {
  const CardPicture({super.key, required this.card});

  final TravelCard card;

  static const double ratio = 1200 / 757;

  @override
  State<CardPicture> createState() => _CardPictureState();
}

class _CardPictureState extends State<CardPicture> with SingleTickerProviderStateMixin {
  late final AnimationController _turn = AnimationController(vsync: this, duration: const Duration(milliseconds: 520));

  @override
  void dispose() {
    _turn.dispose();
    super.dispose();
  }

  void _flip() {
    final back = _turn.value < 0.5;
    if (MediaQuery.disableAnimationsOf(context)) {
      _turn.value = back ? 1 : 0;
    } else {
      unawaited(back ? _turn.forward() : _turn.reverse());
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    return AnimatedBuilder(
      animation: _turn,
      builder: (context, _) {
        final angle = Curves.easeInOutCubic.transform(_turn.value) * math.pi;
        final back = angle > math.pi / 2;
        return Column(
          children: [
            GestureDetector(
              onTap: _flip,
              excludeFromSemantics: true,
              child: Transform(
                alignment: Alignment.center,
                transform: Matrix4.identity()
                  ..setEntry(3, 2, 0.0011)
                  ..rotateY(back ? angle - math.pi : angle),
                child: AspectRatio(
                  aspectRatio: CardPicture.ratio,
                  child: back ? _Back(card: widget.card) : _Front(card: widget.card),
                ),
              ),
            ),
            const SizedBox(height: 2),
            // Le geste sur la carte ne se devine pas : un bouton le dit.
            TextButton.icon(
              onPressed: _flip,
              icon: const Icon(Icons.flip_camera_android_rounded, size: 20),
              label: Text(back ? texts.cardShowFront : texts.cardShowNumber),
            ),
          ],
        );
      },
    );
  }
}

class _Front extends StatelessWidget {
  const _Front({required this.card});

  final TravelCard card;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final ink = card.family == FareFamily.civil ? Colors.white : const Color(0xFF15171C);
    final picture = Image.asset(
      'assets/cards/card-${card.family.picture}.webp',
      fit: BoxFit.cover,
      excludeFromSemantics: true,
    );
    return LayoutBuilder(
      builder: (context, size) => ClipRRect(
        borderRadius: BorderRadius.circular(size.maxWidth * 0.046),
        child: Stack(
          fit: StackFit.expand,
          children: [
            // Une carte qui ne sert plus perd ses couleurs.
            if (card.usable)
              picture
            else
              ColorFiltered(
                colorFilter: const ColorFilter.matrix([
                  0.17,
                  0.57,
                  0.06,
                  0,
                  0,
                  0.17,
                  0.57,
                  0.06,
                  0,
                  0,
                  0.17,
                  0.57,
                  0.06,
                  0,
                  0,
                  0,
                  0,
                  0,
                  1,
                  0,
                ]),
                child: picture,
              ),
            Positioned(
              left: size.maxWidth * 0.054,
              right: size.maxWidth * 0.054,
              bottom: size.maxHeight * 0.06,
              // La carte est imprimée ainsi : son texte ne change ni de sens ni de taille.
              child: MediaQuery.withNoTextScaling(
                child: DefaultTextStyle.merge(
                  textAlign: TextAlign.left,
                  style: Theme.of(context).textTheme.titleMedium!.copyWith(color: ink, height: 1.2),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text(
                        card.fareIn(texts.localeName) ?? '',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(fontSize: size.maxWidth * 0.048),
                      ),
                      Text(
                        texts.cardEnd(card.end),
                        maxLines: 1,
                        style: TextStyle(fontSize: size.maxWidth * 0.036, fontWeight: FontWeight.w500),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _Back extends StatelessWidget {
  const _Back({required this.card});

  final TravelCard card;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    return LayoutBuilder(
      builder: (context, size) => DecoratedBox(
        decoration: BoxDecoration(
          color: JanusColors.light.bar,
          borderRadius: BorderRadius.circular(size.maxWidth * 0.046),
        ),
        child: Padding(
          padding: EdgeInsets.all(size.maxWidth * 0.06),
          child: MediaQuery.withClampedTextScaling(
            maxScaleFactor: 1.2,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Text(texts.cardNumber, style: styles.bodySmall!.copyWith(color: Colors.white)),
                const SizedBox(height: 4),
                FittedBox(
                  child: Text(
                    card.spaced,
                    textDirection: TextDirection.ltr,
                    style: styles.headlineMedium!.copyWith(color: Colors.white),
                  ),
                ),
                const SizedBox(height: 14),
                if (card.lastDay case final day?)
                  Text(
                    texts.cardUntil(Dates(texts.localeName).short(day)),
                    style: styles.bodySmall!.copyWith(color: Colors.white),
                  ),
                Text(texts.cardPersonal, style: styles.bodySmall!.copyWith(color: Colors.white)),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// Jours restants : le tour du cadran vaut un mois.
class DaysRing extends StatelessWidget {
  const DaysRing({super.key, required this.left});

  final int left;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    return SizedBox.square(
      dimension: 108,
      child: CustomPaint(
        painter: _RingPainter(
          part: (left / 30).clamp(0, 1),
          color: left <= 7 ? colors.warn : colors.ok,
          rest: colors.fill,
        ),
        child: Center(
          child: MediaQuery.withClampedTextScaling(
            maxScaleFactor: 1.3,
            child: Text('$left', style: Theme.of(context).textTheme.displayMedium),
          ),
        ),
      ),
    );
  }
}

class _RingPainter extends CustomPainter {
  const _RingPainter({required this.part, required this.color, required this.rest});

  final double part;
  final Color color;
  final Color rest;

  @override
  void paint(Canvas canvas, Size size) {
    final box = (Offset.zero & size).deflate(6);
    Paint stroke(Color color) => Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = 10
      ..strokeCap = StrokeCap.round
      ..color = color;
    canvas
      ..drawArc(box, 0, math.pi * 2, false, stroke(rest))
      ..drawArc(box, -math.pi / 2, math.pi * 2 * part, false, stroke(color));
  }

  @override
  bool shouldRepaint(_RingPainter old) => old.part != part || old.color != color || old.rest != rest;
}
