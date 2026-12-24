import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';
import '../widgets/busy_button.dart';
import '../widgets/mark.dart';
import 'password_screen.dart';
import 'sign_in_screen.dart';

/// Verrouillage du téléphone, exigé par une application qui montre des données de la société.
typedef PhoneLock = ({Future<bool> Function() isSet, Future<void> Function() openSettings});

/// Première porte de l'application : reprise, connexion, mot de passe à choisir, puis seulement les écrans.
class SessionGate extends StatefulWidget {
  const SessionGate({
    super.key,
    required this.appName,
    required this.start,
    required this.sessions,
    required this.deviceName,
    required this.forgotten,
    required this.home,
    this.refusals = const {},
    this.lock,
    this.signInTrailing,
    this.signInExtra,
  });

  final String appName;

  /// Relit ce que le téléphone garde. Un échec est montré, avec un bouton pour recommencer.
  final Future<void> Function() start;
  final SessionRepository sessions;
  final Future<String> Function() deviceName;

  /// Que faire quand on a oublié son mot de passe.
  final String forgotten;
  final Map<String, String> refusals;
  final Widget Function(BuildContext context, Session session) home;

  /// Si présent, rien ne s'ouvre tant que le téléphone n'a pas de verrouillage.
  final PhoneLock? lock;

  /// Réglage montré en haut de l'écran de connexion, comme la langue.
  final Widget? signInTrailing;
  final Widget Function(BuildContext context, void Function(Credentials) fill)? signInExtra;

  @override
  State<SessionGate> createState() => _SessionGateState();
}

class _SessionGateState extends State<SessionGate> with WidgetsBindingObserver {
  /// Mot de passe qui vient d'être saisi, en mémoire seulement, jusqu'à ce que les écrans s'ouvrent.
  String _typed = '';
  bool _failed = false;
  bool _locked = true;
  late final StreamSubscription<SessionState> _changes;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _changes = widget.sessions.changes.listen(_follow);
    unawaited(_start());
    unawaited(_checkLock());
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    unawaited(_changes.cancel());
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      unawaited(_checkLock());
      unawaited(widget.sessions.resume());
    }
  }

  Future<void> _start() async {
    setState(() => _failed = false);
    try {
      await widget.start();
    } on PhoneFailure {
      // Le coffre d'Android peut être occupé juste après l'allumage. Rien n'est perdu : on recommence.
      if (mounted) {
        setState(() => _failed = true);
      }
    }
  }

  Future<void> _checkLock() async {
    final locked = await widget.lock?.isSet() ?? true;
    if (mounted && locked != _locked) {
      setState(() => _locked = locked);
      if (!locked) {
        _closeAll();
      }
    }
  }

  void _follow(SessionState state) {
    if (state is SignedOut && mounted) {
      _closeAll();
    }
    if (mounted) {
      setState(() {});
    }
  }

  /// Une feuille ou un écran ouvert appartient à la personne qui vient de partir.
  void _closeAll() => Navigator.of(context).popUntil((route) => route.isFirst);

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    if (!_locked) {
      return _Closed(
        icon: Icons.lock_open_rounded,
        title: texts.lockTitle,
        text: texts.lockText,
        action: texts.lockOpen,
        onAction: () => unawaited(widget.lock!.openSettings()),
      );
    }
    return switch (widget.sessions.state) {
      SessionLoading() when _failed => _Closed(
        icon: Icons.sync_problem_rounded,
        title: texts.startProblem,
        action: texts.retry,
        onAction: () => unawaited(_start()),
      ),
      SessionLoading() => ColoredBox(
        color: JanusColors.of(context).bar,
        child: const Center(child: JanusMark(size: 72)),
      ),
      SignedOut() => SignInScreen(
        key: const ValueKey('sign-in'),
        appName: widget.appName,
        sessions: widget.sessions,
        deviceName: widget.deviceName,
        forgotten: widget.forgotten,
        refusals: widget.refusals,
        trailing: widget.signInTrailing,
        onPassword: (password) => _typed = password,
        extra: widget.signInExtra,
      ),
      SignedIn(:final session) when session.mustChangePassword => PasswordScreen(
        sessions: widget.sessions,
        provisional: true,
        current: _typed,
      ),
      // Une autre personne repart d'écrans neufs : rien de la précédente ne reste affiché.
      SignedIn(:final session) => _home(context, session),
    };
  }

  Widget _home(BuildContext context, Session session) {
    _typed = '';
    return KeyedSubtree(key: ValueKey(session.login), child: widget.home(context, session));
  }
}

/// L'application ne peut pas s'ouvrir : pourquoi, et la seule chose à faire.
class _Closed extends StatelessWidget {
  const _Closed({required this.icon, required this.title, this.text, required this.action, required this.onAction});

  final IconData icon;
  final String title;
  final String? text;
  final String action;
  final VoidCallback onAction;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    return Scaffold(
      backgroundColor: colors.surface,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(Shape.page + 6),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Icon(icon, size: 52, color: colors.ink),
                  const SizedBox(height: 20),
                  Semantics(header: true, child: Text(title, style: styles.headlineLarge)),
                  if (text case final text?) ...[const SizedBox(height: 10), Text(text, style: styles.bodyLarge)],
                  const SizedBox(height: 26),
                  BusyButton(label: action, onPressed: onAction),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
