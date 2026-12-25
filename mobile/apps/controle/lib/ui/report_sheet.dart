import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../data/inspection_repository.dart';
import '../src/l10n/texts.dart';
import 'advice.dart';
import 'scope.dart';

/// Longueur maximale d'une note, comme sur le serveur.
const int noteMaxLength = 300;

/// Ouvre un constat ; rend ce qu'il faut dire ensuite, ou null si rien n'a été envoyé.
Future<String?> askReport(BuildContext context, Inspection inspection) async {
  final item = await showModalBottomSheet<OutboxItem>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => OffenceSheet(inspections: ControleScope.of(context).inspections, inspection: inspection),
  );
  if (item == null || !context.mounted) {
    return null;
  }
  final texts = Texts.of(context);
  return switch (item.state) {
    SendState.sent => texts.reportSent,
    SendState.waiting => texts.reportWaiting,
    SendState.refused => texts.reportRefused,
  };
}

/// Constat à partir d'un contrôle : un motif d'une liste fermée, et une note courte.
class OffenceSheet extends StatefulWidget {
  const OffenceSheet({super.key, required this.inspections, required this.inspection});

  final InspectionRepository inspections;
  final Inspection inspection;

  @override
  State<OffenceSheet> createState() => _OffenceSheetState();
}

class _OffenceSheetState extends State<OffenceSheet> {
  final Task _task = Task();
  final TextEditingController _note = TextEditingController();
  late final List<ReportKind> _possible = ReportKind.possibleFor(widget.inspection);

  /// Le motif n'est proposé que si le serveur l'a montré : un constat engage la personne contrôlée.
  late ReportKind? _kind = ReportKind.shownBy(widget.inspection);

  @override
  void dispose() {
    _task.dispose();
    _note.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    final kind = _kind;
    if (kind == null) {
      return;
    }
    OutboxItem? item;
    final note = _note.text.trim();
    if (await _task.run(
          () async =>
              item = await widget.inspections.reportOffence(widget.inspection, kind, note.isEmpty ? null : note),
        ) &&
        mounted) {
      Navigator.of(context).pop(item);
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    return AnimatedBuilder(
      animation: _task,
      builder: (context, _) => SingleChildScrollView(
        padding: EdgeInsets.fromLTRB(Shape.page, 0, Shape.page, 20 + MediaQuery.viewInsetsOf(context).bottom),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Semantics(
              header: true,
              child: Text(
                widget.inspection.isPass ? texts.offenceTitlePass : texts.offenceTitleCard(widget.inspection.cardEnd),
                style: styles.headlineSmall,
              ),
            ),
            if (_kind == null) Text(texts.offenceChoose, style: styles.bodyMedium),
            const SizedBox(height: 14),
            KindChoice(kinds: _possible, chosen: _kind, onChosen: (kind) => setState(() => _kind = kind)),
            const SizedBox(height: 16),
            NoteField(controller: _note, label: texts.noteLabel),
            if (_task.failure case final failure?) ...[
              const SizedBox(height: 14),
              Notice(failureText(UiTexts.of(context), failure), tone: Tone.problem),
            ],
            const SizedBox(height: 16),
            BusyButton(
              label: texts.send,
              busyLabel: texts.sending,
              busy: _task.busy,
              onPressed: _kind == null ? null : _send,
            ),
            const SizedBox(height: 4),
            TextButton(onPressed: _task.busy ? null : () => Navigator.of(context).pop(), child: Text(texts.cancel)),
          ],
        ),
      ),
    );
  }
}

/// Choix d'un motif, en grandes lignes faciles à toucher.
class KindChoice extends StatelessWidget {
  const KindChoice({super.key, required this.kinds, required this.chosen, required this.onChosen, this.ground});

  /// Fond d'un motif non choisi, selon la surface qui le porte.
  final Color? ground;
  final List<ReportKind> kinds;
  final ReportKind? chosen;
  final ValueChanged<ReportKind> onChosen;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    return Column(
      spacing: 8,
      children: [
        for (final kind in kinds)
          Semantics(
            inMutuallyExclusiveGroup: true,
            selected: kind == chosen,
            button: true,
            child: Material(
              color: kind == chosen ? colors.action : ground ?? colors.fill,
              borderRadius: BorderRadius.circular(Shape.control),
              clipBehavior: Clip.antiAlias,
              child: InkWell(
                onTap: () => onChosen(kind),
                child: ConstrainedBox(
                  constraints: const BoxConstraints(minHeight: 54),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                    child: Row(
                      children: [
                        Expanded(
                          child: Text(
                            reportText(texts, kind),
                            style: styles.titleMedium!.copyWith(color: kind == chosen ? colors.onAction : colors.ink),
                          ),
                        ),
                        Icon(
                          kind == chosen ? Icons.check_circle_rounded : Icons.circle_outlined,
                          color: kind == chosen ? colors.onAction : colors.inkSoft,
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
      ],
    );
  }
}

/// Note courte. L'aide rappelle ce qui ne doit pas y être.
class NoteField extends StatelessWidget {
  const NoteField({super.key, required this.controller, required this.label, this.error});

  final TextEditingController controller;
  final String label;
  final String? error;

  @override
  Widget build(BuildContext context) => TextField(
    controller: controller,
    minLines: 2,
    maxLines: 4,
    maxLength: noteMaxLength,
    textCapitalization: TextCapitalization.sentences,
    decoration: InputDecoration(
      labelText: label,
      helperText: Texts.of(context).noteHelp,
      helperMaxLines: 3,
      errorText: error,
      alignLabelWithHint: true,
    ),
  );
}
