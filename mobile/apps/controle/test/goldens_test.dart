import 'package:flutter_test/flutter_test.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_testing/janus_testing.dart';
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
      await app.tap(find.byTooltip('Mon compte'));
      await shot(tester, '${screen.name}_11_compte');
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

  testWidgets('le clavier ouvert', (tester) async {
    for (final (name, screen) in [
      ('usuel', TestScreen.usual),
      ('petit', TestScreen.small),
      ('couche', TestScreen.lying),
    ]) {
      final app = ControleHarness(tester)..useDefaults();
      await app.open(screen: screen, signedIn: false);
      tester.view.viewInsets = FakeViewPadding(bottom: (screen == TestScreen.lying ? 200 : 300) * screen.density);
      await tester.tap(find.byKey(const Key('password')));
      await app.settle();
      await shot(tester, 'clavier_$name');
      tester.view.resetViewInsets();
      await app.close();
    }
  });

  testWidgets('un lecteur absent ou éteint, un objet qui n’est pas une carte', (tester) async {
    for (final (name, state) in [('absent', ReaderState.missing), ('eteint', ReaderState.off)]) {
      final app = ControleHarness(tester, simulation: false, readerState: state)..useDefaults();
      await app.open();
      await shot(tester, 'lecteur_1_$name');
      await app.close();
    }
    final app = ControleHarness(tester, simulation: false)..useDefaults();
    await app.open();
    await app.presentForeign();
    await shot(tester, 'lecteur_2_autre_objet');
    await app.close();
  });

  testWidgets('les autres réponses', (tester) async {
    final app = ControleHarness(tester, simulation: false)..useDefaults();
    await app.open();
    await app.present('04DEAD00000001');
    await shot(tester, 'reponse_1_bloquee_en_ligne');
    app.server.use({
      ControleHarness.checks: (Received request) async {
        await Future<void>.delayed(const Duration(seconds: 6));
        return ControleHarness.checkAnswer(request.body!);
      },
    });
    await app.present('04A1B2C3D4E5F6');
    await tester.pump(const Duration(seconds: 1));
    await app.settle();
    await shot(tester, 'reponse_2_reseau_lent');
    await tester.pump(const Duration(seconds: 6));
    app.server.use({ControleHarness.checks: Reply.refusal(400, 'unknown_section')});
    await app.present('04A1B2C3D4E5F8');
    await shot(tester, 'reponse_3_non_enregistre');
    await app.tapText('Carte suivante');
    await app.tapText('Bardo');
    await shot(tester, 'lieu');
    await app.close();
  });

  testWidgets('titres numériques, sans réseau', (tester) async {
    for (final screen in [TestScreen.usual, TestScreen.small, TestScreen.hugeText, TestScreen.lying]) {
      final app = ControleHarness(tester, simulation: false)..useDefaults();
      await app.open(screen: screen);
      app.server.online = false;
      app.scanner.text = await app.mint.ticket(name: 'Amira T.');
      await app.tapText('Scanner un titre');
      await shot(tester, 'titre_${screen.name}_valable');
      app.scanner.text = await app.mint.ticket(name: 'Amira T.', perimeter: 'TGM:LA-GOULETTE');
      await app.tapText('Titre suivant');
      await shot(tester, 'titre_${screen.name}_autre_ligne');
      await app.close();
    }
  });

  testWidgets('sans verrouillage du téléphone', (tester) async {
    final app = ControleHarness(tester)
      ..useDefaults()
      ..locked = false;
    await app.open();
    await shot(tester, 'verrouillage');
    await app.close();
  });

  testWidgets('la nuit', (tester) async {
    final app = ControleHarness(tester)..useDefaults();
    await app.open(theme: ThemeMode.dark, signedIn: false);
    await shot(tester, 'nuit_1_connexion');
    await app.close();
    await app.open(theme: ThemeMode.dark);
    await shot(tester, 'nuit_2_attente');
    await app.present('04A1B2C3D4E5F6');
    await shot(tester, 'nuit_2_oui');
    await app.present('04A1B2C3D4E5F7');
    await shot(tester, 'nuit_2_non');
    await app.tapText('Ma journée');
    await shot(tester, 'nuit_3_journee');
    await app.close();
  });
}
