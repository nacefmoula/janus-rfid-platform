import 'dart:async';

import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'duty.dart';
import 'reader_target.dart';
import 'report_sheet.dart';
import 'scope.dart';
import 'verdict_view.dart';

/// Titres attendus par l'appareil photo ; le contrôle du code se fait ensuite, champ par champ.
const CodeShape<String> passShape = (prefix: PassTicket.prefix, parse: _asRead);
String? _asRead(String text) => text;

/// Contrôle des cartes et des titres. Le lecteur écoute en continu : la carte suivante remplace la réponse affichée, sans toucher l'écran.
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

  /// Au-delà, personne n'attend plus devant une rame : l'écran dit « à vérifier », et la réponse le remplacera si elle arrive.
  static const Duration _patience = Duration(milliseconds: 1500);
  static const Duration _foreignShown = Duration(seconds: 4);

  late final ControleScope _scope = ControleScope.of(context);
  late final AwakeTimer _awake = AwakeTimer(_scope.services.phone.keepScreenOn);
  StreamSubscription<CardSeen>? _cards;
  ReaderState _reader = ReaderState.ready;
  Inspection? _shown;

  /// Chaque carte approchée a son rang. Seule la dernière parle à l'écran ; les autres sont gardées et envoyées quand même.
  int _rank = 0;
  bool _busy = false;
  Timer? _slow;
  Timer? _foreign;
  String? _lastCard;
  DateTime? _lastAt;
  String? _said;
  List<DemoCard> _demo = const [];
  bool _storageFull = false;
  ScanUnavailable<String>? _noCamera;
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
      if (widget.active) {
        _awake.touch();
      }
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _scope.duty.removeListener(_followDuty);
    _slow?.cancel();
    _foreign?.cancel();
    _awake.release();
    unawaited(_cards?.cancel());
    super.dispose();
  }

  void _listen() {
    if (widget.active && _cards == null) {
      _cards = _scope.reader.cards.listen(_onCard, onError: (Object _) => unawaited(_readState()));
      _awake.touch();
    } else if (!widget.active && _cards != null) {
      unawaited(_cards!.cancel());
      _cards = null;
      _awake.release();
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

  /// La réponse du serveur à un contrôle encore affiché remplace ce que le téléphone disait sans lui.
  void _followDuty() {
    if (!mounted) {
      return;
    }
    if (_shown case final shown?) {
      final fresh = _scope.inspections.find(shown.requestId);
      if (fresh != null && (fresh.verdict != shown.verdict || (fresh.answer == null) != (shown.answer == null))) {
        _show(fresh, felt: fresh.verdict != shown.verdict);
        return;
      }
    }
    setState(() {});
    if (_scope.duty.online && _demo.isEmpty && _scope.services.environment.simulation) {
      unawaited(_readDemo());
    }
  }

  /// Une feuille est ouverte par-dessus : une carte qui passe n'efface pas ce que le contrôleur est en train d'écrire.
  bool get _inFront => ModalRoute.of(context)?.isCurrent ?? true;

  void _onCard(CardSeen seen) {
    if (!_inFront) {
      return;
    }
    _awake.touch();
    switch (seen) {
      case ForeignSeen():
        _signal(PhoneSignal.no);
        _foreign?.cancel();
        setState(() {
          _shown = null;
          _foreign = Timer(_foreignShown, _forgetForeign);
        });
      case NumberSeen(:final number):
        final now = DateTime.now();
        if (number == _lastCard && _lastAt != null && now.difference(_lastAt!) < _sameCard) {
          _lastAt = now;
          return;
        }
        unawaited(_check(number, CardSource.reader));
    }
  }

  void _forgetForeign() {
    _foreign?.cancel();
    if (mounted) {
      setState(() => _foreign = null);
    }
  }

  Future<void> _check(String number, CardSource source) async {
    final place = _scope.duty.place;
    if (place == null) {
      return;
    }
    final rank = ++_rank;
    _lastCard = number;
    _lastAt = DateTime.now();
    _slow?.cancel();
    unawaited(HapticFeedback.selectionClick());
    _foreign?.cancel();
    setState(() {
      _foreign = null;
      _busy = true;
      _storageFull = false;
      _said = null;
      _shown = null;
    });
    try {
      final inspection = await _scope.inspections.check(
        number,
        place,
        source: source,
        written: (first) {
          if (!mounted || rank != _rank) {
            return;
          }
          if (first.verdict == Verdict.blocked) {
            // Bloquée d'après la liste du téléphone : la personne n'attend pas le réseau pour l'apprendre.
            _show(first);
          } else {
            _slow = Timer(_patience, () {
              if (mounted && rank == _rank && _busy) {
                _show(_scope.inspections.find(first.requestId) ?? first);
              }
            });
          }
        },
      );
      if (mounted && rank == _rank && (_busy || _shown?.requestId == inspection.requestId)) {
        final before = _shown?.verdict;
        _show(inspection, felt: inspection.verdict != before);
      }
    } on PhoneFailure {
      if (mounted && rank == _rank) {
        setState(() {
          _busy = false;
          _storageFull = true;
        });
      }
    } finally {
      if (rank == _rank) {
        _slow?.cancel();
      }
    }
  }

  /// Lit le code d'un téléphone ou d'une feuille. Le téléphone répond tout de suite, avec ou sans réseau.
  Future<void> _scanPass() async {
    final place = _scope.duty.place;
    if (place == null) {
      return;
    }
    _awake.touch();
    final texts = Texts.of(context);
    final result = await _scope.scanner.scan(passShape, (
      title: texts.scanPass,
      hint: texts.scanHint,
      wrong: texts.scanWrong,
      close: texts.cancel,
    ));
    if (!mounted) {
      return;
    }
    _awake.touch();
    setState(() => _noCamera = result is ScanUnavailable<String> ? result : null);
    if (result case Scanned(value: final code)) {
      final rank = ++_rank;
      setState(() {
        _busy = true;
        _storageFull = false;
        _said = null;
        _shown = null;
      });
      try {
        final inspection = await _scope.inspections.checkPass(
          code,
          place,
          written: (first) {
            if (mounted && rank == _rank && first.verdict != Verdict.unverified) {
              _show(first);
            }
          },
        );
        if (mounted && rank == _rank && (_busy || _shown?.requestId == inspection.requestId)) {
          final before = _shown?.verdict;
          _show(inspection, felt: inspection.verdict != before);
        }
      } on PhoneFailure {
        if (mounted && rank == _rank) {
          setState(() {
            _busy = false;
            _storageFull = true;
          });
        }
      }
    }
  }

  void _show(Inspection inspection, {bool felt = true}) {
    if (felt) {
      _feel(inspection);
    }
    setState(() {
      _busy = false;
      _shown = inspection;
    });
  }

  /// Chaque réponse se sent sans regarder l'écran : une impulsion pour oui, deux longues pour non, trois courtes à vérifier.
  void _feel(Inspection inspection) => _signal(switch (inspection.verdict) {
    Verdict.valid when inspection.isPass => PhoneSignal.yes,
    Verdict.valid when inspection.answer!.needsProof => PhoneSignal.proof,
    Verdict.valid => PhoneSignal.yes,
    Verdict.invalid || Verdict.blocked => PhoneSignal.no,
    Verdict.unverified || Verdict.refused => PhoneSignal.check,
  });

  void _signal(PhoneSignal signal) => unawaited(_scope.services.phone.signal(signal, sound: _scope.duty.sound));

  Future<void> _enterNumber() async {
    _awake.touch();
    final number = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => const NumberSheet(),
    );
    if (number != null && mounted) {
      await _check(number, CardSource.typed);
    }
  }

  Future<void> _report(Inspection inspection) async {
    final said = await askReport(context, inspection);
    if (said != null && mounted) {
      setState(() => _said = said);
    }
  }

  void _next() => setState(() {
    _shown = null;
    _said = null;
  });

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final duty = _scope.duty;
    final shown = _shown;
    return BackAction(
      enabled: shown != null,
      onBack: _next,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          PlaceBar(duty: duty, thin: AppShell.isLow(context)),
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
                      reported: _scope.inspections.isReported(shown),
                      said: _said,
                      nextLabel: shown.isPass ? texts.nextPass : texts.nextCard,
                      onNext: shown.isPass ? () => unawaited(_scanPass()) : _next,
                      onReport: shown.verdict == Verdict.refused ? null : () => unawaited(_report(shown)),
                    ),
            ),
          ),
        ],
      ),
    );
  }

  /// Titre, explication et action de l'écran d'attente : ce que le lecteur peut faire maintenant.
  ({String title, String hint, String? action, VoidCallback? onAction}) _state(Texts texts) {
    if (_busy) {
      return (title: texts.readerChecking, hint: '', action: null, onAction: null);
    }
    if (_foreign != null) {
      return (title: texts.readerForeign, hint: texts.readerForeignHint, action: null, onAction: null);
    }
    return switch (_reader) {
      ReaderState.off => (
        title: texts.readerOff,
        hint: texts.readerOffHint,
        action: texts.readerOffAction,
        onAction: () => unawaited(_scope.reader.openSettings()),
      ),
      ReaderState.missing => (
        title: texts.readerMissing,
        hint: texts.readerMissingHint,
        action: texts.manualOpen,
        onAction: () => unawaited(_enterNumber()),
      ),
      ReaderState.ready => (title: texts.readerReady, hint: texts.readerHint, action: null, onAction: null),
    };
  }

  /// Hors réseau : depuis quand la liste des cartes bloquées est connue. Un réseau piégé, lui, a son propre message.
  Widget _offline(Texts texts, Duty duty) {
    if (duty.failure case final UntrustedServer failure) {
      return Notice(failureText(UiTexts.of(context), failure), tone: Tone.problem);
    }
    final at = _scope.inspections.blockedAt;
    if (at == null) {
      return Notice(texts.offlineListNever, tone: Tone.warning);
    }
    final local = tunisTime(at);
    return Notice(
      _scope.inspections.isBlockedListOld ? texts.offlineListOld(local, local) : texts.offlineList(local, local),
      tone: Tone.warning,
    );
  }

  Widget _waiting(Texts texts, Duty duty) {
    final styles = Theme.of(context).textTheme;
    final colors = JanusColors.of(context);
    final state = _state(texts);
    final last = _scope.inspections.recent.firstOrNull;
    final low = AppShell.isLow(context);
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
                    if (!duty.online) _offline(texts, duty),
                    if (_noCamera case final problem?)
                      Notice(
                        problem.refused ? texts.cameraRefused : texts.cameraMissing,
                        tone: Tone.warning,
                        action: problem.refused ? texts.openSettings : null,
                        onAction: problem.refused
                            ? () => unawaited(_scope.services.phone.openSettings(PhoneSettings.application))
                            : null,
                      ),
                  ],
                ),
              ),
              Padding(
                padding: EdgeInsets.symmetric(vertical: low ? 8 : 18, horizontal: Shape.page),
                child: Column(
                  children: [
                    ReaderTarget(
                      busy: _busy,
                      listening: _reader == ReaderState.ready,
                      size: low ? 112 : (size.maxHeight * 0.36).clamp(120, 208),
                    ),
                    SizedBox(height: low ? 8 : 18),
                    Semantics(
                      liveRegion: true,
                      child: Text(state.title, textAlign: TextAlign.center, style: styles.headlineMedium),
                    ),
                    const SizedBox(height: 6),
                    ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 340),
                      child: Text(
                        state.hint,
                        textAlign: TextAlign.center,
                        style: styles.bodyMedium!.copyWith(color: colors.inkSoft),
                      ),
                    ),
                    if (state.action case final action?) ...[
                      const SizedBox(height: 16),
                      FilledButton(onPressed: state.onAction, child: Text(action)),
                    ],
                    if (!_busy) ...[
                      const SizedBox(height: 16),
                      FilledButton.icon(
                        onPressed: () => unawaited(_scanPass()),
                        icon: const Icon(Icons.qr_code_scanner_rounded),
                        label: Text(texts.scanPass),
                      ),
                    ],
                  ],
                ),
              ),
              Padding(
                padding: const EdgeInsets.only(bottom: 14),
                child: Column(
                  children: [
                    if (_scope.services.environment.simulation) ...[
                      _DemoCards(cards: _demo, onChosen: _present),
                      const SizedBox(height: 14),
                    ],
                    Wrap(
                      alignment: WrapAlignment.center,
                      spacing: 10,
                      runSpacing: 4,
                      children: [
                        if (_reader != ReaderState.missing)
                          OutlinedButton.icon(
                            onPressed: () => unawaited(_enterNumber()),
                            icon: const Icon(Icons.dialpad_rounded),
                            label: Text(texts.manualOpen),
                          ),
                        if (last != null && !_busy)
                          TextButton.icon(
                            onPressed: () => setState(() => _shown = last),
                            icon: const Icon(Icons.history_rounded),
                            label: Text(texts.previousCheck),
                          ),
                      ],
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
      unawaited(_check(card.cardUid, CardSource.reader));
    }
  }
}

/// Où se fait le contrôle : la ligne, l'arrêt, et deux flèches pour avancer avec la rame.
class PlaceBar extends StatelessWidget {
  const PlaceBar({super.key, required this.duty, this.thin = false});

  final Duty duty;

  /// Téléphone couché : le petit plan de la ligne laisse sa place à la réponse.
  final bool thin;

  Future<void> _choose(BuildContext context) => showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => PlaceSheet(duty: duty),
  );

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
            padding: thin
                ? const EdgeInsets.symmetric(horizontal: 6)
                : const EdgeInsetsDirectional.fromSTEB(6, 8, 6, 6),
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
                    onTap: () => unawaited(_choose(context)),
                    child: Semantics(
                      button: true,
                      hint: texts.stopChoose,
                      child: Padding(
                        padding: const EdgeInsets.symmetric(vertical: 4, horizontal: 6),
                        child: Row(
                          children: [
                            LineBadge(code: line.code, color: lineColor(line.color), size: thin ? 32 : 38),
                            const SizedBox(width: 12),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    line.stopName(place.stop),
                                    maxLines: thin ? 1 : 2,
                                    overflow: TextOverflow.ellipsis,
                                    style: styles.titleLarge,
                                  ),
                                  Text(texts.stopOf(index + 1, line.stops.length), style: styles.bodySmall),
                                ],
                              ),
                            ),
                            Icon(Icons.expand_more_rounded, color: colors.inkSoft),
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
          if (!thin)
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

/// Changer d'arrêt, de ligne, ou finir : un appui de trop sur le lieu ne termine plus le service.
class PlaceSheet extends StatelessWidget {
  const PlaceSheet({super.key, required this.duty});

  final Duty duty;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final line = duty.line!;
    void leave(Place? place) {
      Navigator.of(context).pop();
      unawaited(duty.move(place));
    }

    return ListView(
      shrinkWrap: true,
      padding: const EdgeInsets.fromLTRB(Shape.page, 0, Shape.page, 20),
      children: [
        Row(
          children: [
            LineBadge(code: line.code, color: lineColor(line.color)),
            const SizedBox(width: 12),
            Expanded(
              child: Semantics(header: true, child: Text(texts.placeTitle, style: styles.headlineSmall)),
            ),
          ],
        ),
        const SizedBox(height: 10),
        for (final (index, stop) in line.stops.indexed)
          Semantics(
            selected: stop.code == duty.place?.stop,
            button: true,
            child: InkWell(
              onTap: () => leave((line: line.code, stop: stop.code)),
              child: IntrinsicHeight(
                child: Row(
                  children: [
                    StopRail(color: lineColor(line.color), first: index == 0, last: index == line.stops.length - 1),
                    const SizedBox(width: 12),
                    Expanded(
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(minHeight: 50),
                        child: Align(
                          alignment: AlignmentDirectional.centerStart,
                          child: Text(stop.name, style: styles.titleMedium),
                        ),
                      ),
                    ),
                    if (stop.code == duty.place?.stop) Icon(Icons.check_rounded, color: colors.ink),
                  ],
                ),
              ),
            ),
          ),
        const SizedBox(height: 14),
        OutlinedButton.icon(
          onPressed: () => leave(null),
          icon: const Icon(Icons.swap_horiz_rounded),
          label: Text(texts.dutyChangeLine),
        ),
      ],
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
  const _DemoCards({required this.cards, required this.onChosen});

  final List<DemoCard> cards;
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
                    onTap: () => onChosen(card),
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
