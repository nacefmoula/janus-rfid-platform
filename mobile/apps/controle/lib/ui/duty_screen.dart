import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../src/l10n/texts.dart';
import 'duty.dart';

/// Début du service : la ligne, puis l'arrêt où le contrôleur monte.
class DutyScreen extends StatefulWidget {
  const DutyScreen({super.key, required this.duty});

  final Duty duty;

  @override
  State<DutyScreen> createState() => _DutyScreenState();
}

class _DutyScreenState extends State<DutyScreen> {
  ServiceLine? _line;

  @override
  Widget build(BuildContext context) => BackAction(
    enabled: _line != null,
    onBack: () => setState(() => _line = null),
    child: AnimatedSwitcher(
      duration: MediaQuery.disableAnimationsOf(context) ? Duration.zero : const Duration(milliseconds: 240),
      child: switch (_line) {
        null => _LineChoice(
          key: const ValueKey('lines'),
          duty: widget.duty,
          onChosen: (line) => setState(() => _line = line),
        ),
        final line => _StopChoice(
          key: ValueKey(line.code),
          line: line,
          onBack: () => setState(() => _line = null),
          onChosen: (stop) => unawaited(widget.duty.move((line: line.code, stop: stop))),
        ),
      },
    ),
  );
}

class _LineChoice extends StatelessWidget {
  const _LineChoice({super.key, required this.duty, required this.onChosen});

  final Duty duty;
  final void Function(ServiceLine line) onChosen;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final styles = Theme.of(context).textTheme;
    return ListView(
      padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
      children: [
        Semantics(header: true, child: Text(texts.dutyTitle, style: styles.displaySmall)),
        const SizedBox(height: 6),
        Text(texts.dutyLine, style: styles.bodyLarge),
        const SizedBox(height: 16),
        if (duty.failure case final failure? when duty.lines.isEmpty)
          Notice(
            failureText(ui, failure),
            tone: Tone.problem,
            action: ui.retry,
            onAction: () => unawaited(duty.refresh()),
          )
        else if (!duty.ready)
          Text(ui.loading, style: styles.bodyMedium)
        else if (duty.lines.isEmpty)
          Notice(texts.dutyNoLine),
        LayoutBuilder(
          builder: (context, size) {
            // Une seule colonne quand la personne a agrandi le texte : aucun nom n'est coupé.
            final columns = largeText(context) ? 1 : (size.maxWidth / 170).floor().clamp(1, 4);
            final width = (size.maxWidth - 10 * (columns - 1)) / columns;
            return Wrap(
              spacing: 10,
              runSpacing: 10,
              children: [
                for (final line in duty.lines)
                  SizedBox(
                    width: width,
                    child: Panel(
                      onTap: () => onChosen(line),
                      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(minHeight: 40),
                        child: Row(
                          children: [
                            LineBadge(code: line.code, color: lineColor(line.color), size: 34),
                            const SizedBox(width: 12),
                            Expanded(child: Text(line.stops.lastOrNull?.name ?? line.name, style: styles.titleSmall)),
                          ],
                        ),
                      ),
                    ),
                  ),
              ],
            );
          },
        ),
      ],
    );
  }
}

/// La ligne choisie sur le vrai plan, puis ses arrêts dans l'ordre.
class _StopChoice extends StatelessWidget {
  const _StopChoice({super.key, required this.line, required this.onBack, required this.onChosen});

  final ServiceLine line;
  final VoidCallback onBack;
  final void Function(String stop) onChosen;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final color = lineColor(line.color);
    return ColoredBox(
      color: colors.surface,
      child: CustomScrollView(
        slivers: [
          if (planLines.any((known) => known.code == line.code))
            SliverToBoxAdapter(
              child: SizedBox(
                height: AppShell.isLow(context) ? 120 : 190,
                child: Stack(
                  fit: StackFit.expand,
                  children: [
                    NetworkPlan(
                      label: texts.lineName(line.code),
                      focus: line.code,
                      view: NetworkPlan.around(line.code),
                    ),
                    const PlanCredit(),
                  ],
                ),
              ),
            ),
          SliverToBoxAdapter(
            child: Padding(
              padding: const EdgeInsetsDirectional.fromSTEB(6, 12, Shape.page, 6),
              child: Row(
                children: [
                  BackButton(onPressed: onBack),
                  LineBadge(code: line.code, color: color, size: 36),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Semantics(header: true, child: Text(texts.dutyStop, style: styles.headlineSmall)),
                  ),
                ],
              ),
            ),
          ),
          SliverList.builder(
            itemCount: line.stops.length,
            itemBuilder: (context, index) => InkWell(
              onTap: () => onChosen(line.stops[index].code),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: Shape.page),
                child: IntrinsicHeight(
                  child: Row(
                    children: [
                      StopRail(color: color, first: index == 0, last: index == line.stops.length - 1),
                      const SizedBox(width: 12),
                      Expanded(
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(minHeight: 54),
                          child: Align(
                            alignment: AlignmentDirectional.centerStart,
                            child: Text(line.stops[index].name, style: styles.titleMedium),
                          ),
                        ),
                      ),
                      Icon(Icons.chevron_right_rounded, color: colors.inkSoft),
                    ],
                  ),
                ),
              ),
            ),
          ),
          const SliverToBoxAdapter(child: SizedBox(height: 28)),
        ],
      ),
    );
  }
}
