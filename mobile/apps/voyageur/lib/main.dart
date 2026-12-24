import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import 'data/phone_services.dart';
import 'data/traveller_repository.dart';
import 'ui/app.dart';
import 'ui/scope.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final environment = JanusEnvironment.current();
  if (environment.problem case final problem?) {
    runApp(StartProblem(problem));
    return;
  }
  final services = await JanusServices.start(JanusApp.traveller, environment);
  runApp(
    VoyageurApp(
      traveller: Traveller(
        repository: TravellerRepository(
          api: services.api,
          store: services.documents,
          clock: services.clock,
          owner: () => services.sessions.session?.login,
        ),
        services: services,
        scanner: const CameraAccessScanner(),
        presence: PhonePresence(),
        notifier: PhoneNotifier(),
      ),
    ),
  );
}
