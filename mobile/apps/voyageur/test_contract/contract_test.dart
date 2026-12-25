import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/io_client.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_voyageur/data/reminders.dart';
import 'package:janus_voyageur/data/traveller.dart';
import 'package:janus_voyageur/data/traveller_repository.dart';

/// Contrat entre l'application et la vraie API, avec ses données de démonstration.
///
/// `JANUS_CONTRACT_SERVER=http://127.0.0.1:5080 flutter test test_contract`. Le dernier test bloque la carte du voyageur de
/// démonstration : il faut une base neuve pour recommencer.
void main() {
  final address = Uri.parse(Platform.environment['JANUS_CONTRACT_SERVER'] ?? 'http://127.0.0.1:5080');
  final password = Platform.environment['JANUS_CONTRACT_PASSWORD'] ?? 'demo-grand-tunis-2026';
  late JanusApi api;
  late SessionRepository sessions;
  late TravellerRepository traveller;

  setUpAll(() => HttpOverrides.global = null);
  setUp(() async {
    final clock = ServerClock();
    final key = SoftwareKey();
    final store = MemoryDocuments();
    api = JanusApi(server: address, client: IOClient(HttpClient()), signer: ProofSigner(key, clock), clock: clock);
    sessions = SessionRepository(app: JanusApp.traveller, api: api, store: store, key: key, clock: clock);
    traveller = TravellerRepository(api: api, store: store, clock: clock, owner: () => sessions.session?.login);
    await sessions.signIn(login: 'voyageur.demo', password: password, deviceName: 'Contrat');
  });
  tearDown(() async {
    await sessions.dispose();
    await api.close();
  });

  test('la session dure trente jours, et l’application du contrôleur reste fermée', () async {
    expect(sessions.session!.expiresAt.difference(DateTime.now().toUtc()).inHours, inInclusiveRange(718, 720));
    await expectLater(
      api.get('/api/inspection/network'),
      throwsA(isA<Refused>().having((r) => r.status, 'statut', 403)),
    );
    await expectLater(
      api.get('/api/organizations/DEMO-TRANSIT/terminals'),
      throwsA(isA<Refused>().having((r) => r.status, 'statut', 403)),
    );
  });

  test('cartes, trajets, réseau et rappels se lisent en entier', () async {
    final cards = (await traveller.cards()).value;
    final card = cards.current!;
    expect((card.family, card.contracts.isEmpty), (FareFamily.university, false));
    expect(card.best(cards.today), isNotNull);
    final network = (await traveller.network()).value;
    expect(network.lines.length, greaterThan(3));
    expect({for (final line in network.lines) line.mode}, {'METRO', 'TRAIN', 'BUS'});
    // L'arabe vient du serveur, pour les arrêts, l'abonnement, le tarif et le jour férié.
    expect(network.lineOf('4')!.stops.first.nameIn('ar'), 'ساحة برشلونة');
    expect(card.best(cards.today)!.nameIn('ar'), isNot(card.best(cards.today)!.productName));
    expect(card.fareIn('ar'), 'جامعي');
    expect(network.holiday!.nameIn('ar'), isNot(network.holiday!.name));
    for (final trip in (await traveller.trips()).value) {
      expect(network.lineOf(trip.line), isNotNull);
    }
    expect(remindersOf(cards, network, cards.today), isA<List<Reminder>>());
    // La personne de démonstration voyage avec une carte : elle n'a rien acheté en ligne.
    expect((await traveller.passes()).value, isEmpty);
  });

  test('une carte d’une autre personne ne se bloque pas ; la sienne, une fois pour toutes', () async {
    final card = (await traveller.cards()).value.current!;
    final other = TravelCard(uid: '04AAAAAAAAAAAA', state: 'USABLE', family: FareFamily.civil, contracts: const []);
    await expectLater(
      traveller.declareLoss(other, LossReason.lost, newRequestId()),
      throwsA(isA<Refused>().having((r) => r.code, 'code', 'card_not_found')),
    );
    if (!card.usable) {
      return;
    }
    final request = newRequestId();
    await traveller.declareLoss(card, LossReason.stolen, request);
    // La réponse s'est perdue : le téléphone recommence avec le même identifiant.
    await traveller.declareLoss(card, LossReason.stolen, request);
    final after = (await traveller.cards()).value;
    expect(after.cards.firstWhere((item) => item.uid == card.uid).state, 'STOLEN');
    expect(remindersOf(after, null, after.today).first, isA<CardLost>());
  });
}
