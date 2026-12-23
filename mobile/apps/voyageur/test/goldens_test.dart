import 'package:flutter_test/flutter_test.dart';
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

  testWidgets('situations de la carte', (tester) async {
    final app = VoyageurHarness(tester)..useDefaults();
    for (final (name, cards) in <(String, List<Object?>)>[
      ('perdue', [VoyageurHarness.card(state: 'LOST')]),
      ('arretee', [VoyageurHarness.card(state: 'BLOCKED', nature: 'CIVIL')]),
      ('sans_abonnement', [VoyageurHarness.card(contracts: const [], nature: 'CIVIL', fareEnd: null)]),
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
