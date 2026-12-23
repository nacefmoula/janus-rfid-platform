import 'dart:async';

import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'duty.dart';
import 'reader_target.dart';
import 'report_sheet.dart';
import 'scope.dart';
import 'tunis_time.dart';
import 'verdict_view.dart';

/// Contrôle des cartes. Le lecteur écoute en continu : la carte suivante remplace la réponse affichée, sans toucher l'écran.
class CheckScreen extends StatefulWidget {
  const CheckScreen({super.key, required this.active});

  /// Faux quand un autre onglet est devant : le lecteur s'arrête.
  final bool active;

  @override
  State<CheckScreen> createState() => _CheckScreenState();
}

class _CheckScreenState extends State<CheckScreen> with WidgetsBindingObserver {
  /// La même carte, restée au dos du téléphone, n'est pas contrôlée deux fois.
  static const Duration _sameCard = Duration(seconds: 3);

  late final ControleScope _scope = ControleScope.of(context);
  StreamSubscription<CardSeen>? _cards;
  ReaderState _reader = ReaderState.ready;
  Inspection? _shown;
  bool _busy = false;
  bool _foreign = false;
  String? _lastCard;
  DateTime? _lastAt;
  List<DemoCard> _demo = const [];
  bool _storageFull = false;
  bool _opened = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (!_opened) {
      _opened = true;
      WidgetsBinding.instance.addObserver(this);
      _scope.duty.addListener(_followDuty);
      unawaited(_readState());
      if (_scope.services.environment.simulation) {
        unawaited(_readDemo());
      }
    }
    _listen();
  }

  @override
  void didUpdateWidget(CheckScreen old) {
    super.didUpdateWidget(old);
    _listen();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_readState());
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _scope.duty.removeListener(_followDuty);
    unawaited(_cards?.cancel());
    super.dispose();
  }

  void _listen() {
    if (widget.active && _cards == null) {
      _cards = _scope.reader.cards.listen(_onCard, onError: (Object _) => unawaited(_readState()));
    } else if (!widget.active && _cards != null) {
      unawaited(_cards!.cancel());
      _cards = null;
    }
  }

  Future<void> _readState() async {
    final state = await _scope.reader.state();
    if (mounted) {
      setState(() => _reader = state);
    }
  }

  Future<void> _readDemo() async {
    try {
      final cards = await _scope.inspections.demoCards();
      if (mounted) {
        setState(() => _demo = cards);
      }
    } on Failure {
      // Sans carte de démonstration, la saisie du numéro reste possible.
    }
  }

  /// La réponse du serveur à un contrôle encore affiché remplace « à vérifier ».
  void _followDuty() {
    if (_shown case final shown? when mounted) {
      final fresh = _scope.inspections.find(shown.requestId);
      if (fresh != null && fresh.verdict != shown.verdict) {
        _feel(fresh.verdict);
        setState(() => _shown = fresh);
        return;
      }
    }
    if (mounted) {
      setState(() {});
    }
    if (_scope.duty.online && _demo.isEmpty && _scope.services.environment.simulation) {
      unawaited(_readDemo());
    }
  }

  void _onCard(CardSeen seen) {
    switch (seen) {
      case ForeignSeen():
        unawaited(HapticFeedback.heavyImpact());
        setState(() {
          _shown = null;
          _foreign = true;
        });
      case NumberSeen(:final number):
        final now = DateTime.now();
        if (number == _lastCard && _lastAt != null && now.difference(_lastAt!) < _sameCard) {
          _lastAt = now;
          return;
        }
        unawaited(_check(number));
    }
  }

  Future<void> _check(String number) async {
    final place = _scope.duty.place;
    if (place == null || _busy || !(ModalRoute.of(context)?.isCurrent ?? true)) {
      return;
    }
    _lastCard = number;
    _lastAt = DateTime.now();
    unawaited(HapticFeedback.selectionClick());
    setState(() {
      _busy = true;
      _foreign = false;
      _storageFull = false;
      _shown = null;
    });
    Inspection? inspection;
    try {
      inspection = await _scope.inspections.check(number, place);
    } on PhoneFailure {
      _storageFull = true;
    }
    if (!mounted) {
      return;
    }
    if (inspection != null) {
      _feel(inspection.verdict);
      _scope.duty.seen(online: !inspection.late || inspection.answer != null);
    }
    setState(() {
      _busy = false;
      _shown = inspection;
    });
  }

  /// Oui et non se sentent sans regarder l'écran : une impulsion, ou deux fortes.
  void _feel(Verdict verdict) {
    if (verdict == Verdict.valid) {
      unawaited(HapticFeedback.mediumImpact());
    } else if (verdict == Verdict.unverified) {
      unawaited(HapticFeedback.lightImpact());
    } else {
      unawaited(HapticFeedback.vibrate());
    }
  }

  Future<void> _enterNumber() async {
    final number = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => const NumberSheet(),
    );
    if (number != null) {
      await _check(number);
    }
  }

  Future<void> _report(Inspection inspection) async {
    final item = await showModalBottomSheet<OutboxItem>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => OffenceSheet(inspections: _scope.inspections, inspection: inspection),
    );
    if (item == null || !mounted) {
      return;
    }
    final texts = Texts.of(context);
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(switch (item.state) {
          SendState.sent => texts.reportSent,
          SendState.waiting => texts.reportWaiting,
          SendState.refused => texts.reportRefused,
        }),
      ),
    );
    setState(() {});
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final duty = _scope.duty;
    final shown = _shown;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        PlaceBar(duty: duty),
        Expanded(
          child: AnimatedSwitcher(
            duration: MediaQuery.disableAnimationsOf(context) ? Duration.zero : const Duration(milliseconds: 220),
            switchInCurve: Curves.easeOutCubic,
            transitionBuilder: (child, animation) => FadeTransition(
              opacity: animation,
              child: ScaleTransition(scale: Tween(begin: 0.97, end: 1.0).animate(animation), child: child),
            ),
            child: shown == null
                ? _waiting(texts, duty)
                : VerdictView(
                    key: ValueKey('${shown.requestId}-${shown.verdict.name}'),
                    inspection: shown,
                    duty: duty,
                    reported: _scope.inspections.isReported(shown.requestId),
                    onNext: () => setState(() => _shown = null),
                    onReport: shown.verdict == Verdict.refused ? null : () => unawaited(_report(shown)),
                  ),
          ),
        ),
      ],
    );
  }

  Widget _waiting(Texts texts, Duty duty) {
    final styles = Theme.of(context).textTheme;
    final colors = JanusColors.of(context);
    final blockedAt = _scope.inspections.blockedAt;
    return LayoutBuilder(
      key: const ValueKey('waiting'),
      builder: (context, size) => SingleChildScrollView(
        child: ConstrainedBox(
          constraints: BoxConstraints(minHeight: size.maxHeight),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(Shape.page, 14, Shape.page, 0),
                child: Column(
                  spacing: 10,
                  children: [
                    if (_storageFull) Notice(UiTexts.of(context).failurePhone, tone: Tone.problem),
                    if (!duty.online)
                      Notice(
                        blockedAt == null
                            ? texts.offlineListNever
                            : texts.offlineList(tunisTime(blockedAt), tunisTime(blockedAt)),
                        tone: Tone.warning,
                      ),
                    if (_foreign) Notice(texts.readerForeign, tone: Tone.warning),
                    if (_reader == ReaderState.missing) Notice(texts.readerMissing),
                    if (_reader == ReaderState.off)
                      Notice(
                        texts.readerOff,
                        tone: Tone.warning,
                        action: texts.readerOffAction,
                        onAction: () => unawaited(_scope.reader.openSettings()),
                      ),
                  ],
                ),
              ),
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 18, horizontal: Shape.page),
                child: Column(
                  children: [
                    ReaderTarget(busy: _busy, listening: _reader == ReaderState.ready),
                    const SizedBox(height: 20),
                    Semantics(
                      liveRegion: true,
                      child: Text(
                        _busy ? texts.readerChecking : texts.readerReady,
                        textAlign: TextAlign.center,
                        style: styles.headlineMedium,
                      ),
                    ),
                    const SizedBox(height: 6),
                    ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 320),
                      child: Text(
                        texts.readerHint,
                        textAlign: TextAlign.center,
                        style: styles.bodyMedium!.copyWith(color: colors.inkSoft),
                      ),
                    ),
                  ],
                ),
              ),
              Padding(
                padding: const EdgeInsets.only(bottom: 16),
                child: Column(
                  children: [
                    if (_scope.services.environment.simulation) ...[
                      _DemoCards(cards: _demo, enabled: !_busy, onChosen: _present),
                      const SizedBox(height: 14),
                    ],
                    OutlinedButton.icon(
                      onPressed: _busy ? null : _enterNumber,
                      icon: const Icon(Icons.dialpad_rounded),
                      label: Text(texts.manualOpen),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  void _present(DemoCard card) {
    if (_scope.reader case final SimulatedCardReader reader) {
      _lastCard = null;
      reader.present(card.cardUid);
    } else {
      unawaited(_check(card.cardUid));
    }
  }
}

/// Où se fait le contrôle : la ligne, l'arrêt, et deux flèches pour avancer avec la rame.
class PlaceBar extends StatelessWidget {
  const PlaceBar({super.key, required this.duty});

  final Duty duty;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final line = duty.line;
    final place = duty.place;
    if (line == null || place == null) {
      return const SizedBox.shrink();
    }
    final index = duty.stopIndex;
    return Material(
      color: colors.surface,
      child: Column(
        children: [
          Padding(
            padding: const EdgeInsetsDirectional.fromSTEB(6, 8, 6, 6),
            child: Row(
              children: [
                IconButton(
                  tooltip: texts.stopPrevious,
                  onPressed: index > 0 ? () => unawaited(duty.step(-1)) : null,
                  icon: const Icon(Icons.chevron_left_rounded, size: 30),
                ),
                Expanded(
                  child: InkWell(
                    borderRadius: BorderRadius.circular(Shape.control),
                    onTap: () => unawaited(duty.move(null)),
                    child: Semantics(
                      button: true,
                      hint: texts.dutyChangeLine,
                      child: Padding(
                        padding: const EdgeInsets.symmetric(vertical: 4, horizontal: 6),
                        child: Row(
                          children: [
                            LineBadge(code: line.code, color: lineColor(line.color), size: 38),
                            const SizedBox(width: 12),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    line.stopName(place.stop),
                                    maxLines: 2,
                                    overflow: TextOverflow.ellipsis,
                                    style: styles.titleLarge,
                                  ),
                                  Text(texts.stopOf(index + 1, line.stops.length), style: styles.bodySmall),
                                ],
                              ),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
                IconButton(
                  tooltip: texts.stopNext,
                  onPressed: index + 1 < line.stops.length ? () => unawaited(duty.step(1)) : null,
                  icon: const Icon(Icons.chevron_right_rounded, size: 30),
                ),
              ],
            ),
          ),
          ExcludeSemantics(
            child: SizedBox(
              height: 14,
              width: double.infinity,
              child: CustomPaint(
                painter: _ProgressPainter(
                  color: lineColor(line.color),
                  rest: colors.rule,
                  ground: colors.surface,
                  count: line.stops.length,
                  index: index,
                ),
              ),
            ),
          ),
          Divider(color: colors.rule),
        ],
      ),
    );
  }
}

/// La ligne en petit : tous ses arrêts, et celui du contrôle.
class _ProgressPainter extends CustomPainter {
  const _ProgressPainter({
    required this.color,
    required this.rest,
    required this.ground,
    required this.count,
    required this.index,
  });

  final Color color;
  final Color rest;
  final Color ground;
  final int count;
  final int index;

  @override
  void paint(Canvas canvas, Size size) {
    if (count < 2) {
      return;
    }
    const margin = 24.0;
    const y = 5.0;
    double at(int stop) => margin + (size.width - 2 * margin) * stop / (count - 1);
    Paint stroke(Color color) => Paint()
      ..color = color
      ..strokeWidth = 4
      ..strokeCap = StrokeCap.round;
    canvas
      ..drawLine(Offset(at(0), y), Offset(at(count - 1), y), stroke(rest))
      ..drawLine(Offset(at(0), y), Offset(at(index), y), stroke(color));
    for (var stop = 0; stop < count; stop++) {
      canvas.drawCircle(Offset(at(stop), y), 1.6, Paint()..color = ground);
    }
    canvas
      ..drawCircle(Offset(at(index), y), 7, Paint()..color = ground)
      ..drawCircle(Offset(at(index), y), 5, Paint()..color = color);
  }

  @override
  bool shouldRepaint(_ProgressPainter old) =>
      old.index != index || old.color != color || old.count != count || old.rest != rest;
}

/// Cartes de démonstration, à « approcher » d'un doigt.
class _DemoCards extends StatelessWidget {
  const _DemoCards({required this.cards, required this.enabled, required this.onChosen});

  final List<DemoCard> cards;
  final bool enabled;
  final void Function(DemoCard card) onChosen;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    if (cards.isEmpty) {
      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: Shape.page),
        child: Text(texts.demoNone, textAlign: TextAlign.center, style: styles.bodySmall),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(Shape.page, 0, Shape.page, 8),
          child: Text(texts.demoTitle, style: styles.labelMedium!.copyWith(color: colors.inkSoft)),
        ),
        SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          padding: const EdgeInsets.symmetric(horizontal: Shape.page),
          child: Row(
            spacing: 10,
            children: [
              for (final card in cards)
                SizedBox(
                  width: 176,
                  child: Panel(
                    radius: Shape.control,
                    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
                    onTap: enabled ? () => onChosen(card) : null,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          card.productName ?? texts.verdictBlocked,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: styles.titleSmall,
                        ),
                        const SizedBox(height: 2),
                        Text(
                          switch (card.situation) {
                            'RUNNING' => texts.demoRunning,
                            'ENDED' => texts.demoEnded,
                            _ => texts.demoBlocked,
                          },
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: styles.bodySmall,
                        ),
                      ],
                    ),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }
}

/// Saisie du numéro d'une carte.
class NumberSheet extends StatefulWidget {
  const NumberSheet({super.key});

  static final RegExp _shape = RegExp(r'^[0-9A-F]{8,20}$');

  /// Numéro écrit comme le serveur l'attend ; null s'il n'est pas valable.
  static String? normalize(String text) {
    final number = text.replaceAll(RegExp(r'[\s:\-]'), '').toUpperCase();
    return _shape.hasMatch(number) && number.length.isEven ? number : null;
  }

  @override
  State<NumberSheet> createState() => _NumberSheetState();
}

class _NumberSheetState extends State<NumberSheet> {
  final TextEditingController _number = TextEditingController();
  bool _tried = false;

  @override
  void dispose() {
    _number.dispose();
    super.dispose();
  }

  void _submit() {
    final number = NumberSheet.normalize(_number.text);
    if (number == null) {
      setState(() => _tried = true);
    } else {
      Navigator.of(context).pop(number);
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    return Padding(
      padding: EdgeInsets.fromLTRB(Shape.page, 0, Shape.page, 20 + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Semantics(header: true, child: Text(texts.manualTitle, style: Theme.of(context).textTheme.headlineSmall)),
          const SizedBox(height: 14),
          TextField(
            controller: _number,
            autofocus: true,
            autocorrect: false,
            enableSuggestions: false,
            textCapitalization: TextCapitalization.characters,
            keyboardType: TextInputType.visiblePassword,
            maxLength: 32,
            decoration: InputDecoration(
              labelText: texts.manualTitle,
              helperText: texts.manualHint,
              helperMaxLines: 3,
              counterText: '',
              errorText: _tried && NumberSheet.normalize(_number.text) == null ? texts.manualInvalid : null,
            ),
            onChanged: (_) => setState(() {}),
            onSubmitted: (_) => _submit(),
          ),
          const SizedBox(height: 16),
          BusyButton(label: texts.manualCheck, onPressed: _submit),
        ],
      ),
    );
  }
}
