import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../src/l10n/texts.dart';
import 'dates.dart';

/// État d'une lecture au-dessus de son contenu : en cours, en échec, ou gardée du téléphone avec sa date.
class ReadingNotice<T> extends StatelessWidget {
  const ReadingNotice({super.key, required this.reading});

  final Loader<Dated<T>> reading;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final ui = UiTexts.of(context);
    final dates = Dates(texts.localeName);
    final value = reading.value;
    final Widget child;
    if (reading.failure case final failure?) {
      child = Notice(
        failureText(ui, failure),
        tone: Tone.problem,
        action: ui.retry,
        onAction: () => unawaited(reading.load()),
      );
    } else if (value == null) {
      child = Text(ui.loading, style: Theme.of(context).textTheme.bodyMedium);
    } else if (value.failure case final UntrustedServer failure) {
      child = Notice(failureText(ui, failure), tone: Tone.problem);
    } else if (value.fromPhone && !reading.busy) {
      child = Notice(texts.dataAt(dates.short(dates.dayOf(value.at)), dates.time(value.at)), tone: Tone.warning);
    } else {
      return const SizedBox.shrink();
    }
    return Padding(padding: const EdgeInsets.only(bottom: 14), child: child);
  }
}
