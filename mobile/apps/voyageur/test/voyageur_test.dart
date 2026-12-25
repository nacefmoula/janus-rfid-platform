import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_scanner/janus_scanner.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_voyageur/data/phone_services.dart';
import 'package:janus_voyageur/ui/qr_picture.dart';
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
    app.scanner.text = 'JANUS1:voyageur-42\nprovisoire-du-guichet';
    await app.tapText('Scanner le code reçu au guichet');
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
    app.scanner.problem = const ScanUnavailable();
    await app.tapText('Scanner le code reçu au guichet');
    expect(find.textContaining('L’appareil photo n’est pas disponible'), findsOneWidget);
    expect(app.server.received.where((request) => request.method == 'POST'), isEmpty);
    app.scanner.problem = const ScanUnavailable(refused: true);
    await app.tapText('Scanner le code reçu au guichet');
    expect(find.textContaining('Android ne laisse pas Janus'), findsOneWidget);
    await app.tapText('Ouvrir les réglages');
    expect(app.phone, contains(('openSettings', 'application')));
  });

  testWidgets('un mot de passe oublié et un service arrêté ont leur réponse', (tester) async {
    final app = await open(tester, signedIn: false);
    await app.tapText('Mot de passe oublié\u00a0?');
    expect(find.textContaining('valable 72 heures'), findsOneWidget);
    app.server.use({'POST /api/mobile/session': Reply.refusal(403, 'organization_suspended')});
    await tester.enterText(find.byKey(const Key('login')), 'voyageur-42');
    await tester.enterText(find.byKey(const Key('password')), 'une phrase de passe');
    await app.tapText('Entrer');
    expect(find.text('Le service est arrêté pour le moment. Adressez-vous à un guichet.'), findsOneWidget);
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
    // Un doigt mouillé ne doit pas empêcher de bloquer sa carte.
    await app.tapText('Utiliser mon mot de passe');
    expect(find.byKey(const Key('loss-password')), findsOneWidget);
  });

  testWidgets('un téléphone sans verrou demande le mot de passe, vérifié par le serveur', (tester) async {
    final app = await open(tester);
    app.presence.answer = PresenceAnswer.unavailable;
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('ne peut pas vérifier que c’est vous'), findsOneWidget);
    await app.tapText('Bloquer ma carte');
    expect(find.text('Saisissez votre mot de passe.'), findsOneWidget);
    app.server.use({
      'POST /api/mobile/session': Reply.refusal(401, 'invalid_credentials'),
      // Comme le vrai serveur : sans jeton, pas de réponse.
      VoyageurHarness.cards: (Received request) => request.headers['authorization'] == 'DPoP jm_1'
          ? VoyageurHarness.myCards()
          : Reply.refusal(401, 'unauthorized'),
    });
    await tester.enterText(find.byKey(const Key('loss-password')), 'faux');
    await app.tapText('Bloquer ma carte');
    expect(find.text('Mot de passe incorrect. Réessayez.'), findsOneWidget);
    expect(app.server.asked(VoyageurHarness.losses), isEmpty);
    // La session ouverte n'a pas souffert de l'erreur.
    await app.tapText('Annuler');
    expect(find.text('17'), findsOneWidget);
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    app.useDefaults();
    await tester.enterText(find.byKey(const Key('loss-password')), 'la bonne phrase de passe');
    await app.tapText('Bloquer ma carte');
    expect(app.server.asked(VoyageurHarness.losses), hasLength(1));
  });

  testWidgets('sans réponse, personne ne prétend savoir ; le second essai ne compte pas double', (tester) async {
    final app = VoyageurHarness(tester, helpPhone: '71 000 000')..useDefaults();
    await app.open();
    await app.tapText('J’ai perdu ma carte');
    app.server.online = false;
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('Nous ne savons pas encore si votre carte est bloquée'), findsOneWidget);
    await app.tapText('Appeler le \u206871 000 000\u2069');
    expect(app.phone, contains(('dial', '71 000 000')));
    app.server
      ..online = true
      ..losesReplies = true;
    await app.tapText('Bloquer ma carte');
    // Fermer puis rouvrir la feuille ne change pas la demande.
    await app.tapText('Annuler');
    app.server.losesReplies = false;
    await app.tapText('J’ai perdu ma carte');
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: 'LOST')]),
    });
    await app.tapText('Bloquer ma carte');
    final sent = app.server.asked(VoyageurHarness.losses);
    expect(sent, hasLength(2));
    expect(sent.map((request) => request.body!['requestId']).toSet(), hasLength(1));
    expect(find.textContaining('Votre carte est bloquée. Plus personne'), findsOneWidget);
  });

  testWidgets('une réponse perdue après un blocage réussi : la carte relue dit la vérité', (tester) async {
    final app = await open(tester);
    var applied = false;
    app.server.use({
      VoyageurHarness.losses: (Received _) {
        applied = true;
        return Reply.refusal(503, 'service_busy');
      },
      VoyageurHarness.cards: (Received _) =>
          VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: applied ? 'LOST' : 'USABLE')]),
    });
    await app.tapText('J’ai perdu ma carte');
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('Nous ne savons pas encore'), findsNothing);
    expect(find.textContaining('Votre carte est bloquée. Plus personne'), findsOneWidget);
  });

  testWidgets('une carte déjà déclarée est une carte bloquée', (tester) async {
    final app = await open(tester);
    app.server.use({VoyageurHarness.losses: Reply.refusal(409, 'card_already_declared')});
    await app.tapText('J’ai perdu ma carte');
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: 'LOST')]),
    });
    await app.tapText('Bloquer ma carte');
    expect(find.textContaining('Votre carte est bloquée. Plus personne'), findsOneWidget);
  });

  testWidgets('un double appui ne demande la personne qu’une fois', (tester) async {
    final app = await open(tester);
    await app.tapText('J’ai perdu ma carte');
    final button = find.text('Bloquer ma carte');
    await tester.tap(button);
    await tester.tap(button, warnIfMissed: false);
    await app.settle();
    expect((app.presence.asked, app.server.asked(VoyageurHarness.losses).length), (1, 1));
  });

  // ---------------------------------------------------------------- lectures

  testWidgets('sans réseau, les dernières données restent, avec leur date', (tester) async {
    final app = await open(tester);
    app.server
      ..online = false
      ..now = app.server.now.add(const Duration(hours: 5));
    await app.start();
    expect(find.text('17'), findsOneWidget);
    expect(
      find.textContaining('Hors réseau\u00a0: données du \u206823/12/2026\u2069 à \u206810:12\u2069'),
      findsOneWidget,
    );
    await app.tapText('Trajets');
    expect(find.text('Habib Thameur'), findsOneWidget);
  });

  testWidgets('la carte se retourne pour lire son numéro', (tester) async {
    final app = await open(tester);
    expect(find.text('04E5 D8EB 8A8B 7A'), findsNothing);
    await app.tapText('Voir le numéro');
    expect(find.text('04E5 D8EB 8A8B 7A'), findsOneWidget);
    await app.tapText('Voir la carte');
    expect(find.text('04E5 D8EB 8A8B 7A'), findsNothing);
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

  testWidgets('sans réseau pendant des jours, un abonnement fini ne paraît plus en cours', (tester) async {
    final app = await open(tester);
    app.server
      ..online = false
      ..now = DateTime.utc(2027, 1, 12, 9);
    await app.start();
    expect(find.textContaining('Aucun abonnement en cours'), findsOneWidget);
    expect(find.text('Fini le \u206808/01/2027\u2069'), findsOneWidget);
    // Le dernier trajet n'est pas « aujourd'hui » pour toujours.
    await app.tapText('Trajets');
    expect(find.text('Aujourd’hui'), findsNothing);
  });

  testWidgets('un réseau piégé se dit', (tester) async {
    final app = await open(tester);
    app.server.trusted = false;
    await app.pullDown();
    expect(find.textContaining('Ce réseau n’est pas sûr'), findsOneWidget);
  });

  testWidgets('les noms du réseau se lisent dans la langue choisie, ou en français s’ils manquent', (tester) async {
    final app = await open(tester, language: 'ar');
    app.server.use({
      VoyageurHarness.network: {
        'serviceDay': '2026-12-23',
        'lines': [
          {
            ...VoyageurHarness.line('4', '#0f7b3c', ['Place de Barcelone', 'Bardo']),
            'stops': [
              {'code': 'PLACE-DE-BARCELONE', 'name': 'Place de Barcelone', 'arabicName': 'ساحة برشلونة'},
              {'code': 'BARDO', 'name': 'Bardo'},
            ],
          },
        ],
        'nextHoliday': {'day': '2027-01-01', 'name': 'Jour de l’An', 'arabicName': 'رأس السنة الميلادية'},
      },
    });
    await app.tapText('الخطوط');
    await app.start();
    await app.tapText('الخطوط');
    expect(find.text('\u2068ساحة برشلونة\u2069 – \u2068Bardo\u2069'), findsOneWidget);
    expect(find.textContaining('رأس السنة الميلادية'), findsOneWidget);
  });

  testWidgets('« Retour » ferme la ligne ouverte, puis revient à la carte, puis quitte', (tester) async {
    final app = await open(tester);
    await app.tapText('Lignes');
    await app.tapText('\u2068Place de Barcelone\u2069 – \u2068Kheireddine\u2069');
    expect(find.text('Voir tout le réseau'), findsOneWidget);
    expect(await app.back(), isTrue);
    expect(find.text('Voir tout le réseau'), findsNothing);
    expect(await app.back(), isTrue);
    expect(find.text('17').hitTestable(), findsOneWidget);
    expect(await app.back(), isFalse);
  });

  // ---------------------------------------------------------------- rappels

  testWidgets('les notifications se préparent, suivent la langue, et disparaissent au départ', (tester) async {
    final app = await open(tester);
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    expect(app.notifier.planned.map((notice) => notice.title), [
      'Votre abonnement finit vendredi 8 janvier',
      'Votre abonnement finit aujourd’hui',
      'Votre tarif réduit finit mercredi 15 septembre',
    ]);
    // Android les garde en clair : ni abonnement, ni tarif, ni carte.
    for (final notice in app.notifier.planned) {
      expect(notice.body, isNot(anyOf(contains('Réseau'), contains('Scolaire'), contains('8B7A'))));
    }
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('العربية');
    expect(app.notifier.planned.first.title, 'اشتراكك ينتهي يوم الجمعة 8 جانفي');
    await app.tapText('تسجيل الخروج');
    await app.tapText('تسجيل الخروج');
    expect(app.notifier.planned, isEmpty);
    expect(app.documents.values.keys, unorderedEquals(['language', 'last-login', 'clock', 'reminders']));
  });

  testWidgets('un refus d’Android est expliqué, et rien n’est promis', (tester) async {
    final app = await open(tester);
    app.notifier.allowed = false;
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    expect(tester.widget<Switch>(find.byType(Switch)).value, isFalse);
    expect(find.textContaining('Android bloque les notifications'), findsOneWidget);
    await app.tapText('Ouvrir les réglages');
    expect(app.phone, contains(('openSettings', 'notifications')));
    // Permises puis retirées dans les réglages : l'interrupteur ne ment pas.
    app.notifier.allowed = true;
    await app.tap(find.byType(Switch));
    expect(app.notifier.planned, hasLength(3));
    app.notifier.allowed = false;
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await app.settle();
    expect(tester.widget<Switch>(find.byType(Switch)).value, isFalse);
    expect(find.textContaining('Android bloque les notifications'), findsOneWidget);
  });

  testWidgets('des notifications en panne n’empêchent ni de lire sa carte, ni de partir', (tester) async {
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
      const MethodChannel('dexterous.com/flutter/local_notifications'),
      (call) async => throw PlatformException(code: 'invalid_icon'),
    );
    AndroidFlutterLocalNotificationsPlugin.registerWith();
    final notifier = PhoneNotifier();
    await notifier.clear();
    await notifier.plan([(at: DateTime(2100), title: 'a', body: 'b')], channelName: 'Rappels');
    expect((await notifier.allow(), await notifier.isAllowed()), (false, false));
  });

  testWidgets('une horloge en avance ne fait pas perdre les rappels suivants', (tester) async {
    final scheduled = <Object?>[];
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
      const MethodChannel('dexterous.com/flutter/local_notifications'),
      (call) async {
        if (call.method == 'zonedSchedule') {
          scheduled.add((call.arguments as Map)['id']);
        }
        return call.method == 'initialize' ? true : null;
      },
    );
    AndroidFlutterLocalNotificationsPlugin.registerWith();
    await PhoneNotifier(phoneNow: () => DateTime.utc(2027, 1, 6)).plan([
      (at: DateTime.utc(2027, 1, 5, 8), title: 'trois jours', body: ''),
      (at: DateTime.utc(2027, 1, 8, 8), title: 'le jour même', body: ''),
    ], channelName: 'Rappels');
    expect(scheduled, [1]);
  });

  testWidgets('bloquer sa carte retire les rappels de son abonnement', (tester) async {
    final app = await open(tester);
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    expect(app.notifier.planned, hasLength(3));
    await app.tapText('Ma carte');
    await app.tapText('J’ai perdu ma carte');
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: [VoyageurHarness.card(state: 'LOST')]),
    });
    await app.tapText('Bloquer ma carte');
    expect(app.notifier.planned, isEmpty);
  });

  testWidgets('une session coupée retire les rappels ; le choix revient avec la même personne', (tester) async {
    final app = await open(tester);
    await app.tapText('Rappels');
    await app.tap(find.byType(Switch));
    app.server.use({VoyageurHarness.cards: Reply.refusal(401, 'session_ended')});
    await app.pullDown();
    expect(find.text('Connexion'), findsOneWidget);
    expect(app.notifier.planned, isEmpty);
    app.useDefaults();
    await tester.enterText(find.byKey(const Key('password')), 'une phrase de passe');
    await app.tapText('Entrer');
    await app.tapText('Rappels');
    expect(tester.widget<Switch>(find.byType(Switch)).value, isTrue);
    expect(app.notifier.planned, hasLength(3));
  });

  // ---------------------------------------------------------------- compte

  testWidgets('une autre personne sur le même téléphone ne voit rien de la précédente', (tester) async {
    final app = await open(tester);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Se déconnecter');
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

  testWidgets('un téléphone sans verrouillage prévient, sans rien bloquer', (tester) async {
    final app = VoyageurHarness(tester)
      ..useDefaults()
      ..locked = false;
    await app.open();
    expect(find.text('17'), findsOneWidget);
    await app.tap(find.byTooltip('Mon compte'));
    expect(find.textContaining('s’ouvre sans code'), findsOneWidget);
    await app.tapText('Ouvrir les réglages');
    expect(app.phone, contains(('openSettings', 'lock')));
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

  // ---------------------------------------------------------------- titre numérique

  const passRoute = 'POST /api/traveller/passes/42/phone';
  const boardings = 'POST /api/traveller/boardings';
  Map<String, Object?> pass({bool elsewhere = false, bool blocked = false, String keyId = 'K1'}) => {
    'id': 42,
    'productName': 'Réseau 30 jours',
    'productArabicName': 'كل الشبكة 30 يوما',
    'firstServiceDay': '2026-12-22',
    'lastServiceDay': '2026-12-28',
    'blocked': blocked,
    'mustTake': elsewhere,
    'keyId': keyId,
  };

  /// Ouvre l'application d'une personne qui a un titre, sans carte.
  Future<VoyageurHarness> withPass(WidgetTester tester, Map<String, Object?> pass, {String language = 'fr'}) async {
    final app = VoyageurHarness(tester)..useDefaults();
    app.server.use({
      VoyageurHarness.cards: VoyageurHarness.myCards(cards: []),
      VoyageurHarness.passes: [pass],
      passRoute: (Received _) async => {
        'ticket': await app.mint.ticket(phone: app.key),
        'expiresAt': '2026-12-25T09:12:00Z',
        'keyId': 'K1',
      },
    });
    await app.open(language: language);
    return app;
  }

  Future<PassReason> inspect(VoyageurHarness app) async {
    final code = shownBy(app).text;
    final decision = await const PassInspector(SoftwareVerifier()).decide(
      code,
      PassMaterial.read(Json.from(await app.mint.material())),
      line: '4',
      section: 'BARDO',
      now: app.server.now,
    );
    return decision.reason;
  }

  testWidgets('le titre s’installe seul, et son code vaut quinze secondes, même sans réseau', (tester) async {
    final app = await withPass(tester, pass());
    expect(find.textContaining('Aucune carte'), findsNothing);
    expect(app.server.asked(passRoute), hasLength(1));
    app.server.online = false;
    await app.tapText('Montrer mon titre');
    expect(await inspect(app), PassReason.valid);
    expect(app.phone, contains(('showCode', true)));
    final first = shownBy(app).text;
    app.server.now = app.server.now.add(const Duration(seconds: 50));
    await tester.pump(const Duration(seconds: 16));
    await app.settle();
    expect(shownBy(app).text, isNot(first));
    expect(await inspect(app), PassReason.valid);
    await app.back();
    expect(app.phone.last, ('showCode', false));
  });

  testWidgets('deux jours sans réseau : le titre se renouvelle avant de se montrer', (tester) async {
    final app = await withPass(tester, pass());
    app.server
      ..online = false
      ..now = DateTime.utc(2026, 12, 25, 9, 13);
    await app.tapText('Montrer mon titre');
    expect(find.byType(QrPicture), findsNothing);
    await app.tapText('Renouveler');
    expect(find.textContaining('Pas de connexion'), findsOneWidget);
    app.server
      ..online = true
      ..use({
        passRoute: (Received _) async => {
          'ticket': await app.mint.ticket(phone: app.key),
          'expiresAt': '2026-12-27T09:12:00Z',
          'keyId': 'K1',
        },
      });
    await app.tapText('Renouveler');
    expect(find.byType(QrPicture), findsOneWidget);
    await app.back();
  });

  testWidgets('un titre d’un autre téléphone ne se prend qu’après une confirmation', (tester) async {
    final app = await withPass(tester, pass(elsewhere: true));
    expect(app.server.asked(passRoute), isEmpty);
    expect(find.text('Montrer mon titre'), findsNothing);
    await app.tapText('Utiliser ce téléphone');
    await app.tapText('Annuler');
    expect(app.server.asked(passRoute), isEmpty);
    app.server.use({'$passRoute?take=true': Reply.refusal(409, 'too_many_phones')});
    await app.tapText('Utiliser ce téléphone');
    await app.tap(find.text('Utiliser ce téléphone').last);
    expect(find.textContaining('trop souvent'), findsOneWidget);
  });

  testWidgets('une clé du serveur remplacée renouvelle le titre tout de suite', (tester) async {
    final app = await withPass(tester, pass());
    await app.pullDown();
    expect(app.server.asked(passRoute), hasLength(1));
    app.server.use({
      VoyageurHarness.passes: [pass(keyId: 'K2')],
    });
    await app.pullDown();
    expect(app.server.asked(passRoute), hasLength(2));
  });

  testWidgets('une montée se note d’un scan, avec ou sans réseau', (tester) async {
    final app = await withPass(tester, pass());
    app.server.use({
      boardings: (Received request) => {
        'results': [
          {'requestId': 'x', 'result': 'RECORDED'},
        ],
      },
    });
    await app.tapText('Montrer mon titre');
    app.scanner.text = 'https://example.com';
    await app.tapText('Je monte dans un bus');
    expect(app.server.asked(boardings), isEmpty);
    app.scanner.text = 'JV1|DEMO|BUS-101';
    await app.tapText('Je monte dans un bus');
    expect(find.textContaining('Montée notée'), findsOneWidget);
    final item = (app.server.asked(boardings).single.body!['items']! as List).single as Map;
    expect((item['passId'], item['vehicleCode'], item['boardedAt']), (42, 'BUS-101', '2026-12-23T09:12:00.000Z'));
    app.server.online = false;
    await app.tapText('Je monte dans un bus');
    expect(find.textContaining('Elle partira avec le réseau'), findsOneWidget);
    await app.back();
    app.server.online = true;
    await tester.pump(const Duration(minutes: 5));
    await app.settle();
    expect(app.server.asked(boardings), hasLength(2));
  });

  testWidgets('un titre bloqué se dit, et une personne qui part n’en laisse rien', (tester) async {
    final app = await withPass(tester, pass(blocked: true));
    expect(find.textContaining('Ce titre est bloqué'), findsOneWidget);
    expect(app.server.asked(passRoute), isEmpty);
    app.server.use({
      VoyageurHarness.passes: [pass()],
    });
    await app.pullDown();
    expect(app.documents.values.keys, contains('pass-tickets'));
    unawaited(app.sessions.signOut());
    await app.settle();
    expect(app.documents.values.keys, isNot(contains('pass-tickets')));
  });

  testWidgets('le titre se lit en arabe', (tester) async {
    final app = await withPass(tester, pass(), language: 'ar');
    expect(find.text('كل الشبكة 30 يوما'), findsOneWidget);
    await app.tapText('إظهار تذكرتي');
    expect(await inspect(app), PassReason.valid);
    await app.back();
  });
}

/// Code dessiné à l'écran.
QrPicture shownBy(VoyageurHarness app) => app.tester.widget<QrPicture>(find.byType(QrPicture));
