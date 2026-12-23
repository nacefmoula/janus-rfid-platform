import 'package:flutter_test/flutter_test.dart';
import 'package:janus_controle/data/inspection.dart';
import 'package:janus_controle/ui/check_screen.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_ui/janus_ui.dart';
import 'package:material_ui/material_ui.dart';

import 'support/harness.dart';

void main() {
  const good = '04A1B2C3D4E5F6';
  const ended = '04A1B2C3D4E5F7';
  const blocked = '04DEAD00000001';

  Future<ControleHarness> open(WidgetTester tester, {bool signedIn = true, bool onDuty = true}) async {
    final app = ControleHarness(tester)..useDefaults();
    await app.open(signedIn: signedIn, onDuty: onDuty);
    return app;
  }

  // ---------------------------------------------------------------- connexion

  testWidgets('se connecter ouvre le service, avec un message clair pour chaque refus', (tester) async {
    final app = await open(tester, signedIn: false);
    await app.tapText('Entrer');
    expect(find.text('Saisissez votre identifiant.'), findsOneWidget);
    expect(app.server.asked('POST /api/mobile/session'), isEmpty);

    await tester.enterText(find.byKey(const Key('login')), 'sami.gharbi');
    await tester.enterText(find.byKey(const Key('password')), 'phrase de passe');
    for (final (code, text) in [
      ('invalid_credentials', 'n’est pas le bon'),
      ('wrong_application', 'n’utilise pas cette application'),
      ('organization_suspended', 'est suspendue'),
    ]) {
      app.server.use({'POST /api/mobile/session': Reply.refusal(401, code)});
      await app.tapText('Entrer');
      expect(find.textContaining(text), findsOneWidget, reason: code);
    }
    app.server.online = false;
    await app.tapText('Entrer');
    expect(find.textContaining('Le serveur ne répond pas'), findsOneWidget);

    app.server.online = true;
    app.useDefaults();
    await app.tapText('Entrer');
    expect(find.text('Commencer le service'), findsOneWidget);
    expect(app.server.received.last.headers['authorization'], 'DPoP jm_1');
    await app.close();
  });

  testWidgets('en simulation, un compte de démonstration ouvre d’un doigt', (tester) async {
    final app = await open(tester, signedIn: false);
    expect(find.text('Voyageur'), findsNothing);
    await app.tapText('Sami Ouni');
    expect(app.server.asked('POST /api/mobile/session').single.body, containsPair('login', 'sami.ouni'));
    expect(find.text('Commencer le service'), findsOneWidget);
    await app.close();
  });

  testWidgets('la double vérification demande le code, puis le renvoie avec le mot de passe', (tester) async {
    final app = await open(tester, signedIn: false);
    app.server.use({'POST /api/mobile/session': Reply.refusal(401, 'second_factor_code_required')});
    await tester.enterText(find.byKey(const Key('login')), 'sami.gharbi');
    await tester.enterText(find.byKey(const Key('password')), 'phrase de passe');
    await app.tapText('Entrer');
    expect(find.byKey(const Key('code')), findsOneWidget);
    await tester.enterText(find.byKey(const Key('code')), '12');
    await app.tapText('Entrer');
    expect(find.text('Saisissez les 6 chiffres du code.'), findsOneWidget);
    app.useDefaults();
    await tester.enterText(find.byKey(const Key('code')), '123 456');
    await app.tapText('Entrer');
    expect(app.server.asked('POST /api/mobile/session').last.body!['code'], '123456');
    await app.close();
  });

  testWidgets('un mot de passe provisoire se remplace avant tout, sans être redemandé', (tester) async {
    final app = await open(tester, signedIn: false);
    app.server.use({
      'POST /api/mobile/session': {
        'token': 'jm_1',
        'session': ControleHarness.session(pending: 'password_change_required'),
      },
      'POST /api/mobile/session/password': {'token': 'jm_2', 'session': ControleHarness.session()},
    });
    await tester.enterText(find.byKey(const Key('login')), 'sami.gharbi');
    await tester.enterText(find.byKey(const Key('password')), 'provisoire');
    await app.tapText('Entrer');
    expect(find.textContaining('est provisoire'), findsOneWidget);
    expect(find.byKey(const Key('current')), findsNothing);
    await tester.enterText(find.byKey(const Key('next')), 'trop court');
    await app.tapText('Enregistrer le mot de passe');
    expect(find.text('Il faut au moins 15 caractères.'), findsOneWidget);
    await tester.enterText(find.byKey(const Key('next')), 'le dernier métro quitte la gare');
    await tester.enterText(find.byKey(const Key('again')), 'le dernier métro quitte la garde');
    await app.tapText('Enregistrer le mot de passe');
    expect(find.text('Les deux saisies sont différentes.'), findsOneWidget);
    expect(app.server.asked('POST /api/mobile/session/password'), isEmpty);
    await tester.enterText(find.byKey(const Key('again')), 'le dernier métro quitte la gare');
    await app.tapText('Enregistrer le mot de passe');
    expect(app.server.asked('POST /api/mobile/session/password').single.body, {
      'currentPassword': 'provisoire',
      'newPassword': 'le dernier métro quitte la gare',
    });
    expect(find.text('Commencer le service'), findsOneWidget);
    await app.close();
  });

  // ---------------------------------------------------------------- contrôle

  testWidgets('une carte approchée reçoit la réponse du serveur, puis la suivante la remplace', (tester) async {
    final app = await open(tester);
    await app.present(good);
    expect(find.text('En règle'), findsOneWidget);
    expect(find.text('Tarif réduit : demandez le justificatif.'), findsOneWidget);
    final sent = app.server.asked(ControleHarness.checks).single.body!;
    expect(
      (sent['cardUid'], sent['lineCode'], sent['sectionCode'], sent.containsKey('occurredAt')),
      (good, '4', 'BARDO', false),
    );

    await app.present(ended);
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(find.text('En règle'), findsNothing);
    await app.tapText('Carte suivante');
    expect(find.text('Approchez une carte'), findsOneWidget);
    await app.close();
  });

  testWidgets('la même carte restée contre le téléphone n’est contrôlée qu’une fois', (tester) async {
    final app = await open(tester);
    app.reader
      ..present(good)
      ..present(good);
    await app.settle();
    await app.present(good);
    expect(app.server.asked(ControleHarness.checks), hasLength(1));
    await app.close();
  });

  testWidgets('sans réseau, une carte n’est jamais déclarée en règle', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    expect(find.text('À vérifier'), findsOneWidget);
    expect(find.text('En règle'), findsNothing);
    expect(find.text('1 en attente'), findsOneWidget);
    await app.present(blocked);
    expect(find.text('Carte bloquée'), findsOneWidget);

    // Le réseau revient pendant que la réponse est affichée : elle se corrige seule.
    await app.present(ended);
    expect(find.text('À vérifier'), findsOneWidget);
    app.server
      ..online = true
      ..now = app.server.now.add(const Duration(minutes: 1));
    await app.flush();
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(
      app.server
          .asked(ControleHarness.checks)
          .every((check) => check.body!['occurredAt'] == '2026-12-23T09:12:00.000Z'),
      isTrue,
    );
    await app.close();
  });

  testWidgets('l’application tuée sans réseau garde ses contrôles et les envoie au retour', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    await app.tapText('Carte suivante');
    // Pas de fermeture propre : une autre application repart de la même mémoire.
    app.server.online = true;
    await app.start();
    await app.settle();
    expect(app.server.asked(ControleHarness.checks), hasLength(1));
    await app.tapText('Ma journée');
    expect(find.text('Contrôles faits sans réseau'), findsOneWidget);
    expect(find.text('En attente d’envoi'), findsNothing);
    await app.close();
  });

  testWidgets('un constat part avec le numéro de son contrôle, une seule fois', (tester) async {
    final app = await open(tester);
    await app.present(ended);
    await app.tapText('Faire un constat');
    await tester.enterText(find.byType(TextField).last, 'Titre fini depuis trois jours');
    await app.tapText('Envoyer');
    expect(find.text('Constat envoyé.'), findsOneWidget);
    expect(app.server.asked(ControleHarness.reports).single.body, containsPair('checkId', 100));
    expect(app.server.asked(ControleHarness.reports).single.body, containsPair('kind', 'NO_VALID_TICKET'));
    expect(tester.widget<OutlinedButton>(find.widgetWithText(OutlinedButton, 'Constat fait')).enabled, isFalse);
    await app.close();
  });

  testWidgets('un constat fait sans réseau attend son contrôle', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(blocked);
    await app.tapText('Faire un constat');
    await app.tapText('Envoyer');
    expect(find.textContaining('partira dès que le réseau revient'), findsOneWidget);
    app.server.online = true;
    await app.flush();
    expect(
      [
        for (final request in app.server.received)
          if (request.method == 'POST') request.path,
      ],
      ['/api/inspection/checks', '/api/inspection/reports'],
    );
    await app.close();
  });

  testWidgets('un objet sans contact qui n’est pas une carte est expliqué', (tester) async {
    final app = await open(tester);
    app.reader.presentForeign();
    await app.settle();
    expect(find.textContaining('Ce n’est pas une carte Janus'), findsOneWidget);
    expect(app.server.asked(ControleHarness.checks), isEmpty);
    await app.close();
  });

  testWidgets('le lecteur se tait sur les autres onglets', (tester) async {
    final app = await open(tester);
    await app.tapText('Messages');
    await app.present(good);
    expect(app.server.asked(ControleHarness.checks), isEmpty);
    await app.close();
  });

  testWidgets('le numéro se saisit à la main', (tester) async {
    final app = await open(tester);
    await app.tapText('Saisir le numéro');
    await tester.enterText(find.byType(TextField), '04 A1');
    await app.tapText('Contrôler');
    expect(find.textContaining('de 8 à 20 caractères'), findsOneWidget);
    await tester.enterText(find.byType(TextField), '04 a1 b2 c3 d4 e5 f6');
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await app.settle();
    expect(app.server.asked(ControleHarness.checks).single.body!['cardUid'], good);
    await app.close();
  });

  test('un numéro de carte se normalise, et rien d’autre ne passe', () {
    expect(NumberSheet.normalize(' 04:a1-b2 c3 d4 e5 f6 '), good);
    for (final bad in ['', '04A1', '04A1B2C3D', '04G1B2C3', '04A1B2C3D4E5F604A1B2C3', "04A1B2C3' OR"]) {
      expect(NumberSheet.normalize(bad), isNull, reason: bad);
    }
  });

  // ---------------------------------------------------------------- service

  testWidgets('l’arrêt avance avec la rame, et le lieu survit à un redémarrage', (tester) async {
    final app = await open(tester, onDuty: false);
    await app.tapText('Kheireddine');
    await app.tapText('Bab Saadoun');
    expect(find.text('Arrêt 3 sur 5'), findsOneWidget);
    await app.tap(find.byTooltip('Arrêt suivant'));
    expect(find.text('Bardo'), findsOneWidget);
    await app.start();
    expect(find.text('Bardo'), findsOneWidget);
    await app.present(good);
    expect(app.server.asked(ControleHarness.checks).single.body!['sectionCode'], 'BARDO');
    await app.close();
  });

  testWidgets('sans réseau au démarrage, le réseau du jour est celui du téléphone', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.start();
    expect(find.text('Bardo'), findsOneWidget);
    expect(find.textContaining('Cartes bloquées connues le 23/12/2026 à 10:10'), findsOneWidget);
    await app.tapText('Ma journée');
    expect(find.textContaining('Hors réseau : données du'), findsOneWidget);
    expect(find.text('12'), findsOneWidget);
    await app.close();
  });

  testWidgets('la liste des cartes bloquées ne voyage que si elle a changé', (tester) async {
    final app = await open(tester);
    app.server.use({
      ControleHarness.blocked: (Received request) =>
          request.headers['if-none-match'] == '"v1"' ? const Reply(304) : throw StateError('la liste a voyagé'),
    });
    await tester.pump(const Duration(minutes: 5));
    await app.settle();
    expect(app.server.asked(ControleHarness.blocked), hasLength(2));
    app.server.online = false;
    await app.present(blocked);
    expect(find.text('Carte bloquée'), findsOneWidget);
    await app.close();
  });

  // ---------------------------------------------------------------- signalements et messages

  testWidgets('un incident part avec sa ligne ; « autre » demande une note', (tester) async {
    final app = await open(tester);
    await app.tapText('Signaler');
    await app.tapText('Autre incident');
    await app.tapText('Envoyer');
    expect(find.text('Écrivez une note courte.'), findsOneWidget);
    await tester.enterText(find.byType(TextField).hitTestable(), 'Vitre cassée à côté de la borne');
    await app.tap(find.byType(Switch));
    await app.tapText('Envoyer');
    expect(find.text('Signalement envoyé au responsable.'), findsOneWidget);
    final body = app.server.asked(ControleHarness.reports).single.body!;
    expect(
      (body['kind'], body['lineCode'], body['sectionCode'], body['checkId'], body['note']),
      ('OTHER', '4', null, null, 'Vitre cassée à côté de la borne'),
    );
    await app.close();
  });

  testWidgets('un message nouveau est compté jusqu’à ce qu’il soit lu', (tester) async {
    final app = await open(tester);
    expect(find.text('2'), findsOneWidget);
    await app.tapText('Messages');
    expect(find.text('Nouveau'), findsNWidgets(2));
    expect(find.text('2'), findsNothing);
    await app.start();
    expect(find.byType(Badge).evaluate().map((badge) => (badge.widget as Badge).isLabelVisible), [false]);
    await app.close();
  });

  // ---------------------------------------------------------------- compte

  testWidgets('partir avec des contrôles en attente demande une confirmation', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Se déconnecter');
    expect(find.textContaining('1 contrôle attend le réseau'), findsOneWidget);
    await app.tapText('Rester connecté');
    expect(app.server.asked('POST /api/mobile/session/end'), isEmpty);
    await app.tapText('Se déconnecter');
    await app.tapText('Se déconnecter quand même');
    expect(find.text('Connexion'), findsOneWidget);
    expect(app.outbox.values, hasLength(1), reason: 'le contrôle attend sa prochaine connexion');
    expect(app.documents.values.keys, ['last-login']);
    await app.close();
  });

  testWidgets('une session coupée à distance ramène à la connexion', (tester) async {
    final app = await open(tester);
    app.server.use({ControleHarness.checks: Reply.refusal(401, 'unauthorized')});
    await app.present(good);
    expect(find.text('Votre session est terminée. Connectez-vous de nouveau.'), findsOneWidget);
    expect(find.text('sami.gharbi'), findsOneWidget, reason: 'l’identifiant est proposé');
    expect(app.outbox.values, hasLength(1));
    await app.close();
  });

  testWidgets('un autre appareil se déconnecte d’ici', (tester) async {
    final app = await open(tester);
    app.server.use({'POST /api/account/devices/2/end': null});
    await app.tap(find.byTooltip('Mon compte'));
    expect(find.text('Cet appareil'), findsOneWidget);
    await app.tapText('Déconnecter');
    expect(app.server.asked('POST /api/account/devices/2/end'), hasLength(1));
    expect(find.text('Navigateur web est déconnecté.'), findsOneWidget);
    await app.close();
  });

  // ---------------------------------------------------------------- lisible par tous

  testWidgets('chaque écran se touche, se lit et s’entend', (tester) async {
    final handle = tester.ensureSemantics();
    final app = await open(tester);
    Future<void> check(String screen) async {
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline), reason: screen);
      await expectLater(tester, meetsGuideline(labeledTapTargetGuideline), reason: screen);
      await expectLater(tester, meetsGuideline(textContrastGuideline), reason: screen);
    }

    await check('attente');
    await app.present(good);
    await check('oui');
    await app.present(ended);
    await check('non');
    await app.tapText('Faire un constat');
    await check('constat');
    await app.tapText('Envoyer');
    app.server.online = false;
    await app.present(good);
    await check('à vérifier');
    app.server.online = true;
    for (final tab in ['Ma journée', 'Signaler', 'Messages']) {
      await app.tapText(tab);
      await check(tab);
    }
    await app.tap(find.byTooltip('Mon compte'));
    await check('compte');
    await app.close();
    handle.dispose();
  });

  test('le constat proposé est celui que le contrôle montre', () {
    Inspection of(Verdict verdict, [String reason = '']) => Inspection(
      requestId: 'a',
      cardUid: good,
      place: (line: '4', stop: 'BARDO'),
      at: DateTime.utc(2026, 12, 23),
      verdict: verdict,
      answer: reason.isEmpty
          ? null
          : CheckAnswer(id: 1, checkedAt: DateTime.utc(2026, 12, 23), accepted: false, reason: reason),
    );
    expect(ReportKind.likelyFor(of(Verdict.invalid, 'OUTSIDE_PERIMETER')), ReportKind.wrongLine);
    expect(ReportKind.likelyFor(of(Verdict.invalid, 'NO_SUBSCRIPTION')), ReportKind.noValidTicket);
    expect(ReportKind.likelyFor(of(Verdict.blocked)), ReportKind.noValidTicket);
    // Sans réponse du serveur, on ne peut pas écrire que la personne n'avait pas de titre.
    expect(ReportKind.likelyFor(of(Verdict.unverified)), ReportKind.otherPerson);
  });

  test('les couleurs des lignes gardent leur numéro lisible', () {
    for (final line in planLines) {
      final ground = Color(line.color);
      final ink = JanusColors.inkOn(ground);
      final (light, dark) = (ground.computeLuminance() + 0.05, ink.computeLuminance() + 0.05);
      expect(light > dark ? light / dark : dark / light, greaterThan(4.5), reason: line.code);
    }
    expect(lineColor('red'), lineColor('#4a566f'));
  });
}
