import 'package:flutter/widgets.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';

import '../data/inspection_repository.dart';
import 'duty.dart';

/// Ce que les écrans reçoivent : les dépôts et le lecteur, jamais le réseau ni le disque.
class ControleScope extends InheritedWidget {
  const ControleScope({
    super.key,
    required this.services,
    required this.inspections,
    required this.duty,
    required this.reader,
    required this.scanner,
    required super.child,
  });

  final JanusServices services;
  final InspectionRepository inspections;
  final Duty duty;
  final CardReader reader;
  final CodeScanner scanner;

  static ControleScope of(BuildContext context) => context.getInheritedWidgetOfExactType<ControleScope>()!;

  @override
  bool updateShouldNotify(ControleScope old) => false;
}
