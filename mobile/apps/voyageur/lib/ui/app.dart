import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../src/l10n/texts.dart';
import 'dates.dart';
import 'home_shell.dart';
import 'scope.dart';

/// Janus Voyageur, en français et en arabe.
class VoyageurApp extends StatefulWidget {
  const VoyageurApp({super.key, required this.traveller, this.themeMode = ThemeMode.system});

  final Traveller traveller;
  final ThemeMode themeMode;

  @override
  State<VoyageurApp> createState() => _VoyageurAppState();
}

class _VoyageurAppState extends State<VoyageurApp> {
  /// Langue choisie ; celle du téléphone tant que rien n'est choisi, et le français à défaut.
  String _language = PlatformDispatcher.instance.locale.languageCode == 'ar' ? 'ar' : 'fr';

  JanusServices get _services => widget.traveller.services;

  Future<void> _open() async {
    final chosen = await _services.documents.read(SessionRepository.languageDocument);
    if (mounted && (chosen == 'fr' || chosen == 'ar')) {
      setState(() => _language = chosen!);
    }
    await _services.sessions.restoreClock();
    await widget.traveller.outbox.open();
    await _services.sessions.restore();
  }

  Future<void> _choose(String language) async {
    setState(() => _language = language);
    try {
      await _services.documents.write(SessionRepository.languageDocument, language);
    } on PhoneFailure {
      // La langue vaut jusqu'à la fermeture de l'application.
    }
  }

  @override
  Widget build(BuildContext context) {
    final arabic = _language == 'ar';
    final texts = lookupTexts(Locale(_language));
    widget.traveller.speak(texts);
    return VoyageurScope(
      traveller: widget.traveller,
      child: MaterialApp(
        onGenerateTitle: (context) => Texts.of(context).appName,
        debugShowCheckedModeBanner: false,
        theme: janusTheme(Brightness.light, arabic: arabic),
        darkTheme: janusTheme(Brightness.dark, arabic: arabic),
        themeMode: widget.themeMode,
        locale: Locale(_language),
        supportedLocales: Texts.supportedLocales,
        localizationsDelegates: const [Texts.delegate, UiTexts.delegate, ...GlobalMaterialLocalizations.delegates],
        builder: (context, child) =>
            TrialBanner(enabled: _services.environment.trial, label: arabic ? 'تجربة' : 'ESSAI', child: child!),
        home: SessionGate(
          appName: texts.appName,
          start: _open,
          sessions: _services.sessions,
          deviceName: _services.phone.name,
          forgotten: texts.forgotten,
          refusals: {'organization_suspended': texts.suspended},
          signInTrailing: _OtherLanguage(language: _language, onChosen: _choose),
          signInExtra: (context, fill) => _Access(traveller: widget.traveller, onFilled: fill),
          home: (context, session) => HomeShell(session: session, language: _language, onLanguage: _choose),
        ),
      ),
    );
  }
}

/// L'autre langue, écrite dans cette langue : elle se trouve même quand on ne lit pas celle de l'écran.
class _OtherLanguage extends StatelessWidget {
  const _OtherLanguage({required this.language, required this.onChosen});

  final String language;
  final Future<void> Function(String language) onChosen;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final other = language == 'ar' ? 'fr' : 'ar';
    return TextButton.icon(
      onPressed: () => unawaited(onChosen(other)),
      style: TextButton.styleFrom(
        backgroundColor: colors.bar,
        foregroundColor: colors.onBar,
        minimumSize: const Size(48, 48),
        padding: const EdgeInsets.symmetric(horizontal: 16),
      ),
      icon: const Icon(Icons.translate_rounded, size: 20),
      label: Text(languageNames[other]!),
    );
  }
}

/// Premier accès : le code remis au guichet.
class _Access extends StatefulWidget {
  const _Access({required this.traveller, required this.onFilled});

  final Traveller traveller;
  final void Function(Credentials) onFilled;

  @override
  State<_Access> createState() => _AccessState();
}

class _AccessState extends State<_Access> {
  ScanUnavailable<AccessCode>? _noCamera;

  Future<void> _scan() async {
    final texts = Texts.of(context);
    final result = await widget.traveller.scanner.scan(AccessCode.shape, (
      title: texts.accessScan,
      hint: texts.accessHint,
      wrong: texts.accessWrong,
      close: texts.cancel,
    ));
    if (!mounted) {
      return;
    }
    setState(() => _noCamera = result is ScanUnavailable<AccessCode> ? result : null);
    if (result case Scanned(value: final access)) {
      widget.onFilled((login: access.login, password: access.password));
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        OutlinedButton.icon(
          onPressed: () => unawaited(_scan()),
          icon: const Icon(Icons.qr_code_scanner_rounded),
          label: Text(texts.accessScan, textAlign: TextAlign.center),
        ),
        const SizedBox(height: 10),
        if (_noCamera case final problem?) ...[
          Notice(
            problem.refused ? texts.accessRefused : texts.accessNoCamera,
            tone: Tone.warning,
            action: problem.refused ? texts.openSettings : null,
            onAction: problem.refused
                ? () => unawaited(widget.traveller.services.phone.openSettings(PhoneSettings.application))
                : null,
          ),
          const SizedBox(height: 10),
        ],
        Text(texts.accessHelp, style: Theme.of(context).textTheme.bodySmall!.copyWith(color: colors.inkSoft)),
        if (widget.traveller.services.environment.simulation) ...[
          const SizedBox(height: 14),
          DemoAccounts(api: widget.traveller.services.api, role: 'TRAVELLER', onChosen: widget.onFilled),
        ],
      ],
    );
  }
}
