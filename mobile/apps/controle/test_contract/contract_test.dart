import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/io_client.dart';
import 'package:janus_controle/data/inspection.dart';
import 'package:janus_controle/data/inspection_repository.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';

/// Contrat entre l'application et la vraie API, avec ses données de démonstration.
///
/// `JANUS_CONTRACT_SERVER=http://127.0.0.1:5080 flutter test test_contract`. Ce dossier est à part : `flutter test` seul ne demande
/// aucun serveur.
void main() {
  final address = Platform.environment['JANUS_CONTRACT_SERVER'] ?? 'http://127.0.0.1:5080';
  final password = Platform.environment['JANUS_CONTRACT_PASSWORD'] ?? 'demo-grand-tunis-2026';
  late _Phone phone;

  setUpAll(() async {
    HttpOverrides.global = null;
    // La démonstration ne bloque aucune carte : le contrat a besoin d'une.
    final admin = Platform.environment['JANUS_CONTRACT_ADMIN'] ?? 'dev-admin-token-change-me';
    final phone = _Phone(Uri.parse(address));
    await phone.sessions.signIn(login: 'sami.ouni', password: password, deviceName: 'Préparation');
    final cards = await phone.inspections.demoCards();
    if (!cards.any((card) => card.situation == 'BLOCKED')) {
      final uid = cards.lastWhere((card) => card.situation == 'RUNNING').cardUid;
      final answer = await http.put(
        Uri.parse(address).resolve('/api/cards/$uid'),
        headers: {'authorization': 'Bearer $admin', 'content-type': 'application/json'},
        body: '{"status":"Revoked","reason":"Contrat des applications"}',
      );
      expect(answer.statusCode, 200, reason: answer.body);
    }
    await phone.sessions.signOut();
    await phone.close();
  });
  setUp(() async {
    phone = _Phone(Uri.parse(address));
    await phone.inspections.open();
  });
  tearDown(() => phone.close());

  Future<void> signIn() => phone.sessions.signIn(login: 'sami.ouni', password: password, deviceName: 'Contrat');

  test('la connexion, les appareils, la reprise et la déconnexion', () async {
    await expectLater(
      phone.sessions.signIn(login: 'sami.ouni', password: 'faux', deviceName: 'Contrat'),
      throwsA(isA<Refused>().having((r) => r.code, 'code', 'invalid_credentials')),
    );
    await expectLater(
      phone.sessions.signIn(login: 'nizar.baccar', password: password, deviceName: 'Contrat'),
      throwsA(isA<Refused>().having((r) => r.code, 'code', 'wrong_application')),
    );
    await signIn();
    expect(phone.sessions.session!.displayName, 'Sami Ouni');
    expect(phone.sessions.session!.expiresAt.difference(phone.clock.now()).inMinutes, inInclusiveRange(598, 600));
    await phone.sessions.refresh();
    final devices = await phone.sessions.devices();
    expect(devices.singleWhere((device) => device.current).name, 'Contrat');
    await expectLater(
      phone.sessions.changePassword(current: 'faux', next: 'le dernier métro quitte la gare'),
      throwsA(isA<Refused>().having((r) => r.code, 'code', 'invalid_current_password')),
    );
    final token = phone.api.token;
    await phone.sessions.signOut();
    phone.api.token = token;
    await expectLater(phone.api.get('/api/mobile/session'), throwsA(isA<SessionEnded>()));
  });

  test('une horloge en retard de deux heures n’empêche rien', () async {
    phone.lateBy = const Duration(hours: 2);
    await signIn();
    expect(phone.clock.offset.inMinutes, inInclusiveRange(119, 121));
    expect((await phone.inspections.network()).value, isNotEmpty);
  });

  test('chaque situation donne la bonne réponse, avec ses détails', () async {
    await signIn();
    final lines = (await phone.inspections.network()).value;
    final line = lines.firstWhere((line) => line.code == '4');
    final place = (line: line.code, stop: line.stops[2].code);
    final cards = await phone.inspections.demoCards();
    expect(cards.map((card) => card.situation).toSet(), containsAll(['RUNNING', 'ENDED', 'BLOCKED']));

    final running = [
      for (final card in cards)
        if (card.situation == 'RUNNING') await phone.inspections.check(card.cardUid, place),
    ];
    expect(running.map((check) => check.verdict).toSet(), contains(Verdict.valid));
    expect(running.every((check) => check.answer!.productName != null && check.answer!.lastServiceDay != null), isTrue);
    final ended = await phone.inspections.check(cards.firstWhere((card) => card.situation == 'ENDED').cardUid, place);
    expect((ended.verdict, ended.answer!.reason), (Verdict.invalid, 'SUBSCRIPTION_NOT_IN_PERIOD'));
    final blocked = await phone.inspections.check(
      cards.firstWhere((card) => card.situation == 'BLOCKED').cardUid,
      place,
    );
    expect((blocked.verdict, blocked.answer!.reason), (Verdict.blocked, 'CARD_OPPOSED'));
    final unknown = await phone.inspections.check('04AAAAAAAAAAAA', place);
    expect((unknown.verdict, unknown.answer!.reason), (Verdict.invalid, 'CARD_NOT_AUTHENTICATED'));

    final report = await phone.inspections.reportOffence(ended, ReportKind.noValidTicket, 'Essai du contrat');
    expect((report.state, report.error), (SendState.sent, null));
    final again = await phone.inspections.reportOffence(ended, ReportKind.noValidTicket, null);
    expect((again.state, again.error), (SendState.refused, 'check_already_reported'));
    for (final kind in ReportKind.values.where((kind) => !kind.offence)) {
      final sent = await phone.inspections.reportIncident(
        kind,
        line: place.line,
        stop: kind == ReportKind.other ? null : place.stop,
        note: 'Essai',
      );
      expect(sent.state, SendState.sent, reason: '${kind.code} ${sent.error}');
    }

    final day = (await phone.inspections.day()).value;
    expect(day.items.map((item) => item.id), contains(ended.answer!.id));
    expect(day.items.firstWhere((item) => item.id == ended.answer!.id).reported, isTrue);
    expect((await phone.inspections.messages()).value, isA<List<FieldMessage>>());
  });

  test('un contrôle fait sans réseau reçoit la réponse de son heure, et n’existe qu’une fois', () async {
    await signIn();
    final line = (await phone.inspections.network()).value.firstWhere((line) => line.code == '4');
    final place = (line: line.code, stop: line.stops.first.code);
    final cards = await phone.inspections.demoCards();
    await phone.inspections.refreshBlocked();
    expect(phone.inspections.isKnownBlocked(cards.firstWhere((card) => card.situation == 'BLOCKED').cardUid), isTrue);
    final before = (await phone.inspections.day()).value.checked;

    // Le réseau coupe après l'envoi : le serveur a reçu, le téléphone n'en sait rien.
    phone.link.losesReplies = true;
    final first = await phone.inspections.check(cards.first.cardUid, place);
    expect(first.verdict, Verdict.unverified);
    phone.link
      ..losesReplies = false
      ..online = false;
    final second = await phone.inspections.check(cards.first.cardUid, place);
    final report = await phone.inspections.reportOffence(second, ReportKind.otherPerson, null);
    expect((second.verdict, report.state), (Verdict.unverified, SendState.waiting));

    phone.link.online = true;
    phone.shift += const Duration(minutes: 1);
    await phone.inspections.outbox.flush();
    expect(phone.inspections.outbox.waiting, 0);
    expect(phone.inspections.outbox.mine.map((item) => item.error), everyElement(isNull));
    final after = (await phone.inspections.day()).value;
    expect(after.checked, before + 2);
    expect(
      phone.inspections.find(second.requestId)!.answer!.checkedAt.difference(second.at).inSeconds.abs(),
      lessThan(2),
    );
  });

  test('la liste des cartes bloquées ne voyage pas deux fois', () async {
    await signIn();
    final first = await phone.api.send('GET', '/api/inspection/blocked-cards');
    final again = await phone.api.send('GET', '/api/inspection/blocked-cards', knownTag: first.tag);
    expect(first.tag, isNotNull);
    expect((first.unchanged, again.unchanged), (false, true));
  });

  test('un titre se contrôle avec ce que le serveur donne, et les deux réponses sont les mêmes', () async {
    await signIn();
    await phone.inspections.refreshPasses();
    expect(phone.inspections.canCheckPasses, isTrue);
    final line = (await phone.inspections.network()).value.first;
    final place = (line: line.code, stop: line.stops.first.code);
    for (final (code, reason) in [
      ('JP1|pas un titre', PassReason.unreadable),
      (await PassMint().ticket(), PassReason.otherOrganization),
      ((await PassMint().ticket()).replaceFirst('|DEMO|', '|DEMO-TRANSIT|'), PassReason.forged),
    ]) {
      Inspection? first;
      final last = await phone.inspections.checkPass(code, place, written: (seen) => first = seen);
      expect((first!.reason, last.reason, last.answer?.reason), (reason.code, reason.code, reason.code));
      expect(last.holder, isNull);
    }
  });
}

/// Un téléphone d'essai devant le vrai serveur.
class _Phone {
  _Phone(Uri server) : link = _Link(IOClient(HttpClient())) {
    clock = ServerClock(device: () => DateTime.now().subtract(lateBy).add(shift));
    final key = SoftwareKey();
    api = JanusApi(server: server, client: link, signer: ProofSigner(key, clock), clock: clock);
    sessions = SessionRepository(app: JanusApp.inspector, api: api, store: documents, key: key, clock: clock);
    inspections = InspectionRepository(
      api: api,
      store: documents,
      clock: clock,
      outbox: Outbox(store: MemoryOutbox(), api: api, clock: clock),
      sessions: sessions,
      verifier: const SoftwareVerifier(),
    );
  }

  final _Link link;
  final MemoryDocuments documents = MemoryDocuments();
  Duration lateBy = Duration.zero;
  Duration shift = Duration.zero;
  late final ServerClock clock;
  late final JanusApi api;
  late final SessionRepository sessions;
  late final InspectionRepository inspections;

  Future<void> close() async {
    await inspections.dispose();
    await api.close();
  }
}

/// Le réseau d'une rame : il disparaît, ou il perd une réponse.
class _Link extends http.BaseClient {
  _Link(this._inner);

  final http.Client _inner;
  bool online = true;
  bool losesReplies = false;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    if (!online) {
      throw const SocketException('Network is unreachable');
    }
    final response = await _inner.send(request);
    if (losesReplies) {
      await response.stream.drain<void>();
      throw const SocketException('Connection reset by peer');
    }
    return response;
  }

  @override
  void close() => _inner.close();
}
