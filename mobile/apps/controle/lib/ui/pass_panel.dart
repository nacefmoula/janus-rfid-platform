import 'dart:async';
import 'dart:typed_data';

import 'package:intl/intl.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';
import 'duty.dart';
import 'scope.dart';
import 'verdict_view.dart';

/// À qui est le titre : son visage d'abord, puis son prénom et son âge. C'est la photo qui dit si le titre est prêté.
class PassPanel extends StatelessWidget {
  const PassPanel({super.key, required this.inspection, required this.duty});

  final Inspection inspection;
  final Duty duty;

  @override
  Widget build(BuildContext context) {
    final texts = Texts.of(context);
    final styles = Theme.of(context).textTheme;
    final colors = JanusColors.of(context);
    final holder = inspection.holder;
    final rows = <(String, String)>[
      if (holder != null) ...[
        (texts.passBirthYear, '${holder.birthYear}'),
        (texts.detailEnd, DateFormat.yMMMMEEEEd(texts.localeName).format(holder.lastDay.forDisplay)),
      ],
      if (inspection.late || holder == null)
        (texts.passPlace, texts.checkTime(tunisTime(inspection.at), duty.stopName(inspection.place))),
    ];
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 12,
      children: [
        if (inspection.seenAt case final at?) Notice(texts.passSeen(tunisTime(at)), tone: Tone.warning),
        if (holder?.shared ?? false) Notice(texts.passShared, tone: Tone.warning),
        Panel(
          padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (holder != null)
                Row(
                  spacing: 16,
                  children: [
                    if (inspection.answer != null && holder.hasPhoto)
                      _Photo(key: ValueKey(inspection.requestId), inspection: inspection)
                    else
                      const _Frame(child: Icon(Icons.person_rounded, size: 48)),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 4,
                        children: [
                          Text(holder.name, style: styles.headlineSmall),
                          Text(holder.paper ? texts.passPaper : texts.passPhone, style: styles.bodyMedium),
                          if (inspection.answer == null)
                            Text(texts.passNoPhoto, style: styles.bodySmall!.copyWith(color: colors.inkSoft)),
                        ],
                      ),
                    ),
                  ],
                ),
              for (final (index, (label, value)) in rows.indexed) ...[
                if (index > 0 || holder != null) Divider(color: colors.rule),
                DetailRow(label: label, value: value),
              ],
            ],
          ),
        ),
      ],
    );
  }
}

/// Photo demandée au serveur pour ce contrôle. Elle reste en mémoire le temps de l'écran, et n'est jamais écrite.
class _Photo extends StatefulWidget {
  const _Photo({super.key, required this.inspection});

  final Inspection inspection;

  @override
  State<_Photo> createState() => _PhotoState();
}

class _PhotoState extends State<_Photo> {
  Uint8List? _bytes;
  bool _missing = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_bytes == null) {
      unawaited(_read());
    }
  }

  Future<void> _read() async {
    try {
      final bytes = await ControleScope.of(context).inspections.photoOf(widget.inspection);
      if (mounted) {
        setState(() => _bytes = bytes);
      }
    } on Failure {
      if (mounted) {
        setState(() => _missing = true);
      }
    }
  }

  @override
  Widget build(BuildContext context) => _Frame(
    child: switch (_bytes) {
      final bytes? => Image.memory(
        bytes,
        fit: BoxFit.cover,
        width: _Frame.width,
        height: _Frame.height,
        semanticLabel: Texts.of(context).passPhoto,
        errorBuilder: (_, _, _) => const Icon(Icons.person_off_rounded, size: 48),
      ),
      null when _missing => const Icon(Icons.person_off_rounded, size: 48),
      null => const SizedBox.square(dimension: 28, child: CircularProgressIndicator()),
    },
  );
}

class _Frame extends StatelessWidget {
  const _Frame({required this.child});

  static const double width = 120;
  static const double height = 160;

  final Widget child;

  @override
  Widget build(BuildContext context) => Container(
    width: width,
    height: height,
    alignment: Alignment.center,
    clipBehavior: Clip.antiAlias,
    decoration: BoxDecoration(color: JanusColors.of(context).rule, borderRadius: BorderRadius.circular(Shape.control)),
    child: child,
  );
}
