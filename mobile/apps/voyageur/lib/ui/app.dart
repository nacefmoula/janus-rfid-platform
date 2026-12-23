import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../src/l10n/texts.dart';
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

  @override
  void initState() {
    super.initState();
    unawaited(_open());
  }

  Future<void> _open() async {
    final chosen = await widget.traveller.services.documents.read(SessionRepository.languageDocument);
    if (mounted && (chosen == 'fr' || chosen == 'ar')) {
      setState(() => _language = chosen!);
    }
    await widget.traveller.services.sessions.restore();
  }

  void _choose(String language) {
    setState(() => _language = language);
    unawaited(widget.traveller.services.documents.write(SessionRepository.languageDocument, language));
  }

  @override
  Widget build(BuildContext context) {
    final arabic = _language == 'ar';
    final services = widget.traveller.services;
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
        home: SessionGate(
          appName: 'Janus Voyageur',
          sessions: services.sessions,
          deviceName: services.phone.name,
          signInExtra: (context, fill) =>
              _Access(traveller: widget.traveller, onFilled: fill, language: _language, onLanguage: _choose),
          home: (context, session) => HomeShell(session: session, language: _language, onLanguage: _choose),
        ),
      ),
    );
  }
}

/// Premier accès : le code remis au guichet, et le choix de la langue avant même de se connecter.
class _Access extends StatefulWidget {
  const _Access({required this.traveller, required this.onFilled, required this.language, required this.onLanguage});

  final Traveller traveller;
  final void Function(Credentials) onFilled;
  final String language;
  final ValueChanged<String> onLanguage;

  @override
  State<_Access> createState() => _AccessState();
}

class _AccessState extends State<_Access> {
  bool _noCamera = false;

  Future<void> _scan() async {
    final texts = Texts.of(context);
    final result = await widget.traveller.scanner.scan((
      title: texts.accessScan,
      hint: texts.accessHint,
      wrong: texts.accessWrong,
      close: texts.cancel,
    ));
    if (!mounted) {
      return;
    }
    setState(() => _noCamera = result is ScanUnavailable);
    if (result case Scanned(:final access)) {
      widget.onFilled((login: access.login, password: access.password));
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final other = widget.language == 'ar' ? 'fr' : 'ar';
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        OutlinedButton.icon(
          onPressed: () => unawaited(_scan()),
          icon: const Icon(Icons.qr_code_scanner_rounded),
          label: Text(texts.accessScan, textAlign: TextAlign.center),
        ),
        const SizedBox(height: 10),
        if (_noCamera) ...[Notice(texts.accessNoCamera, tone: Tone.warning), const SizedBox(height: 10)],
        Text(texts.accessHelp, style: Theme.of(context).textTheme.bodySmall!.copyWith(color: colors.inkSoft)),
        const SizedBox(height: 8),
        Center(
          child: TextButton.icon(
            onPressed: () => widget.onLanguage(other),
            icon: const Icon(Icons.translate_rounded),
            label: Text(other == 'ar' ? texts.arabic : texts.french),
          ),
        ),
        if (widget.traveller.services.environment.simulation) ...[
          const SizedBox(height: 14),
          DemoAccounts(api: widget.traveller.services.api, role: 'TRAVELLER', onChosen: widget.onFilled),
        ],
      ],
    );
  }
}
