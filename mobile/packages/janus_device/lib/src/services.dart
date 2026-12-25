import 'package:janus_core/janus_core.dart';
import 'package:sqflite/sqflite.dart' show databaseFactory;

import 'environment.dart';
import 'phone.dart';
import 'sealed_store.dart';
import 'server_client.dart';
import 'uptime.dart';

/// Pièces communes aux deux applications, assemblées une fois au démarrage.
class JanusServices {
  JanusServices({
    required this.environment,
    required this.phone,
    required this.clock,
    required this.api,
    required this.documents,
    required this.outbox,
    required this.sessions,
    required this.key,
    this.verifier = const PhoneVerifier(),
  });

  /// Assemble les vraies pièces : coffre matériel, mémoire scellée et serveur.
  static Future<JanusServices> start(JanusApp app, JanusEnvironment environment) async {
    const phone = Phone();
    final clock = ServerClock(uptime: uptime, boot: await phone.boot());
    final key = HardwareDeviceKey();
    final store = await SealedStore.open(vault: const HardwareVault(), factory: databaseFactory);
    final api = JanusApi(
      server: environment.server,
      client: newServerClient(authority: environment.authority),
      signer: ProofSigner(key, clock),
      clock: clock,
    );
    await phone.protectScreen(enabled: !environment.screenshots);
    return JanusServices(
      environment: environment,
      phone: phone,
      clock: clock,
      api: api,
      documents: store,
      outbox: store,
      sessions: SessionRepository(app: app, api: api, store: store, key: key, clock: clock),
      key: key,
    );
  }

  final JanusEnvironment environment;
  final Phone phone;
  final ServerClock clock;
  final JanusApi api;
  final DocumentStore documents;
  final OutboxStore outbox;
  final SessionRepository sessions;

  /// Clé du téléphone : elle signe aussi le code d'un titre numérique.
  final DeviceKey key;
  final SignatureVerifier verifier;
}
