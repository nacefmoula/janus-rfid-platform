import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'check_screen.dart';
import 'day_screen.dart';
import 'duty_screen.dart';
import 'incident_screen.dart';
import 'messages_screen.dart';
import 'scope.dart';
import 'tunis_time.dart';

/// Les quatre écrans du contrôleur, et son compte.
class HomeShell extends StatefulWidget {
  const HomeShell({super.key, required this.session});

  final Session session;

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> with WidgetsBindingObserver {
  static const String _read = 'read-messages';

  late final ControleScope _scope = ControleScope.of(context);
  late final Loader<Dated<List<FieldMessage>>> _messages = Loader(_scope.inspections.messages);
  int _tab = 0;
  int _readUntil = 0;
  int _shownUntil = 0;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    unawaited(_start());
  }

  Future<void> _start() async {
    await Future<void>.value();
    if (!mounted) {
      return;
    }
    _messages.addListener(_changed);
    _readUntil = int.tryParse(await _scope.services.documents.read(_read) ?? '') ?? 0;
    await Future.wait([_scope.duty.start(), _messages.load()]);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_scope.duty.start());
      unawaited(_messages.load());
    } else if (state == AppLifecycleState.paused) {
      _scope.duty.pause();
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _scope.duty.pause();
    _messages.dispose();
    super.dispose();
  }

  void _changed() {
    if (mounted) {
      setState(() {});
    }
  }

  int get _newest => (_messages.value?.value ?? const <FieldMessage>[]).fold(
    0,
    (newest, message) => message.id > newest ? message.id : newest,
  );
  int get _unread =>
      (_messages.value?.value ?? const <FieldMessage>[]).where((message) => message.id > _readUntil).length;

  void _select(int tab) {
    setState(() {
      if (tab == 3) {
        _shownUntil = _readUntil;
        _readUntil = _newest;
      }
      _tab = tab;
    });
    if (tab == 3) {
      unawaited(_scope.services.documents.write(_read, '$_readUntil'));
      unawaited(_messages.load());
    }
  }

  Future<bool> _confirmSignOut(BuildContext context) async {
    final waiting = _scope.duty.waiting;
    if (waiting == 0) {
      return true;
    }
    final texts = Texts.of(context);
    return await showDialog<bool>(
          context: context,
          builder: (context) => AlertDialog(
            title: Text(texts.signOutWaitingTitle),
            content: Text(texts.signOutWaiting(waiting)),
            actionsOverflowButtonSpacing: 4,
            actions: [
              TextButton(onPressed: () => Navigator.of(context).pop(true), child: Text(texts.signOutLeave)),
              FilledButton(onPressed: () => Navigator.of(context).pop(false), child: Text(texts.signOutStay)),
            ],
          ),
        ) ??
        false;
  }

  Future<void> _openAccount() => Navigator.of(context).push(
    MaterialPageRoute<void>(
      builder: (_) => AccountScreen(
        sessions: _scope.services.sessions,
        localTime: tunisTime,
        beforeSignOut: (context) async {
          final leave = await _confirmSignOut(context);
          if (leave && context.mounted) {
            Navigator.of(context).popUntil((route) => route.isFirst);
          }
          return leave;
        },
      ),
    ),
  );

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    return AnimatedBuilder(
      animation: _scope.duty,
      builder: (context, _) => Scaffold(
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
            if (_scope.duty.waiting > 0 || !_scope.duty.online)
              _Link(waiting: _scope.duty.waiting, online: _scope.duty.online, onTap: () => _select(1)),
            IconButton(
              tooltip: texts.account,
              onPressed: () => unawaited(_openAccount()),
              icon: InitialsAvatar(name: widget.session.displayName, size: 36),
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
                  TickerMode(
                    enabled: _tab == 0,
                    child: _scope.duty.line == null ? DutyScreen(duty: _scope.duty) : CheckScreen(active: _tab == 0),
                  ),
                  DayScreen(active: _tab == 1),
                  const IncidentScreen(),
                  MessagesScreen(messages: _messages, readUntil: _shownUntil),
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
            onDestinationSelected: _select,
            destinations: [
              NavigationDestination(
                icon: const Icon(Icons.contactless_outlined),
                selectedIcon: const Icon(Icons.contactless_rounded),
                label: texts.tabCheck,
              ),
              NavigationDestination(
                icon: const Icon(Icons.receipt_long_outlined),
                selectedIcon: const Icon(Icons.receipt_long_rounded),
                label: texts.tabDay,
              ),
              NavigationDestination(
                icon: const Icon(Icons.warning_amber_outlined),
                selectedIcon: const Icon(Icons.warning_rounded),
                label: texts.tabReport,
              ),
              NavigationDestination(
                icon: Badge(
                  isLabelVisible: _unread > 0,
                  label: Text('$_unread'),
                  child: const Icon(Icons.notifications_outlined),
                ),
                selectedIcon: const Icon(Icons.notifications_rounded),
                label: texts.tabMessages,
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// État de la liaison, visible sur chaque écran : hors réseau, et combien d'envois attendent.
class _Link extends StatelessWidget {
  const _Link({required this.waiting, required this.online, required this.onTap});

  final int waiting;
  final bool online;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    // La pastille est fine, mais la zone à toucher garde quarante-huit points de haut.
    return Semantics(
      button: true,
      child: InkResponse(
        onTap: onTap,
        radius: 40,
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: 48, minWidth: 48),
          child: Center(
            widthFactor: 1,
            heightFactor: 1,
            child: DecoratedBox(
              decoration: BoxDecoration(color: JanusColors.unsure, borderRadius: BorderRadius.circular(18)),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 7),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(online ? Icons.sync_rounded : Icons.cloud_off_rounded, size: 18, color: JanusColors.onUnsure),
                    const SizedBox(width: 6),
                    Text(
                      waiting > 0 ? texts.waiting(waiting) : texts.offline,
                      style: Theme.of(context).textTheme.labelMedium!.copyWith(color: JanusColors.onUnsure),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
