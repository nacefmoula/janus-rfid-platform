import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'report_sheet.dart';
import 'scope.dart';

/// Signalement d'un incident du matériel, à l'endroit où se trouve le contrôleur.
class IncidentScreen extends StatefulWidget {
  const IncidentScreen({super.key});

  @override
  State<IncidentScreen> createState() => _IncidentScreenState();
}

class _IncidentScreenState extends State<IncidentScreen> {
  late final ControleScope _scope = ControleScope.of(context);
  final Task _task = Task();
  final TextEditingController _note = TextEditingController();
  ReportKind? _kind;
  bool _wholeLine = false;
  bool _tried = false;
  OutboxItem? _sent;

  @override
  void dispose() {
    _task.dispose();
    _note.dispose();
    super.dispose();
  }

  bool get _noteMissing => _kind == ReportKind.other && _note.text.trim().isEmpty;

  Future<void> _send() async {
    final place = _scope.duty.place;
    final kind = _kind;
    setState(() => _tried = true);
    if (place == null || kind == null || _noteMissing) {
      return;
    }
    FocusScope.of(context).unfocus();
    OutboxItem? item;
    final note = _note.text.trim();
    final done = await _task.run(
      () async => item = await _scope.inspections.reportIncident(
        kind,
        line: place.line,
        stop: _wholeLine ? null : place.stop,
        note: note.isEmpty ? null : note,
      ),
    );
    if (done && mounted) {
      setState(() {
        _sent = item;
        _kind = null;
        _tried = false;
        _wholeLine = false;
        _note.clear();
      });
    }
  }

  @override
  Widget build(BuildContext context) =>
      AnimatedBuilder(animation: Listenable.merge([_task, _scope.duty]), builder: _content);

  Widget _content(BuildContext context, Widget? _) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final duty = _scope.duty;
    final place = duty.place;
    final line = duty.line;
    final sent = _sent == null ? null : _scope.inspections.outbox.find(_sent!.id) ?? _sent;
    return ListView(
      padding: EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28 + MediaQuery.viewInsetsOf(context).bottom),
      children: [
        Semantics(header: true, child: Text(texts.incidentTitle, style: styles.displaySmall)),
        const SizedBox(height: 16),
        if (sent != null) ...[
          Notice(
            switch (sent.state) {
              SendState.sent => texts.incidentSent,
              SendState.waiting => texts.incidentWaiting,
              SendState.refused => texts.checkError(sent.error ?? '?'),
            },
            tone: switch (sent.state) {
              SendState.sent => Tone.good,
              SendState.waiting => Tone.warning,
              SendState.refused => Tone.problem,
            },
          ),
          const SizedBox(height: 16),
        ],
        if (place == null || line == null)
          Notice(texts.incidentNeedsPlace)
        else ...[
          KindChoice(
            ground: colors.surface,
            kinds: [
              for (final kind in ReportKind.values)
                if (!kind.offence) kind,
            ],
            chosen: _kind,
            onChosen: (kind) => setState(() {
              _kind = kind;
              _sent = null;
            }),
          ),
          const SizedBox(height: 18),
          Text(texts.incidentWhere, style: styles.titleMedium),
          const SizedBox(height: 8),
          Panel(
            radius: Shape.control,
            padding: const EdgeInsetsDirectional.fromSTEB(14, 8, 8, 8),
            child: Column(
              children: [
                Row(
                  children: [
                    LineBadge(code: line.code, color: lineColor(line.color)),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Text(
                        _wholeLine ? texts.incidentLineOnly : line.stopName(place.stop),
                        style: styles.titleMedium,
                      ),
                    ),
                  ],
                ),
                MergeSemantics(
                  child: Row(
                    children: [
                      Expanded(
                        child: Text(texts.incidentLineOnly, style: styles.bodyMedium!.copyWith(color: colors.inkSoft)),
                      ),
                      Switch(value: _wholeLine, onChanged: (value) => setState(() => _wholeLine = value)),
                    ],
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 18),
          NoteField(
            controller: _note,
            label: _kind == ReportKind.other ? texts.noteRequired : texts.noteLabel,
            error: _tried && _noteMissing ? texts.noteMissing : null,
          ),
          if (_task.failure case final failure?) ...[
            const SizedBox(height: 14),
            Notice(failureText(UiTexts.of(context), failure), tone: Tone.problem),
          ],
          const SizedBox(height: 14),
          BusyButton(
            label: texts.send,
            busyLabel: texts.sending,
            busy: _task.busy,
            onPressed: _kind == null ? null : () => unawaited(_send()),
          ),
        ],
      ],
    );
  }
}
