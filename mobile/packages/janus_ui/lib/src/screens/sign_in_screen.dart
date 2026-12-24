import 'dart:async';

import 'package:flutter/services.dart';
import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../plan/network_plan.dart';
import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';
import '../widgets/busy_button.dart';
import '../widgets/mark.dart';
import '../widgets/notice.dart';
import 'failure_text.dart';
import 'task.dart';

/// Identifiants proposés à l'écran de connexion : premier accès remis au guichet, ou compte de démonstration.
typedef Credentials = ({String login, String password});

/// Connexion. Les champs sont les arrêts d'une ligne ; la rame avance de l'un à l'autre, puis roule pendant la vérification.
class SignInScreen extends StatefulWidget {
  const SignInScreen({
    super.key,
    required this.appName,
    required this.sessions,
    required this.deviceName,
    required this.forgotten,
    this.refusals = const {},
    this.trailing,
    this.onPassword,
    this.extra,
  });

  final String appName;
  final SessionRepository sessions;
  final Future<String> Function() deviceName;

  /// Que faire quand on a oublié son mot de passe.
  final String forgotten;

  /// Refus du serveur dits dans les mots de l'application, à la place des mots communs.
  final Map<String, String> refusals;

  /// Réglage en haut de l'écran, en face du nom de l'application.
  final Widget? trailing;

  /// Reçoit le mot de passe envoyé : s'il est provisoire, l'écran suivant ne le redemande pas.
  final ValueChanged<String>? onPassword;

  /// Aide propre à l'application, sous le formulaire ; elle peut remplir les champs.
  final Widget Function(BuildContext context, void Function(Credentials) fill)? extra;

  @override
  State<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends State<SignInScreen> with TickerProviderStateMixin {
  final Task _task = Task();
  late final TextEditingController _login;
  final TextEditingController _password = TextEditingController();
  final TextEditingController _code = TextEditingController();
  final FocusNode _loginFocus = FocusNode();
  final FocusNode _passwordFocus = FocusNode();
  final FocusNode _codeFocus = FocusNode();
  late final AnimationController _draw = AnimationController(vsync: this, duration: const Duration(milliseconds: 1400));
  late final AnimationController _ride = AnimationController(vsync: this, duration: const Duration(milliseconds: 2600));
  bool _asksCode = false;
  bool _hidden = true;
  bool _tried = false;
  bool _forgotten = false;

  @override
  void initState() {
    super.initState();
    _login = TextEditingController(
      text: switch (widget.sessions.state) {
        SignedOut(:final lastLogin) => lastLogin ?? '',
        _ => '',
      },
    );
    for (final focus in [_loginFocus, _passwordFocus, _codeFocus]) {
      focus.addListener(_moved);
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    // Moins d'animations, si la personne l'a demandé à son téléphone.
    if (MediaQuery.disableAnimationsOf(context)) {
      _draw.value = 1;
    } else if (!_draw.isAnimating && _draw.value == 0) {
      unawaited(_draw.forward());
    }
  }

  @override
  void dispose() {
    for (final item in [_loginFocus, _passwordFocus, _codeFocus]) {
      item.dispose();
    }
    _login.dispose();
    _password.dispose();
    _code.dispose();
    _draw.dispose();
    _ride.dispose();
    _task.dispose();
    super.dispose();
  }

  void _moved() => setState(() {});

  /// Arrêt où se trouve la rame.
  int get _stop => _codeFocus.hasFocus
      ? 2
      : _passwordFocus.hasFocus
      ? 1
      : _loginFocus.hasFocus
      ? 0
      : _password.text.isNotEmpty
      ? (_asksCode ? 2 : 1)
      : 0;

  void _fill(Credentials credentials) {
    setState(() {
      _login.text = credentials.login;
      _password.text = credentials.password;
      _asksCode = false;
    });
    unawaited(_submit());
  }

  Future<void> _submit() async {
    setState(() => _tried = true);
    if (_login.text.trim().isEmpty) {
      _loginFocus.requestFocus();
      return;
    }
    if (_password.text.isEmpty) {
      _passwordFocus.requestFocus();
      return;
    }
    if (_asksCode && _codeDigits.length != 6) {
      _codeFocus.requestFocus();
      return;
    }
    FocusScope.of(context).unfocus();
    if (!MediaQuery.disableAnimationsOf(context)) {
      unawaited(_ride.repeat());
    }
    final password = _password.text;
    widget.onPassword?.call(password);
    final opened = await _task.run(
      () async => widget.sessions.signIn(
        login: _login.text,
        password: password,
        code: _asksCode ? _codeDigits : null,
        deviceName: await widget.deviceName(),
      ),
    );
    if (!mounted) {
      return;
    }
    _ride.reset();
    if (opened) {
      TextInput.finishAutofillContext();
      return;
    }
    if (_task.failure case Refused(code: 'second_factor_code_required')) {
      _task.clear();
      setState(() {
        _asksCode = true;
        _tried = false;
      });
      _codeFocus.requestFocus();
    } else if (_task.failure case Refused(code: 'invalid_second_factor_code')) {
      _code.clear();
      _codeFocus.requestFocus();
    }
  }

  String get _codeDigits => _code.text.replaceAll(RegExp('[^0-9]'), '');

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final left = switch (widget.sessions.state) {
      SignedOut() && final state => state,
      _ => const SignedOut(),
    };
    // Lu ici, et non sous le Scaffold : il retire la hauteur du clavier à ce qu'il contient.
    final media = MediaQuery.of(context);
    final keyboard = media.viewInsets.bottom > 0;
    final room = media.size.height - media.viewInsets.bottom;
    // Un écran couché, ou un petit écran avec son clavier : la place va aux champs.
    final low = room < 430;
    final planHeight = switch ((low, keyboard)) {
      (true, true) => media.padding.top,
      (true, false) => media.padding.top + 66,
      (false, true) => media.padding.top + 96,
      _ => (room * 0.4).clamp(170.0, 380.0),
    };
    return AnnotatedRegion<SystemUiOverlayStyle>(
      value: SystemUiOverlayStyle.light,
      child: Scaffold(
        backgroundColor: colors.surface,
        body: Builder(
          builder: (context) {
            return Column(
              children: [
                AnimatedContainer(
                  duration: const Duration(milliseconds: 260),
                  curve: Curves.easeOutCubic,
                  height: planHeight,
                  color: colors.bar,
                  child: Stack(
                    fit: StackFit.expand,
                    children: [
                      AnimatedBuilder(
                        animation: Listenable.merge([_draw, _ride]),
                        builder: (context, _) => NetworkPlan(
                          label: texts.planLabel,
                          colors: JanusColors.dark,
                          drawn: Curves.easeOutCubic.transform(_draw.value),
                          focus: _ride.isAnimating ? '4' : null,
                          train: _ride.isAnimating ? Curves.easeInOut.transform(_ride.value) : null,
                        ),
                      ),
                      PositionedDirectional(
                        start: Shape.page,
                        end: Shape.page,
                        top: media.padding.top + (low ? 9 : 14),
                        child: Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          spacing: 8,
                          children: [
                            Flexible(
                              child: DecoratedBox(
                                decoration: BoxDecoration(color: colors.bar, borderRadius: BorderRadius.circular(24)),
                                child: Padding(
                                  padding: const EdgeInsetsDirectional.fromSTEB(12, 9, 18, 9),
                                  child: Row(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      const JanusMark(size: 27),
                                      const SizedBox(width: 9),
                                      Flexible(
                                        child: FittedBox(
                                          fit: BoxFit.scaleDown,
                                          child: Text(
                                            widget.appName,
                                            style: styles.titleLarge!.copyWith(color: colors.onBar),
                                          ),
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              ),
                            ),
                            ?widget.trailing,
                          ],
                        ),
                      ),
                      if (!keyboard && !low) const PlanCredit(),
                    ],
                  ),
                ),
                Expanded(
                  child: SingleChildScrollView(
                    keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
                    padding: EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28 + MediaQuery.paddingOf(context).bottom),
                    child: Center(
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 460),
                        child: AnimatedBuilder(
                          animation: _task,
                          builder: (context, _) => Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Semantics(header: true, child: Text(texts.signInTitle, style: styles.displaySmall)),
                              const SizedBox(height: 16),
                              if (_task.failure case final failure?) ...[
                                Notice(failureText(texts, failure, widget.refusals), tone: Tone.problem),
                                const SizedBox(height: 16),
                              ] else if (left.ended) ...[
                                Notice(
                                  left.givenAgain ? texts.accessGivenAgain : texts.sessionEnded,
                                  tone: Tone.warning,
                                ),
                                const SizedBox(height: 16),
                              ],
                              if (left.incomplete) ...[
                                Notice(texts.eraseIncomplete, tone: Tone.problem),
                                const SizedBox(height: 16),
                              ],
                              AutofillGroup(child: _line(texts, colors)),
                              const SizedBox(height: 20),
                              BusyButton(
                                label: texts.signInEnter,
                                busyLabel: texts.signInChecking,
                                busy: _task.busy,
                                onPressed: _submit,
                              ),
                              const SizedBox(height: 6),
                              Align(
                                alignment: AlignmentDirectional.centerStart,
                                child: TextButton(
                                  onPressed: () => setState(() => _forgotten = !_forgotten),
                                  child: Text(texts.signInForgotten),
                                ),
                              ),
                              if (_forgotten) Notice(widget.forgotten),
                              if (widget.extra case final extra?) ...[
                                const SizedBox(height: 18),
                                extra(context, _fill),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ],
            );
          },
        ),
      ),
    );
  }

  Widget _line(UiTexts texts, JanusColors colors) {
    final fields = [
      TextField(
        key: const Key('login'),
        controller: _login,
        focusNode: _loginFocus,
        enabled: !_task.busy,
        autocorrect: false,
        enableSuggestions: false,
        textDirection: TextDirection.ltr,
        textInputAction: TextInputAction.next,
        keyboardType: TextInputType.visiblePassword,
        autofillHints: const [AutofillHints.username],
        maxLength: 64,
        decoration: InputDecoration(
          labelText: texts.signInLogin,
          counterText: '',
          errorText: _tried && _login.text.trim().isEmpty ? texts.signInLoginMissing : null,
        ),
        onChanged: (_) => _moved(),
      ),
      TextField(
        key: const Key('password'),
        controller: _password,
        focusNode: _passwordFocus,
        enabled: !_task.busy,
        obscureText: _hidden,
        autocorrect: false,
        enableSuggestions: false,
        textDirection: TextDirection.ltr,
        textInputAction: _asksCode ? TextInputAction.next : TextInputAction.done,
        autofillHints: const [AutofillHints.password],
        maxLength: 256,
        decoration: InputDecoration(
          labelText: texts.signInPassword,
          counterText: '',
          errorText: _tried && _password.text.isEmpty ? texts.signInPasswordMissing : null,
          suffixIcon: PasswordEye(hidden: _hidden, onChanged: (hidden) => setState(() => _hidden = hidden)),
        ),
        onChanged: (_) => _moved(),
        onSubmitted: _asksCode ? null : (_) => unawaited(_submit()),
      ),
      if (_asksCode)
        TextField(
          key: const Key('code'),
          controller: _code,
          focusNode: _codeFocus,
          enabled: !_task.busy,
          textDirection: TextDirection.ltr,
          keyboardType: TextInputType.number,
          textInputAction: TextInputAction.done,
          autofillHints: const [AutofillHints.oneTimeCode],
          maxLength: 7,
          decoration: InputDecoration(
            labelText: texts.signInCode,
            counterText: '',
            errorText: _tried && _codeDigits.length != 6 ? texts.signInCodeMissing : null,
          ),
          onChanged: (_) => _moved(),
          onSubmitted: (_) => unawaited(_submit()),
        ),
    ];
    return _StopLine(stop: _stop, colors: colors, children: fields);
  }
}

/// Montre ou cache un mot de passe.
class PasswordEye extends StatelessWidget {
  const PasswordEye({super.key, required this.hidden, required this.onChanged});

  final bool hidden;
  final ValueChanged<bool> onChanged;

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    return IconButton(
      tooltip: hidden ? texts.showPassword : texts.hidePassword,
      icon: Icon(hidden ? Icons.visibility_outlined : Icons.visibility_off_outlined),
      onPressed: () => onChanged(!hidden),
    );
  }
}

/// Champs posés le long d'une ligne, chacun à son arrêt, avec la rame à celui qu'on remplit.
class _StopLine extends StatelessWidget {
  const _StopLine({required this.stop, required this.colors, required this.children});

  static const double _rail = 26;
  static const double _middle = 29;

  final int stop;
  final JanusColors colors;
  final List<Widget> children;

  @override
  Widget build(BuildContext context) => Column(
    children: [
      for (final (index, child) in children.indexed)
        IntrinsicHeight(
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              SizedBox(
                width: _rail + 10,
                child: ExcludeSemantics(
                  child: CustomPaint(
                    painter: _RailPainter(
                      colors: colors,
                      first: index == 0,
                      last: index == children.length - 1,
                      here: index == stop,
                      passed: index < stop,
                      middle: _middle,
                    ),
                  ),
                ),
              ),
              Expanded(
                child: Padding(
                  padding: EdgeInsets.only(bottom: index == children.length - 1 ? 0 : 14),
                  child: child,
                ),
              ),
            ],
          ),
        ),
    ],
  );
}

class _RailPainter extends CustomPainter {
  const _RailPainter({
    required this.colors,
    required this.first,
    required this.last,
    required this.here,
    required this.passed,
    required this.middle,
  });

  final JanusColors colors;
  final bool first;
  final bool last;
  final bool here;
  final bool passed;
  final double middle;

  @override
  void paint(Canvas canvas, Size size) {
    const line = Color(0xFF0F7B3C);
    const x = 13.0;
    Paint rail(bool done) => Paint()
      ..color = done ? line : colors.rule
      ..strokeWidth = 5
      ..strokeCap = StrokeCap.butt;
    if (!first) {
      canvas.drawLine(Offset(x, 0), Offset(x, middle), rail(here || passed));
    }
    if (!last) {
      canvas.drawLine(Offset(x, middle), Offset(x, size.height), rail(passed));
    }
    final center = Offset(x, middle);
    if (here) {
      final train = RRect.fromRectAndRadius(
        Rect.fromCenter(center: center, width: 18, height: 30),
        const Radius.circular(8),
      );
      canvas
        ..drawRRect(train.inflate(3), Paint()..color = colors.surface)
        ..drawRRect(train, Paint()..color = line)
        ..drawRRect(
          RRect.fromRectAndRadius(
            Rect.fromCenter(center: center.translate(0, -7), width: 11, height: 7),
            const Radius.circular(2.5),
          ),
          Paint()..color = Colors.white,
        )
        ..drawCircle(center.translate(0, 8), 2.4, Paint()..color = Colors.white);
    } else {
      canvas
        ..drawCircle(center, 9, Paint()..color = passed ? line : colors.inkSoft)
        ..drawCircle(center, 5.5, Paint()..color = colors.surface);
    }
  }

  @override
  bool shouldRepaint(_RailPainter old) =>
      old.here != here || old.passed != passed || old.colors != colors || old.last != last;
}
