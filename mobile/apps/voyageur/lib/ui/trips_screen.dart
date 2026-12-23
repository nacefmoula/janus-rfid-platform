import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/traveller.dart';
import '../src/l10n/texts.dart';
import 'dates.dart';
import 'reading_notice.dart';
import 'scope.dart';

/// Les trajets reçus, jour par jour, le plus récent d'abord.
class TripsScreen extends StatelessWidget {
  const TripsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final dates = Dates(texts.localeName);
    final traveller = VoyageurScope.of(context);
    final reading = traveller.trips.value;
    final network = traveller.network.value?.value;
    final today = traveller.cards.value?.value.today;
    final days = <Day, List<Trip>>{};
    for (final trip in reading?.value ?? const <Trip>[]) {
      days.putIfAbsent(trip.day, () => []).add(trip);
    }
    return RefreshIndicator(
      onRefresh: traveller.refresh,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
        children: [
          Semantics(header: true, child: Text(texts.tripsTitle, style: styles.displaySmall)),
          const SizedBox(height: 10),
          ReadingNotice(reading: traveller.trips),
          if (reading != null && !reading.fromPhone)
            Text(texts.tripsAsOf(dates.time(reading.at)), style: styles.bodyMedium!.copyWith(color: colors.inkSoft)),
          if (reading != null && days.isEmpty) ...[const SizedBox(height: 14), Notice(texts.tripsNone)],
          for (final MapEntry(key: day, value: trips) in days.entries) ...[
            const SizedBox(height: 22),
            Semantics(
              header: true,
              child: Text(day == today ? texts.today : _capitalize(dates.long(day)), style: styles.titleLarge),
            ),
            const SizedBox(height: 10),
            PanelList(
              children: [
                for (final trip in trips)
                  MergeSemantics(
                    child: Padding(
                      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                      child: Row(
                        children: [
                          Text(dates.time(trip.at), style: styles.bodyMedium!.copyWith(color: colors.inkSoft)),
                          const SizedBox(width: 14),
                          LineBadge(code: trip.line, color: lineColor(network?.lineOf(trip.line)?.color ?? '')),
                          const SizedBox(width: 14),
                          Expanded(
                            child: Text(
                              network?.lineOf(trip.line)?.stopName(trip.stop) ?? trip.stop,
                              style: styles.titleMedium,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
              ],
            ),
          ],
        ],
      ),
    );
  }

  static String _capitalize(String text) => text.isEmpty ? text : text[0].toUpperCase() + text.substring(1);
}
