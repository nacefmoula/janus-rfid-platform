import 'package:flutter/widgets.dart';
import 'package:qr/qr.dart';

/// Dessin d'un code QR, noir sur blanc dans les deux thèmes, avec la marge que les lecteurs demandent.
class QrPicture extends StatelessWidget {
  const QrPicture({super.key, required this.text, required this.label});

  final String text;

  /// Ce qu'un lecteur d'écran annonce à la place du dessin.
  final String label;

  @override
  Widget build(BuildContext context) => Semantics(
    label: label,
    image: true,
    child: AspectRatio(aspectRatio: 1, child: CustomPaint(painter: _QrPainter(text))),
  );
}

class _QrPainter extends CustomPainter {
  _QrPainter(this.text);

  static const int _margin = 4;

  final String text;
  late final QrImage _image = QrImage(QrCode.fromData(data: text, errorCorrectLevel: QrErrorCorrectLevel.L));

  @override
  void paint(Canvas canvas, Size size) {
    final count = _image.moduleCount;
    // Des carrés d'un nombre entier de points : un bord flou gênerait la lecture d'un code dense.
    final side = (size.shortestSide / (count + 2 * _margin)).floorToDouble().clamp(1.0, double.infinity);
    final start = Offset((size.width - side * count) / 2, (size.height - side * count) / 2);
    final ink = Paint()
      ..color = const Color(0xFF000000)
      ..isAntiAlias = false;
    canvas.drawRect(Offset.zero & size, Paint()..color = const Color(0xFFFFFFFF));
    for (var row = 0; row < count; row++) {
      for (var column = 0; column < count; column++) {
        if (_image.isDark(row, column)) {
          canvas.drawRect(start.translate(column * side, row * side) & Size.square(side), ink);
        }
      }
    }
  }

  @override
  bool shouldRepaint(_QrPainter old) => old.text != text;
}
