import 'dart:async';

import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';
import '../widgets/busy_button.dart';
import '../widgets/notice.dart';
import 'failure_text.dart';
import 'sign_in_screen.dart';
import 'task.dart';

/// Longueur minimale d'un mot de passe (ADR-011).
const int passwordMinLength = 15;

/// Choix de son mot de passe. Au premier accès, c'est la seule chose possible.
class PasswordScreen extends StatefulWidget {
  const PasswordScreen({super.key, required this.sessions, this.provisional = false, this.current = '', this.onDone});

  final SessionRepository sessions;

  /// Le mot de passe actuel a été donné par quelqu'un d'autre : il doit être remplacé.
  final bool provisional;

  /// Mot de passe actuel, s'il vient d'être saisi à la connexion.
  final String current;
  final VoidCallback? onDone;

  @override
  State<PasswordScreen> createState() => _PasswordScreenState();
}

class _PasswordScreenState extends State<PasswordScreen> {
  final Task _task = Task();
  late final TextEditingController _current = TextEditingController(text: widget.current);
  final TextEditingController _next = TextEditingController();
  final TextEditingController _again = TextEditingController();
  bool _hidden = true;
  bool _tried = false;

  @override
  void dispose() {
    _task.dispose();
    _current.dispose();
    _next.dispose();
    _again.dispose();
    super.dispose();
  }

  // Un caractère est un point de code, comme pour le serveur : un emoji ne compte pas double.
  int get _length => _next.text.runes.length;

  Future<void> _save() async {
    setState(() => _tried = true);
    if (_current.text.isEmpty || _length < passwordMinLength || _again.text != _next.text) {
      return;
    }
    FocusScope.of(context).unfocus();
    if (await _task.run(() => widget.sessions.changePassword(current: _current.text, next: _next.text))) {
      TextInput.finishAutofillContext();
      widget.onDone?.call();
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    InputDecoration box(String label, String? error) => InputDecoration(
      labelText: label,
      counterText: '',
      errorText: error,
      suffixIcon: PasswordEye(hidden: _hidden, onChanged: (hidden) => setState(() => _hidden = hidden)),
    );
    Widget field(
      String key,
      TextEditingController controller,
      InputDecoration decoration,
      String hint, {
      bool last = false,
    }) => Padding(
      padding: const EdgeInsets.only(bottom: 14),
      child: TextField(
        key: Key(key),
        controller: controller,
        obscureText: _hidden,
        enabled: !_task.busy,
        autocorrect: false,
        enableSuggestions: false,
        maxLength: 256,
        autofillHints: [hint],
        textInputAction: last ? TextInputAction.done : TextInputAction.next,
        decoration: decoration,
        onChanged: (_) => setState(() {}),
        onSubmitted: last ? (_) => unawaited(_save()) : null,
      ),
    );
    return Scaffold(
      appBar: AppBar(
        title: Text(texts.passwordTitle),
        automaticallyImplyLeading: !widget.provisional,
        actions: [
          if (widget.provisional)
            TextButton(
              onPressed: () => unawaited(widget.sessions.signOut()),
              style: TextButton.styleFrom(foregroundColor: colors.onBar),
              child: Text(texts.accountSignOut),
            ),
        ],
      ),
      backgroundColor: colors.surface,
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
          child: AnimatedBuilder(
            animation: _task,
            builder: (context, _) => AutofillGroup(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (_task.failure case final failure?) ...[
                    Notice(
                      failure is NoConnection
                          ? texts.passwordUnknown
                          : failureText(texts, failure, {
                              'password_too_short': texts.passwordTooShort(passwordMinLength),
                            }),
                      tone: Tone.problem,
                    ),
                    const SizedBox(height: 16),
                  ] else if (widget.provisional) ...[
                    Notice(texts.passwordProvisional, tone: Tone.warning),
                    const SizedBox(height: 16),
                  ],
                  if (widget.current.isEmpty)
                    field(
                      'current',
                      _current,
                      box(texts.passwordCurrent, _tried && _current.text.isEmpty ? texts.passwordCurrentMissing : null),
                      AutofillHints.password,
                    ),
                  Text(texts.passwordAdvice, style: styles.bodyMedium!.copyWith(color: colors.inkSoft)),
                  const SizedBox(height: 14),
                  field(
                    'next',
                    _next,
                    box(
                      texts.passwordNew,
                      _tried && _length < passwordMinLength ? texts.passwordTooShort(passwordMinLength) : null,
                    ),
                    AutofillHints.newPassword,
                  ),
                  _Gauge(length: _length),
                  const SizedBox(height: 14),
                  field(
                    'again',
                    _again,
                    box(texts.passwordRepeat, _tried && _again.text != _next.text ? texts.passwordDifferent : null),
                    AutofillHints.newPassword,
                    last: true,
                  ),
                  const SizedBox(height: 8),
                  BusyButton(
                    label: texts.passwordSave,
                    busyLabel: texts.passwordSaving,
                    busy: _task.busy,
                    onPressed: _save,
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Longueur atteinte : la seule chose qui rend une phrase solide.
class _Gauge extends StatelessWidget {
  const _Gauge({required this.length});

  final int length;

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final enough = length >= passwordMinLength;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ExcludeSemantics(
          child: ClipRRect(
            borderRadius: BorderRadius.circular(4),
            child: LinearProgressIndicator(
              value: (length / passwordMinLength).clamp(0, 1),
              minHeight: 7,
              color: enough ? colors.ok : colors.warn,
              backgroundColor: colors.fill,
            ),
          ),
        ),
        const SizedBox(height: 6),
        Text(
          texts.passwordLength(length, passwordMinLength),
          style: Theme.of(context).textTheme.bodySmall!.copyWith(color: enough ? colors.ok : colors.inkSoft),
        ),
      ],
    );
  }
}
