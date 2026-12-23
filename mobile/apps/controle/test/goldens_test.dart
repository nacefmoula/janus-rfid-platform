import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'support/harness.dart';

/// Images de référence des écrans. Elles montrent un changement d'apparence avant qu'une personne le découvre.
void main() {
  Future<void> shot(WidgetTester tester, String name) =>
      expectLater(find.byType(MaterialApp), matchesGoldenFile('goldens/$name.png'));

  for (final screen in TestScreen.values) {
    testWidgets('écrans sur ${screen.name}', (tester) async {
      final app = ControleHarness(tester)..useDefaults();
      await app.open(screen: screen, signedIn: false);
      await shot(tester, '${screen.name}_1_connexion');
      await app.close();

      await app.open(screen: screen, onDuty: false);
      await shot(tester, '${screen.name}_2_lignes');
      await app.tapText('Kheireddine');
      await shot(tester, '${screen.name}_3_arrets');
      await app.tapText('Bardo');
      await shot(tester, '${screen.name}_4_attente');
      await app.present('04A1B2C3D4E5F6');
      await shot(tester, '${screen.name}_5_oui');
      await app.present('04A1B2C3D4E5F7');
      await shot(tester, '${screen.name}_6_non');
      await app.tapText('Faire un constat');
      await shot(tester, '${screen.name}_7_constat');
      await app.tapText('Envoyer');
      await app.tapText('Ma journée');
      await shot(tester, '${screen.name}_8_journee');
      await app.tapText('Signaler');
      await shot(tester, '${screen.name}_9_signaler');
      await app.tapText('Messages');
      await shot(tester, '${screen.name}_10_messages');
      await app.close();
    });
  }

  testWidgets('sans réseau', (tester) async {
    final app = ControleHarness(tester)..useDefaults();
    await app.open();
    app.server.online = false;
    await app.present('04A1B2C3D4E5F6');
    await shot(tester, 'hors_reseau_1_a_verifier');
    await app.present('04DEAD00000001');
    await shot(tester, 'hors_reseau_2_bloquee');
    await app.tapText('Carte suivante');
    await shot(tester, 'hors_reseau_3_attente');
    await app.tapText('Ma journée');
    await shot(tester, 'hors_reseau_4_journee');
    await app.close();
  });

  testWidgets('la nuit', (tester) async {
    final app = ControleHarness(tester)..useDefaults();
    await app.open(theme: ThemeMode.dark, signedIn: false);
    await shot(tester, 'nuit_1_connexion');
    await app.close();
    await app.open(theme: ThemeMode.dark);
    await shot(tester, 'nuit_2_attente');
    await app.tapText('Ma journée');
    await shot(tester, 'nuit_3_journee');
    await app.close();
  });
}
