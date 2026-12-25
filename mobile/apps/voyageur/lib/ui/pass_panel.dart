import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/pass.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';
import 'pass_screen.dart';
import 'scope.dart';

/// Titre numérique sur l'écran d'accueil : ce qu'il est, et ce qu'on peut en faire maintenant.
class PassPanel extends StatefulWidget {
  const PassPanel({super.key, required this.pass});

  final DigitalPass pass;

  @override
  State<PassPanel> createState() => _PassPanelState();
}

class _PassPanelState extends State<PassPanel> {
  final Task _task = Task();

  @override
  void dispose() {
    _task.dispose();
    super.dispose();
  }

  /// Prendre un titre à un autre téléphone le coupe là-bas : la personne le confirme.
  Future<void> _take() async {
    final texts = Texts.of(context);
    final traveller = VoyageurScope.of(context);
    final sure = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(texts.passTakeTitle),
        content: Text(texts.passTakeText),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(false), child: Text(texts.cancel)),
          FilledButton(onPressed: () => Navigator.of(context).pop(true), child: Text(texts.passTake)),
        ],
      ),
    );
    if (sure ?? false) {
      await _task.run(() => traveller.takePass(widget.pass));
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final traveller = VoyageurScope.of(context);
    final dates = Dates(texts.localeName);
    final pass = widget.pass;
    final today = traveller.today;
    final started = !(pass.firstDay > today);
    return AnimatedBuilder(
      animation: _task,
      builder: (context, _) => Panel(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(texts.passTitle, style: styles.bodySmall),
                Text(pass.nameIn(texts.localeName), style: styles.headlineSmall),
                Text(
                  started ? texts.until(dates.short(pass.lastDay)) : texts.from(dates.short(pass.firstDay)),
                  style: styles.bodyMedium,
                ),
              ],
            ),
            if (_task.failure case final Refused failure when failure.code == 'too_many_phones')
              Notice(texts.passTooMany, tone: Tone.problem)
            else if (_task.failure case final failure?)
              Notice(failureText(UiTexts.of(context), failure), tone: Tone.problem),
            if (pass.blocked)
              Notice(texts.passBlocked, tone: Tone.problem)
            else if (pass.isElsewhere) ...[
              Notice(texts.passElsewhere, tone: Tone.warning),
              BusyButton(label: texts.passTake, busy: _task.busy, onPressed: () => unawaited(_take())),
            ] else if (started)
              FilledButton.icon(
                onPressed: () => unawaited(PassScreen.open(context, pass)),
                icon: const Icon(Icons.qr_code_2_rounded),
                label: Text(texts.passShow),
              ),
          ],
        ),
      ),
    );
  }
}
