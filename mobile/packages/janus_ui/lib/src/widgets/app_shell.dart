import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../theme/janus_colors.dart';
import '../theme/janus_theme.dart';
import 'mark.dart';

/// Un onglet : son dessin au repos, son dessin choisi, son nom, et ce qui y attend.
typedef ShellTab = ({IconData icon, IconData chosen, String label, int count, String? countLabel});

/// Cadre commun aux deux applications : le nom en haut, les onglets en bas, ou sur le côté quand l'écran est couché.
///
/// Le geste « Retour » d'Android remonte d'un pas à la fois : ce qui est ouvert dans l'onglet se ferme, puis le premier onglet
/// revient, et l'application ne se quitte qu'ensuite.
class AppShell extends StatefulWidget {
  const AppShell({
    super.key,
    required this.appName,
    required this.tabs,
    required this.selected,
    required this.onSelected,
    required this.actions,
    required this.children,
    this.crowded = false,
  });

  /// Hauteur sous laquelle un téléphone est tenu couché : la place va au contenu.
  static const double lowHeight = 480;

  static bool isLow(BuildContext context) => MediaQuery.sizeOf(context).height < lowHeight;

  final String appName;
  final List<ShellTab> tabs;
  final int selected;
  final ValueChanged<int> onSelected;
  final List<Widget> actions;

  /// Un écran par onglet ; tous restent en mémoire.
  final List<Widget> children;

  /// Un message prend la place du nom : coupé, il ne dirait plus rien.
  final bool crowded;

  @override
  State<AppShell> createState() => _AppShellState();
}

class _AppShellState extends State<AppShell> {
  final List<_BackActionState> _open = [];

  void _register(_BackActionState action, {required bool enabled}) {
    final known = _open.contains(action);
    if (known == enabled) {
      return;
    }
    enabled ? _open.add(action) : _open.remove(action);
    // Appelé pendant la construction d'un onglet : le cadre se redessine juste après.
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        setState(() {});
      }
    });
  }

  void _back() {
    if (_open.lastOrNull case final last?) {
      last.widget.onBack();
    } else {
      widget.onSelected(0);
    }
  }

  @override
  Widget build(BuildContext context) {
    final colors = JanusColors.of(context);
    final low = AppShell.isLow(context);
    final content = SafeArea(
      top: false,
      bottom: low,
      child: Center(
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: low ? double.infinity : 720),
          child: IndexedStack(index: widget.selected, sizing: StackFit.expand, children: widget.children),
        ),
      ),
    );
    return PopScope(
      canPop: widget.selected == 0 && _open.isEmpty,
      onPopInvokedWithResult: (popped, _) {
        if (!popped) {
          _back();
        }
      },
      child: Scaffold(
        appBar: AppBar(
          automaticallyImplyLeading: false,
          toolbarHeight: low ? 52 : null,
          titleSpacing: Shape.page,
          title: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              const JanusMark(size: 26),
              if (!widget.crowded) ...[
                const SizedBox(width: 10),
                Flexible(child: Text(widget.appName, overflow: TextOverflow.ellipsis)),
              ],
            ],
          ),
          actions: [...widget.actions, const SizedBox(width: 6)],
        ),
        body: low
            ? Row(
                children: [
                  DecoratedBox(
                    position: DecorationPosition.foreground,
                    decoration: BoxDecoration(
                      border: BorderDirectional(end: BorderSide(color: colors.rule)),
                    ),
                    child: SafeArea(
                      top: false,
                      child: NavigationRail(
                        scrollable: true,
                        backgroundColor: colors.surface,
                        indicatorColor: colors.fill,
                        labelType: NavigationRailLabelType.all,
                        selectedIndex: widget.selected,
                        onDestinationSelected: widget.onSelected,
                        selectedLabelTextStyle: Theme.of(context).textTheme.labelSmall,
                        unselectedLabelTextStyle: Theme.of(context).textTheme.labelSmall!
                            .copyWith(color: colors.inkSoft),
                        selectedIconTheme: IconThemeData(color: colors.ink),
                        unselectedIconTheme: IconThemeData(color: colors.inkSoft),
                        destinations: [
                          for (final tab in widget.tabs)
                            NavigationRailDestination(
                              icon: _icon(tab, chosen: false),
                              selectedIcon: _icon(tab, chosen: true),
                              label: Text(tab.label),
                            ),
                        ],
                      ),
                    ),
                  ),
                  Expanded(child: content),
                ],
              )
            : content,
        bottomNavigationBar: low
            ? null
            : DecoratedBox(
                position: DecorationPosition.foreground,
                decoration: BoxDecoration(
                  border: Border(top: BorderSide(color: colors.rule)),
                ),
                child: NavigationBar(
                  selectedIndex: widget.selected,
                  onDestinationSelected: widget.onSelected,
                  destinations: [
                    for (final tab in widget.tabs)
                      NavigationDestination(
                        icon: _icon(tab, chosen: false),
                        selectedIcon: _icon(tab, chosen: true),
                        label: tab.label,
                      ),
                  ],
                ),
              ),
      ),
    );
  }

  static Widget _icon(ShellTab tab, {required bool chosen}) {
    final icon = Icon(chosen ? tab.chosen : tab.icon);
    return tab.count == 0
        ? icon
        : Badge(
            label: Text('${tab.count}', semanticsLabel: tab.countLabel),
            child: icon,
          );
  }
}

/// Quelque chose est ouvert dans un onglet : « Retour » le ferme avant de quitter l'application.
class BackAction extends StatefulWidget {
  const BackAction({super.key, required this.enabled, required this.onBack, required this.child});

  final bool enabled;
  final VoidCallback onBack;
  final Widget child;

  @override
  State<BackAction> createState() => _BackActionState();
}

class _BackActionState extends State<BackAction> {
  _AppShellState? _shell;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _shell = context.findAncestorStateOfType<_AppShellState>();
    _follow();
  }

  /// Un onglet caché garde ce qu'il a d'ouvert, mais « Retour » ne parle que de celui qu'on voit.
  void _follow() => _shell?._register(this, enabled: widget.enabled && Visibility.of(context));

  @override
  void didUpdateWidget(BackAction old) {
    super.didUpdateWidget(old);
    _follow();
  }

  @override
  void dispose() {
    _shell?._register(this, enabled: false);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}

/// Garde l'écran allumé tant qu'il sert, puis le laisse s'éteindre après un long repos.
class AwakeTimer {
  AwakeTimer(this._keep, {this.rest = const Duration(minutes: 10)});

  final Future<void> Function({required bool enabled}) _keep;
  final Duration rest;
  Timer? _timer;

  void touch() {
    if (_timer == null) {
      unawaited(_keep(enabled: true));
    }
    _timer?.cancel();
    _timer = Timer(rest, release);
  }

  void release() {
    if (_timer != null) {
      _timer!.cancel();
      _timer = null;
      unawaited(_keep(enabled: false));
    }
  }
}
