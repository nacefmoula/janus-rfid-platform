import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/phone_services.dart';
import '../data/traveller.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';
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
  /// Le serveur ne dit pas si l'essai est faux ou de trop. Après deux erreurs, l'écran parle des deux.
  static const int _patience = 2;

  final Task _task = Task();
  final TextEditingController _password = TextEditingController();
  final FocusNode _passwordFocus = FocusNode();

  LossReason _reason = LossReason.lost;
  bool _refused = false;
  bool _asksPassword = false;
  bool _missing = false;
  bool _hidden = true;
  int _wrong = 0;

  @override
  void dispose() {
    _task.dispose();
    _password.dispose();
    _passwordFocus.dispose();
    super.dispose();
  }

  void _askPassword() {
    setState(() {
      _refused = false;
      _asksPassword = true;
    });
    WidgetsBinding.instance.addPostFrameCallback((_) => _passwordFocus.requestFocus());
  }

  Future<void> _block() async {
    if (_asksPassword && _password.text.isEmpty) {
      setState(() => _missing = true);
      _passwordFocus.requestFocus();
      return;
    }
    setState(() {
      _refused = false;
      _missing = false;
    });
    var blocked = false;
    await _task.run(() async {
      if (await _isPerson()) {
        await _declare();
        blocked = true;
      }
    });
    if (!mounted) {
      return;
    }
    if (blocked) {
      Navigator.of(context).pop(true);
    } else if (_task.failure case Refused(code: 'invalid_credentials')) {
      setState(() => _wrong++);
      _password.clear();
      _passwordFocus.requestFocus();
    }
  }

  /// Le téléphone, ou à défaut le serveur, reconnaît la personne.
  Future<bool> _isPerson() async {
    if (_asksPassword) {
      // Le serveur vérifie le mot de passe en ouvrant une session neuve, qui remplace celle de ce téléphone si elle s'ouvre.
      final sessions = widget.traveller.services.sessions;
      await sessions.signIn(
        login: sessions.session!.login,
        password: _password.text,
        deviceName: await widget.traveller.services.phone.name(),
      );
      return true;
    }
    final answer = await widget.traveller.presence.confirm(Texts.of(context).lossReason);
    if (mounted) {
      switch (answer) {
        case PresenceAnswer.confirmed:
          break;
        case PresenceAnswer.refused:
          setState(() => _refused = true);
        case PresenceAnswer.unavailable:
          _askPassword();
      }
    }
    return answer == PresenceAnswer.confirmed;
  }

  /// Une réponse perdue ne dit pas si la carte est bloquée : on relit la carte avant d'inquiéter la personne.
  Future<void> _declare() async {
    final Traveller(:repository, :lossRequestOf) = widget.traveller;
    try {
      await repository.declareLoss(widget.card, _reason, lossRequestOf(widget.card));
    } on Failure catch (failure) {
      if (!failure.canRetry || !await _isAlreadyLost()) {
        rethrow;
      }
    }
  }

  Future<bool> _isAlreadyLost() async {
    try {
      final now = await widget.traveller.repository.cards();
      return !now.fromPhone && now.value.cards.any((card) => card.uid == widget.card.uid && card.lost);
    } on Failure {
      return false;
    }
  }

  String _said(Texts texts, UiTexts ui, Failure? failure) => switch (failure) {
    null => texts.lossRefused,
    // Un réseau piégé n'est pas un réseau absent : la personne doit en changer.
    UntrustedServer() => failureText(ui, failure),
    _ when failure.canRetry => texts.lossUnknown,
    _ => failureText(ui, failure, {
      'invalid_credentials': _wrong <= _patience ? texts.lossPasswordWrong : ui.failureCurrentPassword,
      'organization_suspended': texts.suspended,
    }),
  };

  @override
  Widget build(BuildContext context) => AnimatedBuilder(animation: _task, builder: _content);

  Widget _content(BuildContext context, Widget? _) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final styles = Theme.of(context).textTheme;
    final failure = _task.failure;
    final phone = widget.traveller.services.environment.helpPhone;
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
          ChoiceRow<LossReason>(
            options: {LossReason.lost: texts.lossLost, LossReason.stolen: texts.lossStolen},
            chosen: _reason,
            onChosen: _task.busy ? null : (reason) => setState(() => _reason = reason),
          ),
          if (_asksPassword) ...[
            const SizedBox(height: 18),
            Text(texts.lossPassword, style: styles.bodyMedium),
            const SizedBox(height: 10),
            TextField(
              key: const Key('loss-password'),
              controller: _password,
              focusNode: _passwordFocus,
              obscureText: _hidden,
              autocorrect: false,
              enableSuggestions: false,
              enabled: !_task.busy,
              textDirection: TextDirection.ltr,
              textInputAction: TextInputAction.done,
              autofillHints: const [AutofillHints.password],
              decoration: InputDecoration(
                labelText: ui.signInPassword,
                errorText: _missing ? ui.signInPasswordMissing : null,
                suffixIcon: PasswordEye(hidden: _hidden, onChanged: (hidden) => setState(() => _hidden = hidden)),
              ),
              onSubmitted: (_) => unawaited(_block()),
            ),
          ],
          if (_refused || failure != null) ...[
            const SizedBox(height: 16),
            Notice(
              _said(texts, ui, failure),
              tone: Tone.problem,
              action: _refused ? texts.lossUsePassword : null,
              onAction: _refused ? _askPassword : null,
            ),
          ],
          if (failure != null && failure.canRetry && phone.isNotEmpty) ...[
            const SizedBox(height: 10),
            OutlinedButton.icon(
              onPressed: () => unawaited(widget.traveller.services.phone.dial(phone)),
              icon: const Icon(Icons.call_rounded),
              label: Text(texts.call(isolate(phone))),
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
