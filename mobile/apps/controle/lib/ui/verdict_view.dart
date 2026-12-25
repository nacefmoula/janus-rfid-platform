import 'package:intl/intl.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'advice.dart';
import 'duty.dart';
import 'pass_panel.dart';

/// Réponse à un contrôle, lisible à bout de bras : une couleur, un signe et un mot. Le détail vient en dessous, ou à côté quand le
/// téléphone est couché.
class VerdictView extends StatelessWidget {
  const VerdictView({
    super.key,
    required this.inspection,
    required this.duty,
    required this.reported,
    required this.nextLabel,
    required this.onNext,
    required this.onReport,
    this.said,
  });

  final Inspection inspection;
  final Duty duty;
  final bool reported;
  final String nextLabel;
  final VoidCallback onNext;

  /// Null quand ce contrôle ne peut pas porter de constat.
  final VoidCallback? onReport;

  /// Ce qui vient d'arriver au constat.
  final String? said;

  static (Color ground, Color ink, IconData icon) lookOf(Verdict verdict) => switch (verdict) {
    Verdict.valid => (JanusColors.yes, Colors.white, Icons.check_rounded),
    Verdict.invalid => (JanusColors.no, Colors.white, Icons.close_rounded),
    Verdict.blocked => (JanusColors.no, Colors.white, Icons.block_rounded),
    Verdict.unverified => (JanusColors.unsure, JanusColors.onUnsure, Icons.question_mark_rounded),
    Verdict.refused => (JanusColors.unsure, JanusColors.onUnsure, Icons.priority_high_rounded),
  };

  @override
  Widget build(BuildContext context) => ColoredBox(
    color: lookOf(inspection.verdict).$1,
    child: LayoutBuilder(
      builder: (context, size) {
        final lying = size.maxHeight < 420 && size.maxWidth > size.maxHeight * 1.4;
        final details = Padding(
          padding: const EdgeInsets.only(bottom: 16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: 12,
            children: [
              if (said case final said?) Notice(said, tone: Tone.good),
              if (inspection.isPass)
                PassPanel(inspection: inspection, duty: duty)
              else
                _Details(inspection: inspection, duty: duty),
            ],
          ),
        );
        if (lying) {
          return Row(
            children: [
              Expanded(
                child: Center(
                  child: SingleChildScrollView(
                    padding: const EdgeInsets.symmetric(horizontal: Shape.page, vertical: 8),
                    child: _Answer(inspection: inspection, sign: 52, lying: true),
                  ),
                ),
              ),
              Expanded(
                child: Column(
                  children: [
                    Expanded(
                      child: SingleChildScrollView(
                        padding: const EdgeInsetsDirectional.fromSTEB(0, 14, Shape.page, 0),
                        child: details,
                      ),
                    ),
                    Padding(
                      padding: const EdgeInsetsDirectional.fromSTEB(0, 10, Shape.page, 12),
                      child: _actions(context),
                    ),
                  ],
                ),
              ),
            ],
          );
        }
        return Column(
          children: [
            Expanded(
              child: LayoutBuilder(
                builder: (context, room) => SingleChildScrollView(
                  padding: const EdgeInsets.fromLTRB(Shape.page, 20, Shape.page, 0),
                  child: ConstrainedBox(
                    constraints: BoxConstraints(minHeight: room.maxHeight - 20),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                      children: [
                        _Answer(inspection: inspection, sign: (room.maxHeight * 0.16).clamp(56, 92)),
                        const SizedBox(height: 20),
                        ConstrainedBox(constraints: const BoxConstraints(maxWidth: 480), child: details),
                      ],
                    ),
                  ),
                ),
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(Shape.page, 4, Shape.page, 16),
              child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 480), child: _actions(context)),
            ),
          ],
        );
      },
    ),
  );

  Widget _actions(BuildContext context) {
    final texts = Texts.of(context);
    final (ground, ink, _) = lookOf(inspection.verdict);
    return _Actions(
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
            child: Text(nextLabel, textAlign: TextAlign.center),
          ),
        ),
      ],
    );
  }
}

/// Le signe, le mot, puis ce qu'il faut dire ou faire. Un non a la forme d'un panneau d'arrêt : elle se reconnaît sans la couleur.
class _Answer extends StatelessWidget {
  const _Answer({required this.inspection, required this.sign, this.lying = false});

  final Inspection inspection;
  final double sign;

  /// Le signe et le mot côte à côte, quand la hauteur manque.
  final bool lying;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final verdict = inspection.verdict;
    final (ground, ink, icon) = VerdictView.lookOf(verdict);
    final stop = verdict == Verdict.invalid || verdict == Verdict.blocked;
    final proof = verdict == Verdict.valid && (inspection.answer?.needsProof ?? false);
    final drawing = ExcludeSemantics(
      child: Container(
        width: sign,
        height: sign,
        decoration: ShapeDecoration(
          color: ink,
          shape: stop ? const StarBorder.polygon(sides: 8, rotation: 22.5) : const CircleBorder(),
        ),
        child: Icon(icon, size: sign * 0.68, color: ground),
      ),
    );
    // Le mot est déjà immense : agrandi encore, il se couperait et cacherait la raison.
    final word = MediaQuery.withClampedTextScaling(
      maxScaleFactor: 1.25,
      child: Text(
        verdictText(texts, verdict, isPass: inspection.isPass),
        textAlign: TextAlign.center,
        style: styles.displayLarge!.copyWith(color: ink),
      ),
    );
    return Semantics(
      liveRegion: true,
      container: true,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (lying)
            FittedBox(
              fit: BoxFit.scaleDown,
              child: Row(mainAxisSize: MainAxisSize.min, spacing: 14, children: [drawing, word]),
            )
          else ...[
            drawing,
            const SizedBox(height: 10),
            word,
          ],
          const SizedBox(height: 8),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 420),
            child: proof
                ? _Proof(text: texts.adviceProof(inspection.answer!.profileName ?? ''))
                : Text(
                    adviceOf(texts, inspection),
                    textAlign: TextAlign.center,
                    style: styles.bodyLarge!.copyWith(color: ink, fontWeight: FontWeight.w500),
                  ),
          ),
        ],
      ),
    );
  }
}

/// Un oui sous condition : la seule chose qui reste à vérifier, à la place de « peut voyager ».
class _Proof extends StatelessWidget {
  const _Proof({required this.text});

  final String text;

  @override
  Widget build(BuildContext context) => Container(
    margin: const EdgeInsets.only(top: 6),
    padding: const EdgeInsets.symmetric(horizontal: 18, vertical: 13),
    decoration: BoxDecoration(color: JanusColors.unsure, borderRadius: BorderRadius.circular(Shape.control)),
    child: Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        const Icon(Icons.badge_outlined, color: JanusColors.onUnsure, size: 28),
        const SizedBox(width: 12),
        Flexible(
          child: Text(
            text,
            style: Theme.of(context).textTheme.titleLarge!.copyWith(color: JanusColors.onUnsure, height: 1.25),
          ),
        ),
      ],
    ),
  );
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
    final brief = answer?.brief ?? true;
    final rows = <(String, String)>[
      if (answer?.productName case final product?) (texts.detailTitle, product),
      if (answer?.lastServiceDay case final day?)
        (texts.detailEnd, DateFormat.yMMMMEEEEd(texts.localeName).format(day.forDisplay)),
      if (answer?.profileName case final profile?) (texts.detailProfile, profile),
      if (!brief)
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
      if (inspection.late || brief)
        (texts.detailPlace, texts.checkTime(tunisTime(inspection.at), duty.stopName(inspection.place))),
    ];
    return Panel(
      padding: const EdgeInsets.fromLTRB(16, 6, 16, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (final (index, (label, value)) in rows.indexed) ...[
            if (index > 0) Divider(color: colors.rule),
            DetailRow(label: label, value: value),
          ],
          const SizedBox(height: 8),
          Text(
            inspection.source == CardSource.typed
                ? texts.numberTypedHint(inspection.cardEnd)
                : texts.numberReadHint(inspection.cardEnd),
            style: Theme.of(context).textTheme.bodySmall,
          ),
        ],
      ),
    );
  }
}

class DetailRow extends StatelessWidget {
  const DetailRow({super.key, required this.label, required this.value});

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
