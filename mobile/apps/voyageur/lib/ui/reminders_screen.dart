import 'dart:async';

import 'package:janus_device/janus_device.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/reminders.dart';
import '../src/l10n/texts.dart';
import 'reading_notice.dart';
import 'scope.dart';

/// Ce qu'il faut savoir ou faire bientôt, et le choix d'être prévenu par le téléphone.
class RemindersScreen extends StatefulWidget {
  const RemindersScreen({super.key});

  @override
  State<RemindersScreen> createState() => _RemindersScreenState();
}

class _RemindersScreenState extends State<RemindersScreen> {
  bool _refused = false;

  Future<void> _notify(bool wanted) async {
    final allowed = await VoyageurScope.of(context).setNotify(wanted: wanted);
    if (mounted) {
      setState(() => _refused = !allowed);
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final traveller = VoyageurScope.of(context);
    final reminders = traveller.reminders;
    return RefreshIndicator(
      onRefresh: traveller.refresh,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
        children: [
          Semantics(header: true, child: Text(texts.remindersTitle, style: styles.displaySmall)),
          const SizedBox(height: 16),
          ReadingNotice(reading: traveller.cards),
          if (reminders.isEmpty && traveller.cards.value != null) Text(texts.remindersNone, style: styles.bodyLarge),
          for (final reminder in reminders)
            Padding(
              padding: const EdgeInsets.only(bottom: 10),
              child: _ReminderCard(reminder: reminder),
            ),
          const SizedBox(height: 18),
          Panel(
            padding: const EdgeInsetsDirectional.fromSTEB(16, 8, 8, 16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                MergeSemantics(
                  child: Row(
                    children: [
                      Expanded(child: Text(texts.notifyTitle, style: styles.titleMedium)),
                      Switch(value: traveller.notify, onChanged: (wanted) => unawaited(_notify(wanted))),
                    ],
                  ),
                ),
                Padding(
                  padding: const EdgeInsetsDirectional.only(end: 8),
                  child: Text(texts.notifyText, style: styles.bodySmall!.copyWith(color: colors.inkSoft)),
                ),
              ],
            ),
          ),
          if ((_refused && !traveller.notify) || traveller.notifyBlocked) ...[
            const SizedBox(height: 12),
            Notice(
              texts.notifyRefused,
              tone: Tone.warning,
              action: texts.openSettings,
              onAction: () => unawaited(traveller.services.phone.openSettings(PhoneSettings.notifications)),
            ),
          ],
        ],
      ),
    );
  }
}

class _ReminderCard extends StatelessWidget {
  const _ReminderCard({required this.reminder});

  final Reminder reminder;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final (ink, ground, icon) = switch (reminder) {
      CardLost() || CardStopped() => (colors.bad, colors.badGround, Icons.lock_outline_rounded),
      HolidayComes() => (colors.ok, colors.okGround, Icons.wb_sunny_outlined),
      _ => (colors.warn, colors.warnGround, Icons.event_outlined),
    };
    return MergeSemantics(
      child: Panel(
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Container(
              width: 46,
              height: 46,
              decoration: BoxDecoration(color: ground, borderRadius: BorderRadius.circular(Shape.control)),
              child: Icon(icon, color: ink),
            ),
            const SizedBox(width: 14),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(reminderTitle(texts, reminder), style: styles.titleMedium),
                  const SizedBox(height: 2),
                  Text(reminderText(texts, reminder), style: styles.bodyMedium!.copyWith(color: colors.inkSoft)),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
