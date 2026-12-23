import 'package:material_ui/material_ui.dart';

import '../theme/janus_theme.dart';
import '../widgets/notice.dart';

/// Une application mal construite le dit, au lieu de montrer un écran vide.
class StartProblem extends StatelessWidget {
  const StartProblem(this.problem, {super.key});

  final String problem;

  @override
  Widget build(BuildContext context) => MaterialApp(
    debugShowCheckedModeBanner: false,
    theme: janusTheme(Brightness.light),
    home: Scaffold(
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(Shape.page),
          child: Center(child: Notice(problem, tone: Tone.problem)),
        ),
      ),
    ),
  );
}
