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
    try {
      _readUntil = int.tryParse(await _scope.services.documents.read(_read) ?? '') ?? 0;
    } on PhoneFailure {
      // Tous les messages paraîtront nouveaux : rien de grave.
    }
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
      unawaited(_keepRead());
      unawaited(_messages.load());
    }
  }

  Future<void> _keepRead() async {
    try {
      await _scope.services.documents.write(_read, '$_readUntil');
    } on PhoneFailure {
      // Les messages resteront marqués comme nouveaux.
    }
  }

  Future<void> _openAccount() => Navigator.of(context).push(
    MaterialPageRoute<void>(
      builder: (_) => AnimatedBuilder(
        animation: _scope.duty,
        builder: (context, _) => AccountScreen(
          sessions: _scope.services.sessions,
          localTime: tunisTime,
          leaving: (context) => switch (_scope.duty.waiting) {
            0 => null,
            final waiting => Texts.of(context).signOutWaiting(waiting),
          },
          extra: [
            SwitchRow(
              icon: Icons.volume_up_outlined,
              label: Texts.of(context).sound,
              value: _scope.duty.sound,
              onChanged: (enabled) => unawaited(_scope.duty.setSound(enabled: enabled)),
            ),
          ],
        ),
      ),
    ),
  );

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    return AnimatedBuilder(
      animation: _scope.duty,
      builder: (context, _) {
        final duty = _scope.duty;
        final linked = duty.online && duty.overdue == 0;
        return AppShell(
          appName: texts.appName,
          crowded: !linked,
          selected: _tab,
          onSelected: _select,
          actions: [
            if (!linked) _Link(waiting: duty.overdue, online: duty.online, onTap: () => _select(1)),
            IconButton(
              tooltip: texts.account,
              onPressed: () => unawaited(_openAccount()),
              icon: InitialsAvatar(name: widget.session.displayName, size: 36),
            ),
          ],
          tabs: [
            (
              icon: Icons.contactless_outlined,
              chosen: Icons.contactless_rounded,
              label: texts.tabCheck,
              count: 0,
              countLabel: null,
            ),
            (
              icon: Icons.receipt_long_outlined,
              chosen: Icons.receipt_long_rounded,
              label: texts.tabDay,
              count: 0,
              countLabel: null,
            ),
            (
              icon: Icons.warning_amber_outlined,
              chosen: Icons.warning_rounded,
              label: texts.tabReport,
              count: 0,
              countLabel: null,
            ),
            (
              icon: Icons.notifications_outlined,
              chosen: Icons.notifications_rounded,
              label: texts.tabMessages,
              count: _unread,
              countLabel: texts.messagesCount(_unread),
            ),
          ],
          children: [
            TickerMode(
              enabled: _tab == 0,
              child: duty.line == null ? DutyScreen(duty: duty) : CheckScreen(active: _tab == 0),
            ),
            DayScreen(active: _tab == 1),
            const IncidentScreen(),
            MessagesScreen(messages: _messages, readUntil: _shownUntil),
          ],
        );
      },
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
                      online
                          ? texts.waiting(waiting)
                          : waiting > 0
                          ? texts.offlineWaiting(waiting)
                          : texts.offline,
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
