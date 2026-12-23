import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_voyageur/data/phone_services.dart';
import 'package:material_ui/material_ui.dart';

import 'support/harness.dart';

void main() {
  Future<VoyageurHarness> open(WidgetTester tester, {bool signedIn = true, String language = 'fr'}) async {
    final app = VoyageurHarness(tester)..useDefaults();
    await app.open(signedIn: signedIn, language: language);
    return app;
  }

  // ---------------------------------------------------------------- premier accès

  testWidgets('le code du guichet ouvre l’accès, puis demande un vrai mot de passe', (tester) async {
    final app = await open(tester, signedIn: false);
    app.server.use({
      'POST /api/mobile/session': {
        'token': 'jm_1',
        'session': VoyageurHarness.session(pending: 'password_change_required'),
      },
      'POST /api/mobile/session/password': {'token': 'jm_2', 'session': VoyageurHarness.session()},
    });
    app.scanner.result = const Scanned(AccessCode(login: 'voyageur-42', password: 'provisoire-du-guichet'));
    await app.tapText('Scanner l’accès remis au guichet');
    expect(app.scanner.texts!.wrong, 'Ce code n’est pas un accès Janus.');
    expect(
      app.server.asked('POST /api/mobile/session').single.body,
      allOf(containsPair('login', 'voyageur-42'), containsPair('client', 'VOYAGEUR')),
    );
    expect(find.textContaining('est provisoire'), findsOneWidget);
    await tester.enterText(find.byKey(const Key('next')), 'le dernier métro quitte la gare');
    await tester.enterText(find.byKey(const Key('again')), 'le dernier métro quitte la gare');
    await app.tapText('Enregistrer le mot de passe');
    expect(
      app.server.asked('POST /api/mobile/session/password').single.body,
      containsPair('currentPassword', 'provisoire-du-guichet'),
    );
    expect(find.text('Bonjour \u2068Amira\u2069'), findsOneWidget);
  });

  testWidgets('sans appareil photo, on recopie le papier', (tester) async {
    final app = await open(tester, signedIn: false);
    app.scanner.result = const ScanUnavailable();
    await app.tapText('Scanner l’accès remis au guichet');
    expect(find.textContaining('L’appareil photo n’est pas disponible'), findsOneWidget);
    expect(app.server.received.where((request) => request.method == 'POST'), isEmpty);
  });

  testWidgets('la langue se choisit avant même de se connecter, et reste', (tester) async {
    final app = await open(tester, signedIn: false);
    await app.tapText('العربية');
    expect(find.text('تسجيل الدخول'), findsOneWidget);
    expect(Directionality.of(tester.element(find.text('تسجيل الدخول'))), TextDirection.rtl);
    await app.start();
    expect(find.text('تسجيل الدخول'), findsOneWidget);
  });

  // ---------------------------------------------------------------- carte perdue

  testWidgets('bloquer sa carte demande la personne, puis le serveur', (tester) async {
    final app = await open(tester);
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Volée');
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: 'STOLEN')]),
    });
    await app.tapText('Bloquer ma carte');
    expect(app.presence.asked, 1);
    final body = app.server.asked(VoyageurHarness.losses).single.body!;
    expect((body['cardUid'], body['reason']), ('04E5D8EB8A8B7A', 'STOLEN'));
    expect(find.textContaining('Votre carte est bloquée. Plus personne'), findsOneWidget);
    expect(find.text('J’ai perdu ma carte'), findsNothing);
  });

  testWidgets('une personne non reconnue ne bloque rien', (tester) async {
    final app = await open(tester);
    app.presence.answer = PresenceAnswer.refused;
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('la carte n’est pas bloquée'), findsOneWidget);
    expect(app.server.asked(VoyageurHarness.losses), isEmpty);
  });

  testWidgets('un téléphone sans verrou demande le mot de passe, vérifié par le serveur', (tester) async {
    final app = await open(tester);
    app.presence.answer = PresenceAnswer.unavailable;
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('n’a ni empreinte ni code'), findsOneWidget);
    app.server.use({'POST /api/mobile/session': Reply.refusal(401, 'invalid_credentials')});
    await tester.enterText(find.byKey(const Key('loss-password')), 'faux');
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('n’est pas le bon'), findsOneWidget);
    expect(app.server.asked(VoyageurHarness.losses), isEmpty);
    app.useDefaults();
    await tester.enterText(find.byKey(const Key('loss-password')), 'la bonne phrase de passe');
    await app.tapText('Bloquer ma carte');
    expect(app.server.asked(VoyageurHarness.losses), hasLength(1));
  });

  testWidgets('sans réseau, la carte n’est pas bloquée et la personne le sait ; le second essai ne compte pas double', (
    tester,
  ) async {
    final app = await open(tester);
    await app.tapText('J’ai perdu ma carte');
    app.server.losesReplies = true;
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('votre carte n’est pas encore bloquée'), findsOneWidget);
    app.server.losesReplies = false;
    await app.tapText('Bloquer ma carte');
    final sent = app.server.asked(VoyageurHarness.losses);
    expect(sent, hasLength(2));
    expect(sent.map((request) => request.body!['requestId']).toSet(), hasLength(1));
    expect(find.textContaining('Votre carte est bloquée. Plus personne'), findsOneWidget);
  });

  // ---------------------------------------------------------------- lectures

  testWidgets('sans réseau, les dernières données restent, avec leur date', (tester) async {
    final app = await open(tester);
    app.server
      ..online = false
      ..now = app.server.now.add(const Duration(hours: 5));
    await app.start();
    expect(find.text('17'), findsOneWidget);
    expect(find.textContaining('Hors réseau : données du \u206823/12/2026\u2069 à \u206810:12\u2069'), findsOneWidget);
    await app.tapText('Trajets');
    expect(find.text('Habib Thameur'), findsOneWidget);
  });

  testWidgets('la carte se retourne pour lire son numéro', (tester) async {
    final app = await open(tester);
    expect(find.text('04E5 D8EB 8A8B 7A'), findsNothing);
    await app.tap(find.bySemanticsLabel(RegExp('Retourner la carte')));
    expect(find.text('04E5 D8EB 8A8B 7A'), findsOneWidget);
  });

  testWidgets('un réseau qui répond après un échec remet l’écran en état', (tester) async {
    final app = await open(tester);
    app.server.use({VoyageurHarness.cards: Reply.refusal(500, 'internal_error')});
    app.documents.values.remove('cards');
    await app.start();
    expect(find.textContaining('Le serveur est très demandé'), findsOneWidget);
    app.useDefaults();
    await app.tapText('Réessayer');
    expect(find.text('17'), findsOneWidget);
  });

  // ---------------------------------------------------------------- rappels

  testWidgets('les notifications se préparent, suivent la langue, et disparaissent au départ', (tester) async {
    final app = await open(tester);
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    expect(app.notifier.planned.map((notice) => notice.title), [
      'Votre abonnement finit dans 3 jours',
      'Votre abonnement finit aujourd’hui',
      'Votre tarif réduit finit dans 30 jours',
    ]);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Langue');
    expect(app.notifier.planned.first.title, 'اشتراكك ينتهي بعد 3 أيام');
    await app.tapText('تسجيل الخروج');
    expect(app.notifier.planned, isEmpty);
    expect(app.documents.values.keys.toSet(), {'language', 'last-login'});
  });

  testWidgets('un refus d’Android est expliqué, et rien n’est promis', (tester) async {
    final app = await open(tester);
    app.notifier.allowed = false;
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    expect(tester.widget<Switch>(find.byType(Switch)).value, isFalse);
    expect(find.textContaining('Android bloque les notifications'), findsOneWidget);
  });

  // ---------------------------------------------------------------- compte

  testWidgets('une autre personne sur le même téléphone ne voit rien de la précédente', (tester) async {
    final app = await open(tester);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Se déconnecter');
    app.server.use({
      'POST /api/mobile/session': {'token': 'jm_9', 'session': VoyageurHarness.session(login: 'voyageur-77')},
      VoyageurHarness.cards: (Received _) async {
        await Future<void>.delayed(const Duration(seconds: 3));
        return VoyageurHarness.myCards(firstName: 'Sami', cards: const []);
      },
    });
    await tester.enterText(find.byKey(const Key('login')), 'voyageur-77');
    await tester.enterText(find.byKey(const Key('password')), 'une phrase de passe');
    await app.tapText('Entrer');
    expect(find.textContaining('Amira'), findsNothing);
    expect(find.text('17'), findsNothing);
    await tester.pump(const Duration(seconds: 4));
    await app.settle();
    expect(find.text('Bonjour \u2068Sami\u2069'), findsOneWidget);
    expect(find.textContaining('Aucune carte n’est à votre nom'), findsOneWidget);
  });

  // ---------------------------------------------------------------- lisible par tous

  for (final language in ['fr', 'ar']) {
    testWidgets('chaque écran se touche, se lit et s’entend ($language)', (tester) async {
      final handle = tester.ensureSemantics();
      final app = await open(tester, language: language);
      final arabic = language == 'ar';
      Future<void> check(String screen) async {
        await expectLater(tester, meetsGuideline(androidTapTargetGuideline), reason: screen);
        await expectLater(tester, meetsGuideline(labeledTapTargetGuideline), reason: screen);
        await expectLater(tester, meetsGuideline(textContrastGuideline), reason: screen);
      }

      await check('carte');
      await app.tapText(arabic ? 'أضعت بطاقتي' : 'J’ai perdu ma carte');
      await check('perte');
      await app.tapText(arabic ? 'إلغاء' : 'Annuler');
      for (final tab in arabic ? ['رحلاتي', 'الخطوط', 'التذكيرات'] : ['Trajets', 'Lignes', 'Rappels']) {
        await app.tapText(tab);
        await check(tab);
      }
      await app.tap(find.byTooltip(arabic ? 'حسابي' : 'Mon compte'));
      await check('compte');
      handle.dispose();
    });
  }

  test('chaque texte existe dans les deux langues, avec les mêmes valeurs', () {
    for (final (folder, name) in [('lib/l10n', 'voyageur'), ('../../packages/janus_ui/lib/l10n', 'ui')]) {
      Map<String, Object?> read(String language) =>
          jsonDecode(File('$folder/${name}_$language.arb').readAsStringSync()) as Map<String, Object?>;
      Map<String, Set<String>> values(Map<String, Object?> texts) => {
        for (final MapEntry(:key, :value) in texts.entries)
          if (!key.startsWith('@') && value is String)
            key: {for (final match in RegExp(r'\{(\w+)[,}]').allMatches(value)) match[1]!},
      };
      expect(values(read('ar')), values(read('fr')), reason: name);
    }
  });
}
