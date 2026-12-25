import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/reminders.dart';
import '../data/traveller.dart';
import '../src/l10n/texts.dart';
import 'card_picture.dart';
import 'dates.dart';
import 'loss_sheet.dart';
import 'pass_panel.dart';
import 'reading_notice.dart';
import 'scope.dart';

/// La carte du voyageur : ce qui lui reste, ses abonnements, et le bouton qui la bloque s'il la perd.
class MyCardScreen extends StatefulWidget {
  const MyCardScreen({super.key, required this.onReminders});

  final VoidCallback onReminders;

  @override
  State<MyCardScreen> createState() => _MyCardScreenState();
}

class _MyCardScreenState extends State<MyCardScreen> {
  /// Carte que la personne vient de bloquer.
  String? _blocked;

  Future<void> _declareLoss(TravelCard card) async {
    final traveller = VoyageurScope.of(context);
    final done = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => LossSheet(traveller: traveller, card: card),
    );
    if (done ?? false) {
      setState(() => _blocked = card.uid);
    }
    // Même après un échec : la réponse a pu se perdre, et la carte être bloquée.
    await traveller.cards.load();
  }

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final traveller = VoyageurScope.of(context);
    final mine = traveller.cards.value?.value;
    final card = mine?.current;
    final today = traveller.today;
    // Ce que la carte montre déjà juste au-dessus ne se répète pas ici.
    final others = traveller.reminders.where((reminder) => reminder is FareEnds || reminder is CardEnds).length;
    return RefreshIndicator(
      onRefresh: traveller.refresh,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(Shape.page, 22, Shape.page, 28),
        children: [
          Semantics(
            header: true,
            child: Text(
              mine?.firstName == null ? texts.helloAnyone : texts.hello(isolate(mine!.firstName!)),
              style: styles.displaySmall,
            ),
          ),
          const SizedBox(height: 16),
          ReadingNotice(reading: traveller.cards),
          for (final pass in traveller.currentPasses) ...[
            PassPanel(key: ValueKey(pass.id), pass: pass),
            const SizedBox(height: 14),
          ],
          if (mine != null && card == null && traveller.currentPasses.isEmpty)
            Notice(texts.cardNone, tone: Tone.warning),
          if (mine != null && card != null) ...[
            Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: CardPicture(card: card),
              ),
            ),
            const SizedBox(height: 14),
            _Situation(card: card, today: today, justBlocked: card.uid == _blocked),
            if (others > 0) ...[
              const SizedBox(height: 10),
              Panel(
                onTap: widget.onReminders,
                padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
                child: Row(
                  children: [
                    const Icon(Icons.notifications_active_outlined),
                    const SizedBox(width: 12),
                    Expanded(child: Text(texts.remindersWaiting(others), style: styles.titleMedium)),
                    const Icon(Icons.chevron_right_rounded),
                  ],
                ),
              ),
            ],
            if (card.contracts.isNotEmpty) ...[
              const SizedBox(height: 26),
              Semantics(header: true, child: Text(texts.contracts, style: styles.headlineSmall)),
              const SizedBox(height: 12),
              PanelList(
                children: [
                  for (final contract in card.contracts)
                    _ContractRow(contract: contract, today: today, network: traveller.network.value?.value),
                ],
              ),
            ],
            if (!card.lost) ...[
              const SizedBox(height: 26),
              _LossButton(label: texts.lossOpen, onPressed: () => unawaited(_declareLoss(card))),
            ],
            if (mine.others.isNotEmpty) ...[
              const SizedBox(height: 30),
              Semantics(header: true, child: Text(texts.otherCards, style: styles.headlineSmall)),
              const SizedBox(height: 12),
              PanelList(
                children: [
                  for (final other in mine.others)
                    Padding(
                      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 13),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(texts.cardEnd(isolate(other.end)), style: styles.titleMedium),
                          Text(
                            other.lost
                                ? texts.stateLost
                                : other.usable
                                ? texts.stateUsable
                                : texts.stateStopped,
                            style: styles.bodySmall,
                          ),
                        ],
                      ),
                    ),
                ],
              ),
            ],
          ],
        ],
      ),
    );
  }
}

/// Ce que la carte permet aujourd'hui, en une phrase.
class _Situation extends StatelessWidget {
  const _Situation({required this.card, required this.today, required this.justBlocked});

  final TravelCard card;
  final Day today;
  final bool justBlocked;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final dates = Dates(texts.localeName);
    if (card.lost && justBlocked && card.replacedBy == null) {
      return Notice('${texts.lossDone} ${texts.cardLostText}', tone: Tone.good);
    }
    if (card.lost) {
      return Notice(
        '${texts.cardLostTitle}. ${card.replacedBy == null ? texts.cardLostText : texts.cardReplaced}',
        tone: Tone.problem,
      );
    }
    if (!card.usable) {
      return Notice('${texts.cardStoppedTitle}. ${texts.cardStoppedText}', tone: Tone.problem);
    }
    final best = card.best(today);
    if (best == null) {
      final next = card.lastInRow(today) ?? card.nextAfterGap(today);
      return Notice(
        '${texts.contractNoneTitle}. '
        '${next == null ? texts.contractNoneText : texts.contractLater(dates.short(next.firstDay))}',
        tone: Tone.warning,
      );
    }
    final left = best.lastDay.since(today) + 1;
    final details = Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(texts.daysLeft(left), style: styles.headlineSmall),
        const SizedBox(height: 4),
        Text(best.nameIn(texts.localeName), style: styles.bodyMedium),
        Text(texts.until(dates.short(best.lastDay)), style: styles.bodyMedium),
      ],
    );
    return MergeSemantics(
      child: Panel(
        child: largeText(context)
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: 12,
                children: [
                  DaysRing(left: left),
                  details,
                ],
              )
            : Row(
                spacing: 18,
                children: [
                  DaysRing(left: left),
                  Expanded(child: details),
                ],
              ),
      ),
    );
  }
}

class _ContractRow extends StatelessWidget {
  const _ContractRow({required this.contract, required this.today, required this.network});

  final Contract contract;
  final Day today;
  final TravelNetwork? network;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final dates = Dates(texts.localeName);
    final past = contract.lastDay < today;
    return MergeSemantics(
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 13),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              contract.nameIn(texts.localeName),
              style: styles.titleMedium!.copyWith(color: past ? colors.inkSoft : colors.ink),
            ),
            const SizedBox(height: 2),
            Text(
              contract.firstDay > today
                  ? texts.from(dates.short(contract.firstDay))
                  : past
                  ? texts.ended(dates.short(contract.lastDay))
                  : texts.untilShort(dates.short(contract.lastDay)),
              style: styles.bodySmall,
            ),
            const SizedBox(height: 8),
            if (contract.wholeNetwork)
              Text(texts.wholeNetwork, style: styles.bodySmall)
            else
              Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  for (final line in contract.lines)
                    LineBadge(code: line, color: lineColor(network?.lineOf(line)?.color ?? '')),
                ],
              ),
          ],
        ),
      ),
    );
  }
}

class _LossButton extends StatelessWidget {
  const _LossButton({required this.label, required this.onPressed});

  final String label;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    return SizedBox(
      width: double.infinity,
      child: FilledButton(
        onPressed: onPressed,
        style: FilledButton.styleFrom(backgroundColor: colors.badGround, foregroundColor: colors.bad),
        child: Text(label),
      ),
    );
  }
}
