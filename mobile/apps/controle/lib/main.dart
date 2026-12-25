import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import 'data/inspection_repository.dart';
import 'ui/app.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final environment = JanusEnvironment.current();
  if (environment.problem case final problem?) {
    runApp(StartProblem(problem));
    return;
  }
  final services = await JanusServices.start(JanusApp.inspector, environment);
  final inspections = InspectionRepository(
    api: services.api,
    store: services.documents,
    clock: services.clock,
    outbox: Outbox(store: services.outbox, api: services.api, clock: services.clock),
    sessions: services.sessions,
    verifier: services.verifier,
  );
  runApp(
    ControleApp(
      services: services,
      inspections: inspections,
      reader: environment.simulation ? SimulatedCardReader() : const PhoneCardReader(),
      scanner: const CameraScanner(),
    ),
  );
}
