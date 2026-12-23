import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';
import '../widgets/mark.dart';
import 'password_screen.dart';
import 'sign_in_screen.dart';

/// Première porte de l'application : reprise, connexion, mot de passe à choisir, puis seulement les écrans.
class SessionGate extends StatefulWidget {
  const SessionGate({
    super.key,
    required this.appName,
    required this.sessions,
    required this.deviceName,
    required this.home,
    this.signInExtra,
  });

  final String appName;
  final SessionRepository sessions;
  final Future<String> Function() deviceName;
  final Widget Function(BuildContext context, Session session) home;
  final Widget Function(BuildContext context, void Function(Credentials) fill)? signInExtra;

  @override
  State<SessionGate> createState() => _SessionGateState();
}

class _SessionGateState extends State<SessionGate> {
  /// Mot de passe qui vient d'être saisi, en mémoire seulement, jusqu'à ce que les écrans s'ouvrent.
  String _typed = '';

  @override
  Widget build(BuildContext context) => StreamBuilder<SessionState>(
    stream: widget.sessions.changes,
    initialData: widget.sessions.state,
    builder: (context, snapshot) => switch (snapshot.data!) {
      SessionLoading() => ColoredBox(
        color: JanusColors.of(context).bar,
        child: const Center(child: JanusMark(size: 72)),
      ),
      SignedOut() => SignInScreen(
        key: const ValueKey('sign-in'),
        appName: widget.appName,
        sessions: widget.sessions,
        deviceName: widget.deviceName,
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
    },
  );

  Widget _home(BuildContext context, Session session) {
    _typed = '';
    return KeyedSubtree(key: ValueKey(session.login), child: widget.home(context, session));
  }
}
