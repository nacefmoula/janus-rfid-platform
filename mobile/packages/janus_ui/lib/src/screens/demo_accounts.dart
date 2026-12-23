import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../widgets/panel.dart';
import 'sign_in_screen.dart';
import 'task.dart';

/// Comptes de démonstration du serveur, à essayer d'un doigt. La route n'existe que sur un serveur de développement ; ailleurs, rien
/// ne s'affiche.
class DemoAccounts extends StatefulWidget {
  const DemoAccounts({super.key, required this.api, required this.role, required this.onChosen});

  final JanusApi api;
  final String role;
  final void Function(Credentials) onChosen;

  @override
  State<DemoAccounts> createState() => _DemoAccountsState();
}

class _DemoAccountsState extends State<DemoAccounts> {
  late final Loader<List<({String name, Credentials credentials})>> _accounts = Loader(
    () async => [
      for (final account in Json.listOf(await widget.api.get('/api/session/demo-accounts'), (json) => json))
        if (account.text('role') == widget.role)
          (
            name: account.text('displayName'),
            credentials: (login: account.text('login'), password: account.text('password')),
          ),
    ],
  );

  @override
  void initState() {
    super.initState();
    unawaited(_accounts.load());
  }

  @override
  void dispose() {
    _accounts.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: _accounts,
    builder: (context, _) {
      final accounts = _accounts.value ?? const [];
      final styles = Theme.of(context).textTheme;
      if (accounts.isEmpty) {
        return const SizedBox.shrink();
      }
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 8,
        children: [
          Text(UiTexts.of(context).demoAccount, style: styles.labelMedium),
          for (final account in accounts)
            Panel(
              color: Theme.of(context).colorScheme.surfaceContainerHighest,
              onTap: () => widget.onChosen(account.credentials),
              child: Row(
                children: [
                  const Icon(Icons.science_outlined),
                  const SizedBox(width: 12),
                  Expanded(child: Text(account.name, style: styles.titleMedium)),
                ],
              ),
            ),
        ],
      );
    },
  );
}
