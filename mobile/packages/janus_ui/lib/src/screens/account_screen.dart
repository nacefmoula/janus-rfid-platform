import 'dart:async';

import 'package:janus_core/janus_core.dart';
import 'package:material_ui/material_ui.dart';

import '../l10n/ui_texts.dart';
import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';
import '../widgets/notice.dart';
import '../widgets/panel.dart';
import 'failure_text.dart';
import 'password_screen.dart';
import 'task.dart';

/// Mon compte : qui je suis, mes appareils connectés, mon mot de passe et la déconnexion.
class AccountScreen extends StatefulWidget {
  const AccountScreen({
    super.key,
    required this.sessions,
    required this.localTime,
    this.leaving,
    this.notices = const [],
    this.extra = const [],
  });

  final SessionRepository sessions;

  /// Heure du réseau de transport, quel que soit le réglage du téléphone.
  final DateTime Function(DateTime instant) localTime;

  /// Ce que la personne laisse derrière elle, dit avant de partir ; null s'il n'y a rien.
  final String? Function(BuildContext context)? leaving;

  /// Messages propres à l'application, en haut de l'écran.
  final List<Widget> notices;

  /// Réglages propres à l'application.
  final List<Widget> extra;

  @override
  State<AccountScreen> createState() => _AccountScreenState();
}

class _AccountScreenState extends State<AccountScreen> {
  late final Loader<List<ConnectedDevice>> _devices = Loader(widget.sessions.devices);
  final Task _task = Task();
  String? _said;

  @override
  void initState() {
    super.initState();
    unawaited(_devices.load());
  }

  @override
  void dispose() {
    _devices.dispose();
    _task.dispose();
    super.dispose();
  }

  String _nameOf(ConnectedDevice device) => device.name ?? UiTexts.of(context).devicesWeb;

  /// Mêmes chiffres dans les deux langues, et une date qui reste entière dans une phrase arabe.
  String _seen(ConnectedDevice device) {
    final at = widget.localTime(device.lastSeenAt);
    String two(int number) => '$number'.padLeft(2, '0');
    return UiTexts.of(context).devicesSeen(
      '\u2068${two(at.day)}/${two(at.month)}/${at.year}\u2069',
      '\u2068${two(at.hour)}:${two(at.minute)}\u2069',
    );
  }

  Future<void> _disconnect(ConnectedDevice device) async {
    final done = await _task.run(() => widget.sessions.disconnect(device));
    if (mounted) {
      setState(() => _said = done ? UiTexts.of(context).devicesDisconnected(_nameOf(device)) : null);
      await _devices.load();
    }
  }

  Future<void> _changePassword() => Navigator.of(context).push(
    MaterialPageRoute<void>(
      builder: (route) => PasswordScreen(
        sessions: widget.sessions,
        onDone: () {
          Navigator.of(route).pop();
          setState(() => _said = UiTexts.of(context).passwordSaved);
          unawaited(_devices.load());
        },
      ),
    ),
  );

  /// Une seule question avant de partir. L'écran se ferme ensuite tout seul, avec la session.
  Future<void> _signOut() async {
    final texts = UiTexts.of(context);
    final warning = widget.leaving?.call(context);
    final leaves = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(texts.signOutTitle),
        content: Text([?warning, texts.signOutText].join('\n\n')),
        scrollable: true,
        actionsOverflowButtonSpacing: 4,
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(true), child: Text(texts.accountSignOut)),
          FilledButton(onPressed: () => Navigator.of(context).pop(false), child: Text(texts.signOutStay)),
        ],
      ),
    );
    if (leaves ?? false) {
      await _task.run(widget.sessions.signOut);
    }
  }

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    final session = widget.sessions.session;
    return Scaffold(
      appBar: AppBar(title: Text(texts.accountTitle)),
      body: AnimatedBuilder(
        animation: Listenable.merge([_devices, _task]),
        builder: (context, _) => ListView(
          padding: EdgeInsets.fromLTRB(Shape.page, 20, Shape.page, 28 + MediaQuery.paddingOf(context).bottom),
          children: [
            for (final notice in widget.notices) ...[notice, const SizedBox(height: 12)],
            if (session != null)
              Panel(
                child: Row(
                  children: [
                    InitialsAvatar(name: session.displayName, size: 54, ground: colors.fill, ink: colors.ink),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(session.displayName, style: styles.titleLarge),
                          const SizedBox(height: 2),
                          Text(session.login, textDirection: TextDirection.ltr, style: styles.bodySmall),
                          if (session.organizationName case final name?) Text(name, style: styles.bodySmall),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            const SizedBox(height: 12),
            PanelList(
              children: [
                ...widget.extra,
                SettingRow(
                  icon: Icons.password_rounded,
                  label: texts.accountChangePassword,
                  onTap: () => unawaited(_changePassword()),
                ),
                SettingRow(
                  icon: Icons.logout_rounded,
                  mirrored: true,
                  opens: false,
                  label: texts.accountSignOut,
                  onTap: _task.busy ? null : () => unawaited(_signOut()),
                ),
              ],
            ),
            const SizedBox(height: 28),
            Semantics(header: true, child: Text(texts.devicesTitle, style: styles.headlineSmall)),
            const SizedBox(height: 12),
            if (_said case final said? when _task.failure == null) ...[
              Notice(said, tone: Tone.good),
              const SizedBox(height: 12),
            ],
            if (_task.failure ?? _devices.failure case final failure?) ...[
              Notice(
                failureText(texts, failure),
                tone: Tone.problem,
                action: texts.retry,
                onAction: () => unawaited(_devices.load()),
              ),
              const SizedBox(height: 12),
            ],
            if (_devices.value case final devices?)
              PanelList(
                children: [
                  for (final device in devices)
                    _DeviceRow(
                      icon: device.client == 'WEB' ? Icons.language_rounded : Icons.smartphone_rounded,
                      name: _nameOf(device),
                      detail: device.current ? texts.devicesThis : _seen(device),
                      onDisconnect: device.current || _task.busy ? null : () => unawaited(_disconnect(device)),
                      current: device.current,
                    ),
                ],
              )
            else if (_devices.busy)
              Text(texts.loading, style: styles.bodyMedium),
          ],
        ),
      ),
    );
  }
}

/// Un appareil connecté. Quand le texte est grand, son bouton passe dessous.
class _DeviceRow extends StatelessWidget {
  const _DeviceRow({
    required this.icon,
    required this.name,
    required this.detail,
    required this.onDisconnect,
    required this.current,
  });

  final IconData icon;
  final String name;
  final String detail;
  final VoidCallback? onDisconnect;
  final bool current;

  @override
  Widget build(BuildContext context) {
    final texts = UiTexts.of(context);
    final styles = Theme.of(context).textTheme;
    final large = largeText(context);
    final button = Semantics(
      label: texts.devicesDisconnectName(name),
      button: true,
      excludeSemantics: true,
      onTap: onDisconnect,
      child: TextButton(onPressed: onDisconnect, child: Text(texts.devicesDisconnect)),
    );
    return Padding(
      padding: const EdgeInsetsDirectional.fromSTEB(16, 12, 10, 12),
      child: Row(
        crossAxisAlignment: large ? CrossAxisAlignment.start : CrossAxisAlignment.center,
        children: [
          Icon(icon, color: JanusColors.of(context).inkSoft),
          const SizedBox(width: 14),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(name, style: styles.titleMedium),
                Text(detail, style: styles.bodySmall),
                if (large && !current) button,
              ],
            ),
          ),
          if (!large && !current) button,
        ],
      ),
    );
  }
}

/// Une ligne de réglage, assez haute pour le doigt.
class SettingRow extends StatelessWidget {
  const SettingRow({
    super.key,
    required this.icon,
    required this.label,
    this.value,
    this.onTap,
    this.opens = true,
    this.mirrored = false,
  });

  /// Le dessin suit le sens de lecture.
  final bool mirrored;

  /// La ligne mène à un autre écran, et le montre par une flèche.
  final bool opens;
  final IconData icon;
  final String label;
  final String? value;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final styles = Theme.of(context).textTheme;
    return InkWell(
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 16),
        child: Row(
          children: [
            Transform.flip(
              flipX: mirrored && Directionality.of(context) == TextDirection.rtl,
              child: Icon(icon, color: colors.inkSoft),
            ),
            const SizedBox(width: 14),
            Expanded(child: Text(label, style: styles.titleMedium)),
            if (value case final value?) Text(value, style: styles.bodySmall),
            if (onTap != null && opens) Icon(Icons.chevron_right_rounded, color: colors.inkSoft),
          ],
        ),
      ),
    );
  }
}

/// Un réglage à deux positions.
class SwitchRow extends StatelessWidget {
  const SwitchRow({super.key, required this.icon, required this.label, required this.value, required this.onChanged});

  final IconData icon;
  final String label;
  final bool value;
  final ValueChanged<bool> onChanged;

  @override
  Widget build(BuildContext context) => MergeSemantics(
    child: InkWell(
      onTap: () => onChanged(!value),
      child: Padding(
        padding: const EdgeInsetsDirectional.fromSTEB(16, 6, 12, 6),
        child: Row(
          children: [
            Icon(icon, color: JanusColors.of(context).inkSoft),
            const SizedBox(width: 14),
            Expanded(child: Text(label, style: Theme.of(context).textTheme.titleMedium)),
            Switch(value: value, onChanged: onChanged),
          ],
        ),
      ),
    ),
  );
}

/// Initiales de la personne, dans un disque.
class InitialsAvatar extends StatelessWidget {
  const InitialsAvatar({super.key, required this.name, this.size = 40, this.ground, this.ink});

  final String name;
  final double size;
  final Color? ground;
  final Color? ink;

  static String initialsOf(String name) {
    final words = name.trim().split(RegExp(r'[\s.\-_]+')).where((word) => word.isNotEmpty).toList();
    final letters = [if (words.isNotEmpty) words.first, if (words.length > 1) words.last];
    return letters.map((word) => String.fromCharCode(word.runes.first).toUpperCase()).join();
  }

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    return ExcludeSemantics(
      child: DecoratedBox(
        decoration: BoxDecoration(
          color: ground,
          shape: BoxShape.circle,
          border: ground == null ? Border.all(color: colors.onBar.withValues(alpha: 0.8), width: 1.6) : null,
        ),
        child: SizedBox.square(
          dimension: size,
          child: Center(
            child: MediaQuery.withNoTextScaling(
              child: Text(
                initialsOf(name),
                style: Theme.of(context).textTheme.labelLarge!
                    .copyWith(color: ink ?? colors.onBar, fontSize: size * 0.36),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
