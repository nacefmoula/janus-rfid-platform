import 'dart:io';

/// Recopie le plan des lignes du site dans les applications : une seule source, deux dessins.
///
/// `dart run tool/generate_plan.dart` écrit le fichier ; avec `--check`, il échoue si le fichier n'est plus à jour (CI).
Future<void> main(List<String> arguments) async {
  final source = await File('../src/Janus.Web/src/app/features/sign-in/network-plan.data.ts').readAsString();
  final water = RegExp("PLAN_WATER = '([^']+)'").firstMatch(source)![1]!;
  final lines = RegExp(
    r"code: '([^']+)', mode: '([^']+)', color: '#([0-9a-fA-F]{6})',\s*path: '([^']+)',\s*stops: \[((?:\[-?\d+, ?-?\d+\](?:, ?)?)*)\]",
  ).allMatches(source).toList();
  if (lines.length != "code: '".allMatches(source).length) {
    stderr.writeln('Une ligne du plan n’a pas été reconnue.');
    exit(1);
  }
  final out = StringBuffer()
    ..writeln('// Écrit par tool/generate_plan.dart à partir du site. Ne pas modifier à la main.')
    ..writeln('// Tracés tirés d’OpenStreetMap (© OpenStreetMap contributors, ODbL).')
    ..writeln("import 'plan_line.dart';")
    ..writeln()
    ..writeln("const String planWater = '$water';")
    ..writeln()
    ..writeln('const List<PlanLine> planLines = [');
  for (final line in lines) {
    final stops = [
      for (final stop in RegExp(r'\[(-?\d+), ?(-?\d+)\]').allMatches(line[5]!)) '(${stop[1]}, ${stop[2]})',
    ];
    out
      ..writeln('  PlanLine(')
      ..writeln("    code: '${line[1]}',")
      ..writeln("    rail: ${line[2] != 'bus'},")
      ..writeln('    color: 0xFF${line[3]!.toUpperCase()},')
      ..writeln("    path: '${line[4]}',")
      ..writeln('    stops: [${stops.join(', ')}],')
      ..writeln('  ),');
  }
  out.writeln('];');
  final target = File('packages/janus_ui/lib/src/plan/plan.g.dart');
  final fresh = File('${Directory.systemTemp.createTempSync('plan').path}/plan.g.dart')..writeAsStringSync('$out');
  // Mis en forme comme le reste du code : les deux contrôles de la CI s'accordent.
  final formatted = await Process.run(Platform.resolvedExecutable, ['format', '-l', '120', fresh.path]);
  if (formatted.exitCode != 0) {
    stderr.writeln(formatted.stderr);
    exit(1);
  }
  final text = await fresh.readAsString();
  if (arguments.contains('--check')) {
    if (!target.existsSync() || await target.readAsString() != text) {
      stderr.writeln('Le plan des applications n’est plus celui du site : lancez `dart run tool/generate_plan.dart`.');
      exit(1);
    }
    return;
  }
  await target.writeAsString(text);
  stdout.writeln('${lines.length} lignes écrites.');
}
