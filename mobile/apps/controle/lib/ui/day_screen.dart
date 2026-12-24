import 'dart:async';

import 'package:intl/intl.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'advice.dart';
import 'inspection_page.dart';
import 'scope.dart';
import 'verdict_view.dart';

/// La journée : ce que le serveur a reçu, et ce qui a été fait sans réseau avec sa réponse.
class DayScreen extends StatefulWidget {
  const DayScreen({super.key, required this.active});

  final bool active;

  @override
  State<DayScreen> createState() => _DayScreenState();
}

class _DayScreenState extends State<DayScreen> {
  late final ControleScope _scope = ControleScope.of(context);
  late final Loader<Dated<DutyDay>> _day = Loader(_scope.inspections.day);
  int _sent = 0;
  Timer? _reload;
  bool _sending = false;
  bool _stillOffline = false;

  @override
  void didUpdateWidget(DayScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) {
      unawaited(_day.load());
    }
  }

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        _scope.duty.addListener(_follow);
        unawaited(_day.load());
      }
    });
  }

  @override
  void dispose() {
    _reload?.cancel();
    _scope.duty.removeListener(_follow);
    _day.dispose();
    super.dispose();
  }

  /// Un envoi vient d'arriver au serveur : la journée a changé. Cent envois à la suite ne la relisent qu'une fois.
  void _follow() {
    final sent = _scope.inspections.outbox.mine.where((item) => item.state != SendState.waiting).length;
    if (sent != _sent) {
      _sent = sent;
      if (widget.active) {
        _reload?.cancel();
        _reload = Timer(const Duration(milliseconds: 600), () => unawaited(_day.load()));
      }
    }
    if (mounted) {
      setState(() => _stillOffline = _stillOffline && !_scope.duty.online);
    }
  }

  Future<void> _sendNow() async {
    if (_sending) {
      return;
    }
    setState(() {
      _sending = true;
      _stillOffline = false;
    });
    await _scope.duty.refresh();
    if (mounted) {
      setState(() {
        _sending = false;
        _stillOffline = !_scope.duty.online;
      });
    }
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: _day,
    builder: (context, _) => RefreshIndicator(
      onRefresh: () async {
        await _scope.duty.refresh();
        await _day.load();
      },
      child: _content(context),
    ),
  );

  Widget _content(BuildContext context) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final styles = Theme.of(context).textTheme;
    final duty = _scope.duty;
    final late = [
      for (final inspection in _scope.inspections.recent)
        if (inspection.late || inspection.verdict == Verdict.refused) inspection,
    ];
    final waiting = duty.waiting;
    final dated = _day.value;
    final day = dated?.value;
    return ListView(
      padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
      children: [
        Semantics(header: true, child: Text(texts.tabDay, style: styles.displaySmall)),
        if (day != null) ...[
          const SizedBox(height: 4),
          Text(_capitalize(DateFormat.MMMMEEEEd(texts.localeName).format(day.day.forDisplay)), style: styles.bodyLarge),
        ],
        const SizedBox(height: 16),
        if (_day.failure case final failure?) ...[
          Notice(
            failureText(ui, failure),
            tone: Tone.problem,
            action: ui.retry,
            onAction: () => unawaited(_day.load()),
          ),
          const SizedBox(height: 14),
        ] else if (dated != null && dated.fromPhone) ...[
          Notice(texts.dataAt(tunisTime(dated.at), tunisTime(dated.at)), tone: Tone.warning),
          const SizedBox(height: 14),
        ],
        if (day != null) ...[_Counts(day: day), const SizedBox(height: 22)],
        if (late.isNotEmpty) ...[
          Semantics(header: true, child: Text(texts.dayWaiting, style: styles.headlineSmall)),
          if (waiting > 0) ...[
            const SizedBox(height: 8),
            Notice(
              _stillOffline ? '${texts.dayStillOffline} ${texts.dayWaitingHint}' : texts.dayWaitingHint,
              tone: _stillOffline ? Tone.warning : Tone.info,
              action: _sending ? texts.daySending : texts.daySendNow,
              onAction: _sending ? null : () => unawaited(_sendNow()),
            ),
          ],
          const SizedBox(height: 12),
          PanelList(
            children: [
              for (final inspection in late)
                _Row(
                  onTap: () => unawaited(InspectionPage.open(context, inspection)),
                  line: duty.lineOf(inspection.place.line),
                  code: inspection.place.line,
                  verdict: inspection.verdict,
                  title: verdictText(texts, inspection.verdict),
                  detail: [
                    texts.checkTime(tunisTime(inspection.at), duty.stopName(inspection.place)),
                    texts.cardEnd(inspection.cardEnd),
                    switch (inspection.verdict) {
                      Verdict.unverified || Verdict.blocked => texts.dayStateWaiting,
                      Verdict.valid => null,
                      _ => adviceOf(texts, inspection),
                    },
                  ].nonNulls.join('\n'),
                ),
            ],
          ),
          const SizedBox(height: 26),
        ],
        if (_scope.inspections.outbox.waitingForOthers case final count when count > 0) ...[
          Notice(texts.waitingForOther(count)),
          const SizedBox(height: 14),
        ],
        if (day != null) ...[
          Semantics(header: true, child: Text(texts.dayList, style: styles.headlineSmall)),
          const SizedBox(height: 12),
          if (day.items.isEmpty)
            Text(texts.dayNone, style: styles.bodyMedium)
          else
            PanelList(
              children: [
                for (final item in day.items)
                  _Row(
                    onTap: () => unawaited(
                      InspectionPage.open(context, _scope.inspections.ofDay(item), reported: item.reported),
                    ),
                    line: duty.lineOf(item.place.line),
                    code: item.place.line,
                    verdict: Inspection.ofDay(item).verdict,
                    title: item.accepted ? texts.verdictValid : reasonText(texts, item.reason),
                    detail: [
                      texts.checkTime(tunisTime(item.at), duty.stopName(item.place)),
                      [texts.cardEnd(item.cardEnd), if (item.reported) texts.dayReported].join(', '),
                    ].join('\n'),
                  ),
              ],
            ),
        ] else if (_day.busy)
          Text(ui.loading, style: styles.bodyMedium),
      ],
    );
  }

  static String _capitalize(String text) => text.isEmpty ? text : text[0].toUpperCase() + text.substring(1);
}

class _Counts extends StatelessWidget {
  const _Counts({required this.day});

  final DutyDay day;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final invalid = day.checked - day.accepted;
    final large = largeText(context);
    Widget count(int value, String label) {
      final number = Text('$value', style: styles.displaySmall);
      final name = Text(label, style: styles.bodySmall!.copyWith(color: colors.inkSoft));
      return MergeSemantics(
        child: Panel(
          padding: const EdgeInsetsDirectional.fromSTEB(14, 12, 10, 14),
          child: large
              ? Row(
                  spacing: 12,
                  children: [
                    number,
                    Expanded(child: name),
                  ],
                )
              : Column(crossAxisAlignment: CrossAxisAlignment.start, children: [number, name]),
        ),
      );
    }

    final counts = [
      count(day.checked, texts.dayChecks(day.checked)),
      count(invalid, texts.dayInvalid),
      count(day.reports, texts.dayReports(day.reports)),
    ];
    return Column(
      children: [
        if (large)
          Column(crossAxisAlignment: CrossAxisAlignment.stretch, spacing: 8, children: counts)
        else
          IntrinsicHeight(
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: 10,
              children: [for (final count in counts) Expanded(child: count)],
            ),
          ),
        if (day.checked > 0) ...[
          const SizedBox(height: 14),
          ExcludeSemantics(
            child: Row(
              spacing: 3,
              children: [
                if (day.accepted > 0) Expanded(flex: day.accepted, child: _bar(JanusColors.yes)),
                if (invalid > 0) Expanded(flex: invalid, child: _bar(JanusColors.no)),
              ],
            ),
          ),
        ],
      ],
    );
  }

  static Widget _bar(Color color) => Container(
    height: 9,
    decoration: BoxDecoration(color: color, borderRadius: BorderRadius.circular(5)),
  );
}

class _Row extends StatelessWidget {
  const _Row({
    required this.onTap,
    required this.line,
    required this.code,
    required this.verdict,
    required this.title,
    required this.detail,
  });

  final VoidCallback onTap;
  final ServiceLine? line;
  final String code;
  final Verdict verdict;
  final String title;
  final String detail;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final (_, _, icon) = VerdictView.lookOf(verdict);
    final color = switch (verdict) {
      Verdict.valid => colors.ok,
      Verdict.invalid || Verdict.blocked => colors.bad,
      Verdict.unverified || Verdict.refused => colors.warn,
    };
    return Semantics(
      button: true,
      hint: Texts.of(context).dayOpen,
      child: MergeSemantics(
        child: InkWell(
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 13),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                LineBadge(code: code, color: lineColor(line?.color ?? ''), size: 32),
                const SizedBox(width: 14),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        title,
                        style: styles.titleMedium!.copyWith(color: verdict == Verdict.valid ? colors.ink : color),
                      ),
                      const SizedBox(height: 2),
                      Text(detail, style: styles.bodySmall),
                    ],
                  ),
                ),
                const SizedBox(width: 10),
                Icon(icon, color: color, size: 22),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
