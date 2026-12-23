import 'package:intl/intl.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'advice.dart';
import 'duty.dart';

/// Réponse à un contrôle, lisible à bout de bras : une couleur, un signe et un mot. Le détail vient en dessous.
class VerdictView extends StatelessWidget {
  const VerdictView({
    super.key,
    required this.inspection,
    required this.duty,
    required this.reported,
    required this.onNext,
    required this.onReport,
  });

  final Inspection inspection;
  final Duty duty;
  final bool reported;
  final VoidCallback onNext;
  final VoidCallback? onReport;

  static (Color ground, Color ink, IconData icon) lookOf(Verdict verdict) => switch (verdict) {
    Verdict.valid => (JanusColors.yes, Colors.white, Icons.check_rounded),
    Verdict.invalid => (JanusColors.no, Colors.white, Icons.close_rounded),
    Verdict.blocked => (JanusColors.no, Colors.white, Icons.block_rounded),
    Verdict.unverified => (JanusColors.unsure, JanusColors.onUnsure, Icons.question_mark_rounded),
    Verdict.refused => (JanusColors.unsure, JanusColors.onUnsure, Icons.priority_high_rounded),
  };

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final (ground, ink, icon) = lookOf(inspection.verdict);
    return Container(
      color: ground,
      width: double.infinity,
      child: Column(
        children: [
          Expanded(
            child: LayoutBuilder(
              builder: (context, size) => SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(Shape.page, 20, Shape.page, 16),
                child: ConstrainedBox(
                  constraints: BoxConstraints(minHeight: size.maxHeight - 36),
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                    children: [
                      Semantics(
                        liveRegion: true,
                        container: true,
                        child: Column(
                          children: [
                            ExcludeSemantics(
                              child: Container(
                                width: (size.maxHeight * 0.16).clamp(56, 92),
                                height: (size.maxHeight * 0.16).clamp(56, 92),
                                decoration: BoxDecoration(color: ink, shape: BoxShape.circle),
                                child: Icon(icon, size: (size.maxHeight * 0.11).clamp(38, 62), color: ground),
                              ),
                            ),
                            const SizedBox(height: 10),
                            Text(
                              verdictText(texts, inspection.verdict),
                              textAlign: TextAlign.center,
                              style: styles.displayLarge!.copyWith(color: ink),
                            ),
                            const SizedBox(height: 8),
                            ConstrainedBox(
                              constraints: const BoxConstraints(maxWidth: 420),
                              child: Text(
                                adviceOf(texts, inspection),
                                textAlign: TextAlign.center,
                                style: styles.bodyLarge!.copyWith(color: ink, fontWeight: FontWeight.w500),
                              ),
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(height: 20),
                      ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 480),
                        child: _Details(inspection: inspection, duty: duty),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(Shape.page, 4, Shape.page, 16),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 480),
              child: _Actions(
                children: [
                  if (reported || onReport != null)
                    SizedBox(
                      width: double.infinity,
                      child: OutlinedButton(
                        onPressed: reported ? null : onReport,
                        style: OutlinedButton.styleFrom(
                          minimumSize: const Size(64, Shape.action),
                          padding: const EdgeInsets.symmetric(horizontal: 12),
                          backgroundColor: Colors.transparent,
                          foregroundColor: ink,
                          disabledForegroundColor: ink,
                          side: BorderSide(color: ink, width: 2),
                        ),
                        child: Text(reported ? texts.reportDone : texts.makeReport, textAlign: TextAlign.center),
                      ),
                    ),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton(
                      onPressed: onNext,
                      style: FilledButton.styleFrom(
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        backgroundColor: ink,
                        foregroundColor: ground == JanusColors.unsure ? Colors.white : ground,
                      ),
                      child: Text(texts.nextCard, textAlign: TextAlign.center),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _Details extends StatelessWidget {
  const _Details({required this.inspection, required this.duty});

  final Inspection inspection;
  final Duty duty;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final answer = inspection.answer;
    final passage = answer?.lastPassage;
    final rows = <(String, String)>[
      if (answer?.productName case final product?) (texts.detailTitle, product),
      if (answer?.lastServiceDay case final day?)
        (texts.detailEnd, DateFormat.yMMMMEEEEd(texts.localeName).format(day.forDisplay)),
      if (answer?.profileName case final profile?) (texts.detailProfile, profile),
      if (answer != null)
        (
          texts.detailPassage,
          passage == null
              ? texts.detailNoPassage
              : texts.passageAt(
                  tunisTime(passage.at),
                  passage.line,
                  duty.stopName((line: passage.line, stop: passage.stop)),
                ),
        ),
      if (inspection.late)
        (texts.detailPlace, texts.checkTime(tunisTime(inspection.at), duty.stopName(inspection.place))),
    ];
    return Panel(
      padding: const EdgeInsets.fromLTRB(16, 6, 16, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (final (index, (label, value)) in rows.indexed) ...[
            if (index > 0) Divider(color: colors.rule),
            _DetailRow(label: label, value: value),
          ],
          if (inspection.verdict == Verdict.valid && answer!.needsProof) ...[
            const SizedBox(height: 4),
            Notice(texts.profileCheck, tone: Tone.warning),
          ],
          const SizedBox(height: 8),
          Text(texts.numberReadHint(inspection.cardEnd), style: Theme.of(context).textTheme.bodySmall),
        ],
      ),
    );
  }
}

class _DetailRow extends StatelessWidget {
  const _DetailRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final styles = Theme.of(context).textTheme;
    final large = largeText(context);
    final name = Text(label, style: styles.bodySmall);
    final content = Text(value, textAlign: large ? TextAlign.start : TextAlign.end, style: styles.titleSmall);
    return MergeSemantics(
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 10),
        child: large
            ? Column(crossAxisAlignment: CrossAxisAlignment.start, children: [name, content])
            : Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(flex: 2, child: name),
                  const SizedBox(width: 10),
                  Expanded(flex: 3, child: content),
                ],
              ),
      ),
    );
  }
}

/// Deux actions côte à côte, ou l'une sous l'autre quand le texte est grand.
class _Actions extends StatelessWidget {
  const _Actions({required this.children});

  final List<Widget> children;

  @override
  Widget build(BuildContext context) => largeText(context)
      ? Column(spacing: 8, children: children)
      : Row(spacing: 10, children: [for (final child in children) Expanded(child: child)]);
}
