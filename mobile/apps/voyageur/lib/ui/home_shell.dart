import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/reminders.dart';
import '../src/l10n/texts.dart';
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
  final ValueChanged<String> onLanguage;

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> with WidgetsBindingObserver {
  late final Traveller _traveller = VoyageurScope.of(context);
  int _tab = 0;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    WidgetsBinding.instance.addPostFrameCallback((_) => unawaited(_read(_traveller.start)));
  }

  /// Lit, puis prépare les notifications avec ce qui vient d'arriver.
  Future<void> _read(Future<void> Function() read) async {
    await read();
    if (mounted) {
      await _traveller.planNotices(Texts.of(context));
    }
  }

  @override
  void didUpdateWidget(HomeShell old) {
    super.didUpdateWidget(old);
    if (old.language != widget.language) {
      // Les rappels déjà prévus passent dans la nouvelle langue.
      WidgetsBinding.instance.addPostFrameCallback((_) => unawaited(_read(() async {})));
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_read(_traveller.refresh));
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
        builder: (context) => AccountScreen(
          sessions: _traveller.services.sessions,
          localTime: tunisTime,
          beforeSignOut: (context) async {
            await _traveller.forget();
            if (context.mounted) {
              Navigator.of(context).popUntil((route) => route.isFirst);
            }
            return true;
          },
          extra: [
            SettingRow(
              icon: Icons.translate_rounded,
              label: Texts.of(context).language,
              value: Texts.of(context).localeName == 'ar' ? Texts.of(context).arabic : Texts.of(context).french,
              onTap: () => widget.onLanguage(Texts.of(context).localeName == 'ar' ? 'fr' : 'ar'),
            ),
          ],
        ),
      ),
    ),
  );

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final traveller = VoyageurScope.of(context);
    final urgent = traveller.reminders.where((reminder) => reminder is! HolidayComes).length;
    return Scaffold(
      appBar: AppBar(
        automaticallyImplyLeading: false,
        titleSpacing: Shape.page,
        title: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const JanusMark(size: 26),
            const SizedBox(width: 10),
            Flexible(child: Text(texts.appName, overflow: TextOverflow.ellipsis)),
          ],
        ),
        actions: [
          IconButton(
            tooltip: texts.account,
            onPressed: () => unawaited(_openAccount()),
            icon: const Icon(Icons.account_circle_outlined, size: 30),
          ),
          const SizedBox(width: 6),
        ],
      ),
      body: SafeArea(
        top: false,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 720),
            child: IndexedStack(
              index: _tab,
              sizing: StackFit.expand,
              children: [
                MyCardScreen(onReminders: () => setState(() => _tab = 3)),
                const TripsScreen(),
                const LinesScreen(),
                const RemindersScreen(),
              ],
            ),
          ),
        ),
      ),
      bottomNavigationBar: DecoratedBox(
        decoration: BoxDecoration(
          border: Border(top: BorderSide(color: colors.rule)),
        ),
        child: NavigationBar(
          selectedIndex: _tab,
          onDestinationSelected: (tab) => setState(() => _tab = tab),
          destinations: [
            NavigationDestination(
              icon: const Icon(Icons.credit_card_outlined),
              selectedIcon: const Icon(Icons.credit_card_rounded),
              label: texts.tabCard,
            ),
            NavigationDestination(
              icon: const Icon(Icons.tram_outlined),
              selectedIcon: const Icon(Icons.tram_rounded),
              label: texts.tabTrips,
            ),
            NavigationDestination(
              icon: const Icon(Icons.route_outlined),
              selectedIcon: const Icon(Icons.route_rounded),
              label: texts.tabLines,
            ),
            NavigationDestination(
              icon: Badge(
                isLabelVisible: urgent > 0,
                label: Text('$urgent'),
                child: const Icon(Icons.notifications_outlined),
              ),
              selectedIcon: Badge(
                isLabelVisible: urgent > 0,
                label: Text('$urgent'),
                child: const Icon(Icons.notifications_rounded),
              ),
              label: texts.tabReminders,
            ),
          ],
        ),
      ),
    );
  }
}
