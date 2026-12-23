import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../src/l10n/texts.dart';
import 'dates.dart';
import 'reading_notice.dart';
import 'scope.dart';

/// Les lignes sur le vrai plan de la ville. Toucher une ligne la met en avant et montre ses arrêts.
class LinesScreen extends StatefulWidget {
  const LinesScreen({super.key});

  @override
  State<LinesScreen> createState() => _LinesScreenState();
}

class _LinesScreenState extends State<LinesScreen> {
  String? _open;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final traveller = VoyageurScope.of(context);
    final network = traveller.network.value?.value;
    final open = network == null || _open == null ? null : network.lineOf(_open!);
    final known = open != null && planLines.any((line) => line.code == open.code);
    final dates = Dates(texts.localeName);
    return CustomScrollView(
      slivers: [
        SliverPersistentHeader(
          pinned: true,
          delegate: _PlanHeader(
            height: (MediaQuery.sizeOf(context).height * 0.32).clamp(170, 320),
            child: Stack(
              fit: StackFit.expand,
              children: [
                TweenAnimationBuilder<Rect?>(
                  tween: RectTween(end: known ? NetworkPlan.around(open.code) : NetworkPlan.center),
                  duration: MediaQuery.disableAnimationsOf(context) ? Duration.zero : const Duration(milliseconds: 700),
                  curve: Curves.easeInOutCubic,
                  builder: (context, view, _) =>
                      NetworkPlan(label: ui.planLabel, focus: known ? open.code : null, view: view),
                ),
                PositionedDirectional(
                  end: 0,
                  bottom: 0,
                  child: Container(
                    color: colors.surface,
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                    child: Text(
                      '© OpenStreetMap contributors',
                      textDirection: TextDirection.ltr,
                      style: styles.labelSmall!.copyWith(color: colors.inkSoft),
                    ),
                  ),
                ),
                if (open != null)
                  PositionedDirectional(
                    start: 12,
                    top: 12,
                    child: FilledButton.icon(
                      onPressed: () => setState(() => _open = null),
                      style: FilledButton.styleFrom(
                        minimumSize: const Size(48, 48),
                        padding: const EdgeInsets.symmetric(horizontal: 16),
                      ),
                      icon: const Icon(Icons.zoom_out_map_rounded, size: 20),
                      label: Text(texts.linesAll),
                    ),
                  ),
              ],
            ),
          ),
        ),
        SliverPadding(
          padding: const EdgeInsets.fromLTRB(Shape.page, 20, Shape.page, 28),
          sliver: SliverList.list(
            children: [
              Semantics(header: true, child: Text(texts.linesTitle, style: styles.displaySmall)),
              const SizedBox(height: 8),
              ReadingNotice(reading: traveller.network),
              if (network?.holiday case final holiday?)
                Text(
                  texts.nextHoliday(isolate(holiday.name), dates.long(holiday.day)),
                  style: styles.bodyMedium!.copyWith(color: colors.inkSoft),
                ),
              const SizedBox(height: 14),
              for (final line in network?.lines ?? const <ServiceLine>[])
                Padding(
                  padding: const EdgeInsets.only(bottom: 10),
                  child: _LineCard(
                    line: line,
                    open: line.code == _open,
                    onTap: () => setState(() => _open = line.code == _open ? null : line.code),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }
}

class _LineCard extends StatelessWidget {
  const _LineCard({required this.line, required this.open, required this.onTap});

  final ServiceLine line;
  final bool open;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final color = lineColor(line.color);
    final mode = switch (line.mode) {
      'METRO' => texts.modeMetro,
      'TGM' => texts.modeTgm,
      _ => texts.modeBus,
    };
    return Panel(
      padding: EdgeInsets.zero,
      child: Column(
        children: [
          Semantics(
            button: true,
            expanded: open,
            child: InkWell(
              onTap: onTap,
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 13),
                child: Row(
                  children: [
                    LineBadge(code: line.code, color: color, size: 36),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            [
                              line.stops.firstOrNull?.name,
                              line.stops.lastOrNull?.name,
                            ].nonNulls.map(isolate).join(' – '),
                            style: styles.titleMedium,
                          ),
                          Text(texts.modeAndStops(mode, texts.stops(line.stops.length)), style: styles.bodySmall),
                        ],
                      ),
                    ),
                    AnimatedRotation(
                      turns: open ? 0.5 : 0,
                      duration: const Duration(milliseconds: 200),
                      child: const Icon(Icons.expand_more_rounded),
                    ),
                  ],
                ),
              ),
            ),
          ),
          if (open)
            Padding(
              padding: const EdgeInsetsDirectional.fromSTEB(16, 0, 16, 12),
              child: Column(
                children: [
                  for (final (index, stop) in line.stops.indexed)
                    IntrinsicHeight(
                      child: Row(
                        children: [
                          StopRail(color: color, first: index == 0, last: index == line.stops.length - 1),
                          const SizedBox(width: 14),
                          Expanded(
                            child: ConstrainedBox(
                              constraints: const BoxConstraints(minHeight: 42),
                              child: Align(
                                alignment: AlignmentDirectional.centerStart,
                                child: Text(stop.name, style: styles.bodyLarge),
                              ),
                            ),
                          ),
                        ],
                      ),
                    ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _PlanHeader extends SliverPersistentHeaderDelegate {
  const _PlanHeader({required this.height, required this.child});

  final double height;
  final Widget child;

  @override
  double get maxExtent => height;

  @override
  double get minExtent => height;

  @override
  Widget build(BuildContext context, double shrinkOffset, bool overlapsContent) => child;

  @override
  bool shouldRebuild(_PlanHeader old) => true;
}
