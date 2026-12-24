import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';

/// Consignes du responsable, la plus récente d'abord. Ce qui vient d'arriver est marqué.
class MessagesScreen extends StatelessWidget {
  const MessagesScreen({super.key, required this.messages, required this.readUntil});

  final Loader<Dated<List<FieldMessage>>> messages;

  /// Dernier message déjà vu lors de l'ouverture de l'écran.
  final int readUntil;

  /// « Aujourd'hui à 08:40, Rania Sassi ». Aujourd'hui est la journée de service de la lecture, pas celle du téléphone.
  static String _signature(Texts texts, FieldMessage message, DateTime now) {
    final at = tunisTime(message.at);
    return serviceDayOf(message.at) == serviceDayOf(now)
        ? texts.messageToday(at, message.author)
        : texts.messageBy(at, at, message.author);
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: messages,
    builder: (context, _) {
      final texts = Texts.of(context);
      final ui = UiTexts.of(context);
      final colors = JanusColors.of(context);
      final styles = Theme.of(context).textTheme;
      final dated = messages.value;
      return RefreshIndicator(
        onRefresh: messages.load,
        child: ListView(
          padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
          children: [
            Semantics(header: true, child: Text(texts.tabMessages, style: styles.displaySmall)),
            const SizedBox(height: 16),
            if (messages.failure case final failure?) ...[
              Notice(
                failureText(ui, failure),
                tone: Tone.problem,
                action: ui.retry,
                onAction: () => unawaited(messages.load()),
              ),
              const SizedBox(height: 14),
            ] else if (dated != null && dated.fromPhone) ...[
              Notice(texts.dataAt(tunisTime(dated.at), tunisTime(dated.at)), tone: Tone.warning),
              const SizedBox(height: 14),
            ],
            if (dated == null && messages.busy)
              Text(ui.loading, style: styles.bodyMedium)
            else if (dated != null && dated.value.isEmpty)
              Text(texts.messagesNone, style: styles.bodyMedium),
            for (final message in dated?.value ?? const <FieldMessage>[])
              Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Panel(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      if (message.id > readUntil)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 6),
                          child: Text(texts.messagesNew, style: styles.labelMedium!.copyWith(color: colors.link)),
                        ),
                      Text(message.text, style: styles.bodyLarge),
                      const SizedBox(height: 8),
                      Text(_signature(texts, message, dated!.at), style: styles.bodySmall),
                    ],
                  ),
                ),
              ),
          ],
        ),
      );
    },
  );
}
