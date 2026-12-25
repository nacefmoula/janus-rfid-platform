import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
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
    required this.scanner,
    this.themeMode = ThemeMode.system,
  });

  final JanusServices services;
  final InspectionRepository inspections;
  final CardReader reader;
  final CodeScanner scanner;
  final ThemeMode themeMode;

  @override
  State<ControleApp> createState() => _ControleAppState();
}

class _ControleAppState extends State<ControleApp> {
  late final Duty _duty = Duty(
    widget.inspections,
    widget.services.sessions,
    widget.services.documents,
    widget.services.phone.networkBack,
  );

  /// L'heure d'abord, puis la file d'envoi, puis la session : au premier écran, rien de ce qui attend n'est oublié.
  Future<void> _open() async {
    await widget.services.sessions.restoreClock();
    await widget.inspections.open();
    await widget.services.sessions.restore();
  }

  /// L'application du contrôleur n'existe qu'en français.
  final Texts _texts = lookupTexts(const Locale('fr'));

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
    scanner: widget.scanner,
    child: MaterialApp(
      onGenerateTitle: (context) => Texts.of(context).appName,
      debugShowCheckedModeBanner: false,
      theme: janusTheme(Brightness.light),
      darkTheme: janusTheme(Brightness.dark),
      themeMode: widget.themeMode,
      locale: const Locale('fr'),
      supportedLocales: Texts.supportedLocales,
      localizationsDelegates: const [Texts.delegate, UiTexts.delegate, ...GlobalMaterialLocalizations.delegates],
      builder: (context, child) =>
          TrialBanner(enabled: widget.services.environment.trial, label: 'ESSAI', child: child!),
      home: SessionGate(
        appName: 'Janus Contrôle',
        start: _open,
        sessions: widget.services.sessions,
        deviceName: widget.services.phone.name,
        forgotten: _texts.forgotten,
        lock: (
          isSet: widget.services.phone.isLocked,
          openSettings: () => widget.services.phone.openSettings(PhoneSettings.lock),
        ),
        signInExtra: widget.services.environment.simulation
            ? (context, fill) => DemoAccounts(api: widget.services.api, role: 'INSPECTOR', onChosen: fill)
            : null,
        home: (context, session) => HomeShell(session: session),
      ),
    ),
  );
}
