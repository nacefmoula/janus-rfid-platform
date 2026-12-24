import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:janus_voyageur/data/phone_services.dart';
import 'package:janus_voyageur/main.dart' as app;
import 'package:material_ui/material_ui.dart';

/// Sur un téléphone ou un émulateur, avec la vraie pile Janus :
/// `flutter test integration_test --dart-define-from-file=../../env.essai.json`.
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  test('un téléphone sans verrou ne peut pas confirmer la personne', () async {
    expect(await PhonePresence().confirm('Confirmer que c’est bien vous'), PresenceAnswer.unavailable);
  });

  test('un rappel se prévoit et se retire auprès d’Android', () async {
    final notifier = PhoneNotifier();
    final at = DateTime.now().add(const Duration(days: 3));
    await notifier.plan([(at: at, title: 'Rappel', body: 'Dans trois jours')], channelName: 'Rappels');
    await notifier.clear();
  });

  testWidgets('une voyageuse lit sa carte et ses trajets, puis rouvre l’application', (tester) async {
    await app.main();
    await tester.touch(find.text('Voyageur'));
    await tester.waitFor(find.textContaining('Bonjour'));
    await tester.touch(find.text('Trajets'));
    await tester.touch(find.text('Lignes'));
    await tester.touch(find.text('Rappels'));

    // Rouverte comme après un arrêt : la session a été gardée par le coffre.
    await tester.pumpWidget(const SizedBox());
    await app.main();
    await tester.waitFor(find.textContaining('Bonjour'));
    expect(find.byKey(const Key('login')), findsNothing);
  });
}

extension on WidgetTester {
  /// Attend sur le vrai temps : le serveur et les animations ne sont pas simulés ici.
  Future<void> waitFor(Finder finder) async {
    final watch = Stopwatch()..start();
    while (finder.evaluate().isEmpty) {
      if (watch.elapsed > const Duration(seconds: 40)) {
        fail('Jamais vu : ${finder.describeMatch(Plurality.one)}\n${_visible()}');
      }
      await pump(const Duration(milliseconds: 100));
    }
  }

  Future<void> touch(Finder finder) async {
    await waitFor(finder);
    await ensureVisible(finder.first);
    await pump(const Duration(milliseconds: 400));
    await tap(finder.first);
    await pump(const Duration(milliseconds: 400));
  }

  String _visible() =>
      'Textes : ${find.byType(Text).evaluate().map((e) => (e.widget as Text).data).nonNulls.join(' | ')}';
}
