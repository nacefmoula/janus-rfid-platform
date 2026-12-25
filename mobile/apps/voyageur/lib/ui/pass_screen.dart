import 'dart:async';

import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/pass.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';
import 'qr_picture.dart';
import 'scope.dart';

/// Le code à montrer au contrôleur. Il change toutes les quinze secondes, et l'heure avance à la seconde : une image arrêtée se voit.
class PassScreen extends StatefulWidget {
  const PassScreen({super.key, required this.traveller, required this.pass});

  final Traveller traveller;
  final DigitalPass pass;

  static Future<void> open(BuildContext context, DigitalPass pass) {
    final traveller = VoyageurScope.of(context);
    return Navigator.of(context).push(
      MaterialPageRoute<void>(
        builder: (_) => PassScreen(traveller: traveller, pass: pass),
      ),
    );
  }

  @override
  State<PassScreen> createState() => _PassScreenState();
}

class _PassScreenState extends State<PassScreen> with WidgetsBindingObserver {
  Timer? _refresh;
  Timer? _second;
  String? _code;
  bool _ready = false;
  bool _phoneProblem = false;
  final Task _renewal = Task();
  ({BoardingOutcome outcome, String vehicle, DateTime at})? _boarded;
  ScanUnavailable<VehicleSticker>? _noCamera;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    unawaited(_start());
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_start());
    } else if (state == AppLifecycleState.paused) {
      _stop();
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _stop();
    _renewal.dispose();
    super.dispose();
  }

  Future<void> _start() async {
    _stop();
    _refresh = Timer.periodic(passRefresh, (_) => unawaited(_draw()));
    _second = Timer.periodic(const Duration(seconds: 1), (_) => setState(() {}));
    // Un écran sombre se lit mal : la luminosité monte le temps de montrer le code.
    unawaited(widget.traveller.services.phone.showCode(enabled: true));
    await _draw();
  }

  void _stop() {
    _refresh?.cancel();
    _second?.cancel();
    unawaited(widget.traveller.services.phone.showCode(enabled: false));
  }

  Future<void> _draw() async {
    String? code;
    var problem = false;
    try {
      code = await widget.traveller.wallet.codeOf(widget.pass.id);
    } on PhoneFailure {
      problem = true;
    }
    if (mounted) {
      setState(() {
        _code = code;
        _ready = true;
        _phoneProblem = problem;
      });
    }
  }

  Future<void> _renew() async {
    await _renewal.run(() => widget.traveller.wallet.install(widget.pass.id));
    await _draw();
  }

  /// Autocollant du bus : la montée est notée, et rien n'est payé ni bloqué par ce geste.
  Future<void> _board() async {
    final texts = Texts.of(context);
    final result = await widget.traveller.scanner.scan(
      (prefix: VehicleSticker.prefix, parse: VehicleSticker.parse),
      (title: texts.boardScan, hint: texts.boardHint, wrong: texts.boardWrong, close: texts.cancel),
    );
    if (!mounted) {
      return;
    }
    setState(() => _noCamera = result is ScanUnavailable<VehicleSticker> ? result : null);
    if (result case Scanned(value: final sticker)) {
      final at = widget.traveller.services.clock.now();
      try {
        final outcome = await widget.traveller.board(widget.pass, sticker);
        unawaited(HapticFeedback.mediumImpact());
        if (mounted) {
          setState(() => _boarded = (outcome: outcome, vehicle: sticker.vehicle, at: at));
        }
      } on PhoneFailure {
        if (mounted) {
          setState(() => _phoneProblem = true);
        }
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final dates = Dates(texts.localeName);
    final now = widget.traveller.services.clock.now();
    return Scaffold(
      appBar: AppBar(title: Text(texts.passTitle)),
      body: SafeArea(
        top: false,
        child: ListView(
          padding: const EdgeInsets.fromLTRB(Shape.page, 16, Shape.page, 24),
          children: [
            Text(widget.pass.nameIn(texts.localeName), textAlign: TextAlign.center, style: styles.headlineSmall),
            Text(texts.until(dates.short(widget.pass.lastDay)), textAlign: TextAlign.center, style: styles.bodyMedium),
            const SizedBox(height: 14),
            if (_phoneProblem) Notice(UiTexts.of(context).failurePhone, tone: Tone.problem),
            Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 380),
                child: _code == null ? _waiting(texts) : _picture(texts, _code!, now),
              ),
            ),
            const SizedBox(height: 18),
            if (_boarded case final boarded?) ...[_answer(texts, dates, boarded), const SizedBox(height: 12)],
            if (_noCamera case final problem?) ...[
              Notice(problem.refused ? texts.cameraRefused : texts.cameraMissing, tone: Tone.warning),
              const SizedBox(height: 12),
            ],
            OutlinedButton.icon(
              onPressed: () => unawaited(_board()),
              icon: const Icon(Icons.directions_bus_rounded),
              label: Text(texts.boardOpen),
            ),
            const SizedBox(height: 8),
            Text(texts.boardWhy, textAlign: TextAlign.center, style: styles.bodySmall),
          ],
        ),
      ),
    );
  }

  Widget _picture(Texts texts, String code, DateTime now) {
    final local = tunisTime(now);
    String two(int number) => '$number'.padLeft(2, '0');
    return Column(
      children: [
        ClipRRect(
          borderRadius: BorderRadius.circular(Shape.control),
          child: QrPicture(text: code, label: texts.passCode),
        ),
        const SizedBox(height: 10),
        ExcludeSemantics(
          child: Text(
            isolate('${two(local.hour)}:${two(local.minute)}:${two(local.second)}'),
            style: Theme.of(context).textTheme.headlineMedium!
                .copyWith(fontFeatures: const [FontFeature.tabularFigures()]),
          ),
        ),
        const SizedBox(height: 4),
        Text(texts.passCodeHint, textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodyMedium),
      ],
    );
  }

  /// Pas de code : le titre n'est jamais arrivé, ou le téléphone est resté trop longtemps sans réseau.
  Widget _waiting(Texts texts) => !_ready
      ? const SizedBox(height: 240)
      : AnimatedBuilder(
          animation: _renewal,
          builder: (context, _) => Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: 12,
            children: [
              Notice(texts.passRenew, tone: Tone.warning),
              if (_renewal.failure case final failure?)
                Notice(failureText(UiTexts.of(context), failure), tone: Tone.problem),
              BusyButton(label: texts.passRenewNow, busy: _renewal.busy, onPressed: () => unawaited(_renew())),
            ],
          ),
        );

  Widget _answer(Texts texts, Dates dates, ({BoardingOutcome outcome, String vehicle, DateTime at}) boarded) =>
      switch (boarded.outcome) {
        BoardingOutcome.recorded => Notice(
          texts.boardDone(isolate(boarded.vehicle), dates.time(boarded.at)),
          tone: Tone.good,
        ),
        BoardingOutcome.waiting => Notice(
          texts.boardWaiting(isolate(boarded.vehicle), dates.time(boarded.at)),
          tone: Tone.good,
        ),
        BoardingOutcome.unknownVehicle => Notice(texts.boardUnknown, tone: Tone.warning),
        BoardingOutcome.refused => Notice(texts.boardRefused, tone: Tone.warning),
      };
}
