import 'dart:ui';

import 'package:flutter/foundation.dart';

/// Une ligne du plan : son tracé et ses arrêts, dans le repère du dessin (une unité vaut 10 m, y descend).
@immutable
class PlanLine {
  const PlanLine({
    required this.code,
    required this.rail,
    required this.color,
    required this.path,
    required this.stops,
  });

  final String code;

  /// Métro ou TGM ; faux pour un bus.
  final bool rail;
  final int color;
  final String path;
  final List<(int, int)> stops;
}

/// Lit un tracé écrit avec `M`, `l` et `z`, les seules commandes du plan.
Path parsePlanPath(String text) {
  final path = Path();
  for (final match in RegExp(r'([Mlz])((?:-?\d+[ ,]?)*)').allMatches(text)) {
    final numbers = [for (final number in RegExp(r'-?\d+').allMatches(match[2]!)) double.parse(number[0]!)];
    if (match[1] == 'z') {
      path.close();
    }
    for (var i = 0; i + 1 < numbers.length; i += 2) {
      if (match[1] == 'M') {
        path.moveTo(numbers[i], numbers[i + 1]);
      } else {
        path.relativeLineTo(numbers[i], numbers[i + 1]);
      }
    }
  }
  return path;
}
