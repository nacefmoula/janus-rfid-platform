import 'package:flutter_test/flutter_test.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_voyageur/data/phone_services.dart';
import 'package:material_ui/material_ui.dart';

import 'support/harness.dart';

/// Images de référence des écrans, dans les deux langues.
void main() {
  Future<void> shot(WidgetTester tester, String name) =>
      expectLater(find.byType(MaterialApp), matchesGoldenFile('goldens/$name.png'));

  Future<void> tour(
    WidgetTester tester,
    String name, {
    TestScreen screen = TestScreen.usual,
    String language = 'fr',
    ThemeMode theme = ThemeMode.light,
  }) async {
    final arabic = language == 'ar';
    final app = VoyageurHarness(tester)..useDefaults();
    await app.open(screen: screen, signedIn: false, language: language, theme: theme);
    await shot(tester, '${name}_1_connexion');
    await app.open(screen: screen, language: language, theme: theme);
    await shot(tester, '${name}_2_carte');
    await app.tapText(arabic ? 'أضعت بطاقتي' : 'J’ai perdu ma carte');
    await shot(tester, '${name}_3_perte');
    await app.tapText(arabic ? 'إلغاء' : 'Annuler');
    await app.tapText(arabic ? 'رحلاتي' : 'Trajets');
    await shot(tester, '${name}_4_trajets');
    await app.tapText(arabic ? 'الخطوط' : 'Lignes');
    await shot(tester, '${name}_5_lignes');
    await app.tapText('\u2068Place de Barcelone\u2069 – \u2068Kheireddine\u2069');
    await shot(tester, '${name}_6_ligne');
    await app.tapText(arabic ? 'التذكيرات' : 'Rappels');
    await shot(tester, '${name}_7_rappels');
    await app.tap(find.byTooltip(arabic ? 'حسابي' : 'Mon compte'));
    await shot(tester, '${name}_8_compte');
  }

  for (final screen in TestScreen.values) {
    testWidgets('en français sur ${screen.name}', (tester) => tour(tester, 'fr_${screen.name}', screen: screen));
  }
  testWidgets('en arabe', (tester) => tour(tester, 'ar', language: 'ar'));
  testWidgets('en arabe, en grand', (tester) => tour(tester, 'ar_grand', language: 'ar', screen: TestScreen.largeText));
  testWidgets('la nuit', (tester) => tour(tester, 'nuit', theme: ThemeMode.dark));

  testWidgets('la perte, quand tout ne va pas', (tester) async {
    final app = VoyageurHarness(tester, helpPhone: '71 000 000')..useDefaults();
    await app.open();
    app.presence.answer = PresenceAnswer.unavailable;
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    await app.tapText('Bloquer ma carte');
    await shot(tester, 'perte_1_mot_de_passe');
    app.server.online = false;
    await tester.enterText(find.byKey(const Key('loss-password')), 'une phrase de passe');
    await app.tapText('Bloquer ma carte');
    await shot(tester, 'perte_2_sans_reponse');
    app.server.online = true;
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: 'LOST')]),
    });
    await app.tapText('Bloquer ma carte');
    await shot(tester, 'perte_3_bloquee');
  });

  // Le code lui-même change à chaque essai : seul l'accueil a une image de référence.
  testWidgets('titres numériques', (tester) async {
    Map<String, Object?> pass(int id, {String? phoneSince, bool blocked = false, String first = '2026-12-22'}) => {
      'id': id,
      'productName': 'Réseau 30 jours',
      'productArabicName': 'كل الشبكة 30 يوما',
      'firstServiceDay': first,
      'lastServiceDay': '2027-01-20',
      'blocked': blocked,
      'phoneSince': phoneSince,
      'onThisPhone': phoneSince == null,
    };
    final app = VoyageurHarness(tester)..useDefaults();
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: []),
      VoyageurHarness.passes: [
        pass(1),
        pass(2, phoneSince: '2026-12-22T08:00:00Z'),
        pass(3, blocked: true),
        pass(4, first: '2026-12-29'),
      ],
      for (final id in [1, 4])
        'POST /api/traveller/passes/$id/phone': (Received _) async => {
          'ticket': await app.mint.ticket(phone: app.key),
          'expiresAt': '2026-12-25T09:12:00Z',
        },
    });
    await app.open();
    await shot(tester, 'titres_fr');
    await app.open(language: 'ar', theme: ThemeMode.dark);
    await shot(tester, 'titres_ar_nuit');
  });

  testWidgets('le clavier ouvert', (tester) async {
    final app = VoyageurHarness(tester)..useDefaults();
    await app.open(signedIn: false, screen: TestScreen.small);
    tester.view.viewInsets = const FakeViewPadding(bottom: 300);
    await tester.tap(find.byKey(const Key('login')));
    await app.settle();
    await shot(tester, 'clavier_petit');
    tester.view.resetViewInsets();
  });

  testWidgets('situations de la carte', (tester) async {
    final app = VoyageurHarness(tester)..useDefaults();
    for (final (name, cards) in <(String, List<Object?>)>[
      ('perdue', [VoyageurHarness.card(state: 'LOST')]),
      ('arretee', [VoyageurHarness.card(state: 'BLOCKED', nature: 'CIVIL')]),
      ('sans_abonnement', [VoyageurHarness.card(contracts: const [], nature: 'CIVIL', fareEnd: null)]),
      (
        'plusieurs_lignes',
        [
          VoyageurHarness.card(
            contracts: [
              VoyageurHarness.contract(
                'Lignes au choix, 30 jours',
                '2026-12-10',
                '2027-01-08',
                lines: ['1', '2', '4', 'TGM', '20B'],
              ),
            ],
            fareEnd: '2027-01-20',
          ),
        ],
      ),
      (
        'commence_plus_tard',
        [
          VoyageurHarness.card(
            contracts: [VoyageurHarness.contract('Réseau 30 jours', '2026-12-28', '2027-01-26')],
            nature: 'CIVIL',
            fareEnd: null,
          ),
        ],
      ),
      (
        'fin_proche',
        [
          VoyageurHarness.card(contracts: [VoyageurHarness.contract('Réseau 30 jours', '2026-11-27', '2026-12-26')]),
        ],
      ),
    ]) {
      app.server.use({VoyageurHarness.cards: VoyageurHarness.myCards(cards: cards)});
      await app.open();
      await shot(tester, 'situation_$name');
    }
  });
}
