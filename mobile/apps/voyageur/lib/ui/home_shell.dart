import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/reminders.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';
import 'lines_screen.dart';
import 'my_card_screen.dart';
import 'reminders_screen.dart';
import 'scope.dart';
import 'trips_screen.dart';

/// Les quatre écrans du voyageur, et son compte.
class HomeShell extends StatefulWidget {
  const HomeShell({super.key, required this.session, required this.language, required this.onLanguage});

  final Session session;
  final String language;
  final Future<void> Function(String language) onLanguage;

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> with WidgetsBindingObserver {
  late final Traveller _traveller = VoyageurScope.of(context);
  int _tab = 0;

  /// Le téléphone s'ouvre sans code : la personne est prévenue, sans être bloquée.
  bool _unlocked = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    WidgetsBinding.instance.addPostFrameCallback((_) => unawaited(_start()));
  }

  Future<void> _start() async {
    _unlocked = !await _traveller.services.phone.isLocked();
    if (mounted) {
      await _traveller.start();
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_traveller.refresh());
      // La permission a pu changer dans les réglages d'Android.
      unawaited(_traveller.checkNotices());
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  Future<void> _openAccount() => Navigator.of(context).push(
    MaterialPageRoute<void>(
      builder: (_) => Builder(
        builder: (context) {
          final phone = _traveller.services.phone;
          final ui = UiTexts.of(context);
          return AccountScreen(
            sessions: _traveller.services.sessions,
            localTime: tunisTime,
            notices: [
              if (_unlocked)
                Notice(
                  ui.lockAdvice,
                  tone: Tone.warning,
                  action: ui.lockOpen,
                  onAction: () => unawaited(phone.openSettings(PhoneSettings.lock)),
                ),
            ],
            extra: [
              Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: 10,
                  children: [
                    Text(Texts.of(context).language, style: Theme.of(context).textTheme.titleMedium),
                    ChoiceRow(
                      options: languageNames,
                      chosen: Texts.of(context).localeName,
                      onChosen: (language) => unawaited(widget.onLanguage(language)),
                    ),
                  ],
                ),
              ),
            ],
          );
        },
      ),
    ),
  );

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final traveller = VoyageurScope.of(context);
    final urgent = traveller.reminders.where((reminder) => reminder is! HolidayComes).length;
    return AppShell(
      appName: texts.appName,
      selected: _tab,
      onSelected: (tab) => setState(() => _tab = tab),
      actions: [
        IconButton(
          tooltip: texts.account,
          onPressed: () => unawaited(_openAccount()),
          icon: InitialsAvatar(name: widget.session.displayName, size: 36),
        ),
      ],
      tabs: [
        (
          icon: Icons.credit_card_outlined,
          chosen: Icons.credit_card_rounded,
          label: texts.tabCard,
          count: 0,
          countLabel: null,
        ),
        (icon: Icons.tram_outlined, chosen: Icons.tram_rounded, label: texts.tabTrips, count: 0, countLabel: null),
        (icon: Icons.route_outlined, chosen: Icons.route_rounded, label: texts.tabLines, count: 0, countLabel: null),
        (
          icon: Icons.notifications_outlined,
          chosen: Icons.notifications_rounded,
          label: texts.tabReminders,
          count: urgent,
          countLabel: texts.remindersCount(urgent),
        ),
      ],
      children: [
        MyCardScreen(onReminders: () => setState(() => _tab = 3)),
        const TripsScreen(),
        const LinesScreen(),
        const RemindersScreen(),
      ],
    );
  }
}
