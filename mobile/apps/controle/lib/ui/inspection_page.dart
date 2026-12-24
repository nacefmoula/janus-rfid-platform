import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'report_sheet.dart';
import 'scope.dart';
import 'verdict_view.dart';

/// Un contrôle de la journée, relu plus tard : le constat oublié sur le moment peut encore se faire.
class InspectionPage extends StatefulWidget {
  const InspectionPage({super.key, required this.scope, required this.inspection, required this.reported});

  final ControleScope scope;
  final Inspection inspection;

  /// Le serveur a déjà le constat de ce contrôle.
  final bool reported;

  static Future<void> open(BuildContext context, Inspection inspection, {bool reported = false}) {
    final scope = ControleScope.of(context);
    return Navigator.of(context).push(
      MaterialPageRoute<void>(
        builder: (_) => InspectionPage(scope: scope, inspection: inspection, reported: reported),
      ),
    );
  }

  @override
  State<InspectionPage> createState() => _InspectionPageState();
}

class _InspectionPageState extends State<InspectionPage> {
  String? _said;

  Future<void> _report(Inspection inspection) async {
    final said = await askReport(context, inspection);
    if (said != null && mounted) {
      setState(() => _said = said);
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    return AnimatedBuilder(
      animation: widget.scope.duty,
      builder: (context, _) {
        final inspections = widget.scope.inspections;
        final inspection = inspections.find(widget.inspection.requestId) ?? widget.inspection;
        return Scaffold(
          appBar: AppBar(title: Text(texts.checkedAt(tunisTime(inspection.at)))),
          body: SafeArea(
            top: false,
            child: VerdictView(
              inspection: inspection,
              duty: widget.scope.duty,
              reported: widget.reported || inspections.isReported(inspection),
              said: _said,
              nextLabel: MaterialLocalizations.of(context).backButtonTooltip,
              onNext: () => Navigator.of(context).pop(),
              onReport: inspection.verdict == Verdict.refused ? null : () => unawaited(_report(inspection)),
            ),
          ),
        );
      },
    );
  }
}
