import 'dart:convert';
import 'dart:io';

import 'package:janus_core/janus_core.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:test/test.dart';

void main() {
  final data = Json.from(jsonDecode(File('../../../tests/data/pass-cases.json').readAsStringSync()));
  final material = PassMaterial(
    issuedAt: DateTime.utc(2026, 12, 25),
    organization: data.text('organizationCode'),
    keys: [data.text('serverKey')],
    blocked: data.texts('blocked').toSet(),
    holidays: data.texts('holidays').toSet(),
    serviceDayEnd: Duration(minutes: data.integer('serviceDayEnd')),
  );
  const inspector = PassInspector(SoftwareVerifier());

  group('même décision que le serveur', () {
    final cases = data.list(
      'cases',
      (item) => (
        name: item.text('name'),
        code: item.text('code'),
        line: item.text('line'),
        section: item.text('section'),
        at: item.instant('at'),
        reason: item.text('reason'),
      ),
    );
    test('chaque réponse a au moins un cas', () {
      expect(cases.map((item) => item.reason).toSet(), PassReason.values.map((reason) => reason.code).toSet());
    });
    for (final item in cases) {
      test(item.name, () async {
        final decision = await inspector.decide(
          item.code,
          material,
          line: item.line,
          section: item.section,
          now: item.at,
        );
        expect(decision.reason.code, item.reason);
      });
    }
  });

  group('code montré par un téléphone', () {
    final now = DateTime.utc(2026, 12, 25, 9);
    final mint = PassMint();
    final phone = SoftwareKey();
    Future<String> ticket() => mint.ticket(phone: phone, perimeter: '4:BARDO,BAB-SAADOUN;TGM:LA-GOULETTE');

    Future<PassReason> decide(String code, {DateTime? at, String line = '4', String section = 'BARDO'}) async {
      final given = await mint.material();
      final mine = PassMaterial.read(
        Json.from({
          ...given,
          'keys': ['pas une clé', ...given['keys']! as List<String>],
        }),
      );
      // Gardé dans le téléphone puis relu : le même.
      expect(PassMaterial.read(Json.from(jsonDecode(jsonEncode(mine.toJson())))).toJson(), mine.toJson());
      return (await inspector.decide(code, mine, line: line, section: section, now: at ?? now)).reason;
    }

    test('vaut quarante-cinq secondes, sur ses lignes seulement', () async {
      final code = await presentPass(await ticket(), now, phone);
      expect(code, startsWith(PassTicket.prefix));
      expect(await decide(code), PassReason.valid);
      expect(await decide(code, line: 'TGM', section: 'LA-GOULETTE'), PassReason.valid);
      expect(await decide(code, line: 'TGM'), PassReason.placeNotCovered);
      expect(await decide(code, at: now.add(const Duration(seconds: 46))), PassReason.stale);
    });

    test('signé par un autre téléphone, ne vaut rien', () async {
      expect(await decide(await presentPass(await ticket(), now, SoftwareKey())), PassReason.wrongDevice);
    });
  });

  test('un autocollant ne donne qu\'un numéro de bus', () {
    final sticker = VehicleSticker.parse('JV1|DEMO-TRANSIT|BUS-101');
    expect((sticker?.organization, sticker?.vehicle), ('DEMO-TRANSIT', 'BUS-101'));
    for (final other in ['JV1|DEMO', 'JP1|DEMO|BUS-101', 'JV1|DEMO|BUS 101', 'https://example.com', 'JV1|DEMO|A|B']) {
      expect(VehicleSticker.parse(other), isNull, reason: other);
    }
  });
}
