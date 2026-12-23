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
    this.beforeSignOut,
    this.extra = const [],
  });

  final SessionRepository sessions;

  /// Heure du réseau de transport, quel que soit le réglage du téléphone.
  final DateTime Function(DateTime instant) localTime;

  /// Dernière question avant de partir ; rend faux pour rester.
  final Future<bool> Function(BuildContext context)? beforeSignOut;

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

  Future<void> _signOut() async {
    if (await widget.beforeSignOut?.call(context) ?? true) {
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
                    Padding(
                      padding: const EdgeInsetsDirectional.fromSTEB(16, 12, 10, 12),
                      child: Row(
                        children: [
                          Icon(
                            device.client == 'WEB' ? Icons.language_rounded : Icons.smartphone_rounded,
                            color: colors.inkSoft,
                          ),
                          const SizedBox(width: 14),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(_nameOf(device), style: styles.titleMedium),
                                Text(device.current ? texts.devicesThis : _seen(device), style: styles.bodySmall),
                              ],
                            ),
                          ),
                          if (!device.current)
                            Semantics(
                              label: texts.devicesDisconnectName(_nameOf(device)),
                              button: true,
                              excludeSemantics: true,
                              onTap: _task.busy ? null : () => unawaited(_disconnect(device)),
                              child: TextButton(
                                onPressed: _task.busy ? null : () => unawaited(_disconnect(device)),
                                child: Text(texts.devicesDisconnect),
                              ),
                            ),
                        ],
                      ),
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

/// Une ligne de réglage, assez haute pour le doigt.
class SettingRow extends StatelessWidget {
  const SettingRow({super.key, required this.icon, required this.label, this.value, this.onTap});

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
            Icon(icon, color: colors.inkSoft),
            const SizedBox(width: 14),
            Expanded(child: Text(label, style: styles.titleMedium)),
            if (value case final value?) Text(value, style: styles.bodySmall),
            if (onTap != null) Icon(Icons.chevron_right_rounded, color: colors.inkSoft),
          ],
        ),
      ),
    );
  }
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
