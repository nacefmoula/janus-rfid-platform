import 'dart:async';

import 'package:janus_device/janus_device.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection_repository.dart';
import '../src/l10n/texts.dart';
import 'duty.dart';
import 'home_shell.dart';
import 'scope.dart';

/// Janus Contrôle.
class ControleApp extends StatefulWidget {
  const ControleApp({
    super.key,
    required this.services,
    required this.inspections,
    required this.reader,
    this.themeMode = ThemeMode.system,
  });

  final JanusServices services;
  final InspectionRepository inspections;
  final CardReader reader;
  final ThemeMode themeMode;

  @override
  State<ControleApp> createState() => _ControleAppState();
}

class _ControleAppState extends State<ControleApp> {
  late final Duty _duty = Duty(widget.inspections, widget.services.sessions);

  @override
  void initState() {
    super.initState();
    unawaited(_open());
  }

  Future<void> _open() async {
    await widget.services.sessions.restore();
    await widget.inspections.open();
  }

  @override
  void dispose() {
    _duty.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => ControleScope(
    services: widget.services,
    inspections: widget.inspections,
    duty: _duty,
    reader: widget.reader,
    child: MaterialApp(
      onGenerateTitle: (context) => Texts.of(context).appName,
      debugShowCheckedModeBanner: false,
      theme: janusTheme(Brightness.light),
      darkTheme: janusTheme(Brightness.dark),
      themeMode: widget.themeMode,
      locale: const Locale('fr'),
      supportedLocales: Texts.supportedLocales,
      localizationsDelegates: const [Texts.delegate, UiTexts.delegate, ...GlobalMaterialLocalizations.delegates],
      home: SessionGate(
        appName: 'Janus Contrôle',
        sessions: widget.services.sessions,
        deviceName: widget.services.phone.name,
        signInExtra: widget.services.environment.simulation
            ? (context, fill) => DemoAccounts(api: widget.services.api, role: 'INSPECTOR', onChosen: fill)
            : null,
        home: (context, session) => HomeShell(session: session),
      ),
    ),
  );
}
