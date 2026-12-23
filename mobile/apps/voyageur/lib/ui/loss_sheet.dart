import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/phone_services.dart';
import '../data/traveller.dart';
import '../src/l10n/texts.dart';
import 'scope.dart';

/// Blocage de sa carte. C'est définitif : la feuille le dit, le téléphone vérifie que c'est la bonne personne, puis le serveur décide.
class LossSheet extends StatefulWidget {
  const LossSheet({super.key, required this.traveller, required this.card});

  final Traveller traveller;
  final TravelCard card;

  @override
  State<LossSheet> createState() => _LossSheetState();
}

class _LossSheetState extends State<LossSheet> {
  final Task _task = Task();
  final TextEditingController _password = TextEditingController();

  /// Le même identifiant d'un essai à l'autre : une réponse perdue ne fait pas deux déclarations.
  final String _requestId = newRequestId();
  LossReason _reason = LossReason.lost;
  bool _refused = false;
  bool _asksPassword = false;
  bool _hidden = true;

  @override
  void dispose() {
    _task.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _block() async {
    final texts = Texts.of(context);
    setState(() => _refused = false);
    if (!_asksPassword) {
      switch (await widget.traveller.presence.confirm(texts.lossReason)) {
        case PresenceAnswer.confirmed:
          break;
        case PresenceAnswer.refused:
          if (mounted) {
            setState(() => _refused = true);
          }
          return;
        case PresenceAnswer.unavailable:
          if (mounted) {
            setState(() => _asksPassword = true);
          }
          return;
      }
    } else if (_password.text.isEmpty) {
      return;
    }
    final done = await _task.run(() async {
      if (_asksPassword) {
        // Le serveur vérifie le mot de passe en ouvrant une session neuve, qui remplace celle de ce téléphone.
        final sessions = widget.traveller.services.sessions;
        await sessions.signIn(
          login: sessions.session!.login,
          password: _password.text,
          deviceName: await widget.traveller.services.phone.name(),
        );
      }
      await widget.traveller.repository.declareLoss(widget.card, _reason, _requestId);
    });
    if (done && mounted) {
      Navigator.of(context).pop(true);
    }
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(animation: _task, builder: _content);

  Widget _content(BuildContext context, Widget? _) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final failure = _task.failure;
    return SingleChildScrollView(
      padding: EdgeInsets.fromLTRB(Shape.page, 0, Shape.page, 20 + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Semantics(header: true, child: Text(texts.lossTitle, style: styles.headlineMedium)),
          const SizedBox(height: 8),
          Text(texts.lossText, style: styles.bodyLarge),
          const SizedBox(height: 18),
          Text(texts.lossWhy, style: styles.titleSmall),
          const SizedBox(height: 8),
          SegmentedButton<LossReason>(
            showSelectedIcon: false,
            segments: [
              ButtonSegment(value: LossReason.lost, label: Text(texts.lossLost)),
              ButtonSegment(value: LossReason.stolen, label: Text(texts.lossStolen)),
            ],
            selected: {_reason},
            onSelectionChanged: _task.busy ? null : (chosen) => setState(() => _reason = chosen.single),
            style: SegmentedButton.styleFrom(
              minimumSize: const Size(0, 52),
              textStyle: styles.labelLarge,
              selectedBackgroundColor: colors.action,
              selectedForegroundColor: colors.onAction,
              side: BorderSide(color: colors.inkSoft),
            ),
          ),
          if (_asksPassword) ...[
            const SizedBox(height: 18),
            Text(texts.lossPassword, style: styles.bodyMedium),
            const SizedBox(height: 10),
            TextField(
              key: const Key('loss-password'),
              controller: _password,
              obscureText: _hidden,
              autocorrect: false,
              enableSuggestions: false,
              enabled: !_task.busy,
              autofillHints: const [AutofillHints.password],
              decoration: InputDecoration(
                labelText: ui.signInPassword,
                suffixIcon: PasswordEye(hidden: _hidden, onChanged: (hidden) => setState(() => _hidden = hidden)),
              ),
            ),
          ],
          if (_refused || failure != null) ...[
            const SizedBox(height: 16),
            Notice(
              failure == null
                  ? texts.lossRefused
                  : failure.canRetry
                  ? texts.lossOffline
                  : failureText(ui, failure),
              tone: Tone.problem,
            ),
          ],
          const SizedBox(height: 20),
          BusyButton(
            label: texts.lossConfirm,
            busyLabel: texts.lossBusy,
            busy: _task.busy,
            icon: Icons.lock_outline_rounded,
            onPressed: () => unawaited(_block()),
            style: FilledButton.styleFrom(backgroundColor: JanusColors.no, foregroundColor: Colors.white),
          ),
          const SizedBox(height: 4),
          TextButton(onPressed: _task.busy ? null : () => Navigator.of(context).pop(false), child: Text(texts.cancel)),
        ],
      ),
    );
  }
}
