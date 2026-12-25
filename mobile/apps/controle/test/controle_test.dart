import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:janus_controle/data/inspection.dart';
import 'package:janus_controle/ui/check_screen.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/janus_scanner.dart';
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
      ('wrong_application', 'une autre application Janus'),
      ('organization_suspended', 'est suspendue'),
      ('temporary_password_expired', 'n’est plus valable'),
    ]) {
      app.server.use({'POST /api/mobile/session': Reply.refusal(401, code)});
      await app.tapText('Entrer');
      expect(find.textContaining(text), findsOneWidget, reason: code);
    }
    app.server.online = false;
    await app.tapText('Entrer');
    expect(find.textContaining('Pas de connexion'), findsOneWidget);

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
    expect(find.text('Demandez le justificatif\u00a0: tarif Scolaire.'), findsOneWidget);
    expect(find.text('La personne peut voyager.'), findsNothing);
    final sent = app.server.asked(ControleHarness.checks).single.body!;
    expect(
      (sent['cardUid'], sent['lineCode'], sent['sectionCode'], sent['source'], sent.containsKey('occurredAt')),
      (good, '4', 'BARDO', 'READER', false),
    );

    await app.present(ended);
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(find.text('Abonnement fini le 20 décembre 2026.'), findsOneWidget);
    expect(find.text('En règle'), findsNothing);
    await app.tapText('Carte suivante');
    expect(find.text('Approchez une carte'), findsOneWidget);
    await app.tapText('Contrôle précédent');
    expect(find.text('Pas en règle'), findsOneWidget);
    // Bloquée : le même mot, avec ou sans réseau.
    await app.present(blocked);
    expect(find.text('Carte bloquée'), findsOneWidget);
    expect(app.felt, [PhoneSignal.proof, PhoneSignal.no, PhoneSignal.no]);
    await app.close();
  });

  testWidgets('la même carte restée contre le téléphone n’est contrôlée qu’une fois', (tester) async {
    final app = await open(tester);
    await app.present(good);
    await app.present(good);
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
    expect(find.text('Hors réseau · 1'), findsOneWidget);
    expect(app.felt.last, PhoneSignal.check);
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
          .every((check) => check.body!['occurredAt'] == '2026-12-23T09:12:00.000Z' && check.body!['deferred'] == true),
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
    expect(find.text('Faits sans réseau'), findsOneWidget);
    expect(find.textContaining('En attente d’envoi'), findsNothing);
    await app.close();
  });

  testWidgets('une carte bloquée contrôlée sans réseau n’attend plus rien une fois reçue', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(blocked);
    await app.tapText('Carte suivante');
    await app.tapText('Ma journée');
    expect(find.textContaining('En attente d’envoi'), findsOneWidget);
    app.server.online = true;
    await app.networkBack();
    await app.settle();
    expect(find.text('Faits sans réseau'), findsOneWidget);
    expect(find.textContaining('En attente d’envoi'), findsNothing);
    expect(find.textContaining('perdue ou volée'), findsOneWidget);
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
    // Sans réponse du serveur, l'application ne devine pas le motif : le contrôleur choisit.
    expect(find.text('Choisissez un motif.'), findsOneWidget);
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Envoyer')).enabled, isFalse);
    await app.tapText('Carte ou titre d’une autre personne');
    await app.tapText('Envoyer');
    expect(find.text('Constat gardé. Il partira avec le réseau.'), findsOneWidget);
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
    await app.presentForeign();
    expect(find.text('Ce n’est pas une carte Janus'), findsOneWidget);
    await tester.pump(const Duration(seconds: 4));
    await app.settle();
    expect(find.text('Approchez une carte'), findsOneWidget);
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
    final body = app.server.asked(ControleHarness.checks).single.body!;
    expect((body['cardUid'], body['source']), (good, 'TYPED'));
    expect(find.textContaining('Vérifiez qu’il est bien celui de la carte'), findsOneWidget);
    await app.close();
  });

  test('un numéro de carte se normalise, et rien d’autre ne passe', () {
    expect(NumberSheet.normalize(' 04:a1-b2 c3 d4 e5 f6 '), good);
    for (final bad in ['', '04A1', '04A1B2C3D', '04G1B2C3', '04A1B2C3D4E5F604A1B2C3', "04A1B2C3' OR"]) {
      expect(NumberSheet.normalize(bad), isNull, reason: bad);
    }
  });

  // ---------------------------------------------------------------- réseau faible

  /// Le serveur répond, mais après [wait].
  void slow(ControleHarness app, Duration wait) => app.server.use({
    ControleHarness.checks: (Received request) async {
      await Future<void>.delayed(wait);
      return ControleHarness.checkAnswer(request.body!);
    },
  });

  testWidgets('une carte bloquée connue est signalée tout de suite, même si le réseau traîne', (tester) async {
    final app = await open(tester);
    slow(app, const Duration(seconds: 30));
    await app.present(blocked);
    expect(find.text('Carte bloquée'), findsOneWidget);
    expect(app.felt, [PhoneSignal.no]);
    await app.close();
    expect(app.server.asked(ControleHarness.checks), hasLength(1), reason: 'fermée, la file n’envoie plus rien');
  });

  testWidgets('au bout d’une seconde et demie l’écran dit « à vérifier », puis la réponse le corrige', (tester) async {
    final app = await open(tester);
    slow(app, const Duration(seconds: 4));
    await app.present(good);
    expect(find.text('Contrôle en cours…'), findsOneWidget);
    await tester.pump(const Duration(seconds: 1));
    await app.settle();
    expect(find.text('À vérifier'), findsOneWidget);
    expect(find.textContaining('Le réseau est lent'), findsOneWidget);
    await tester.pump(const Duration(seconds: 3));
    await app.settle();
    expect(find.text('En règle'), findsOneWidget);
    expect(app.felt, [PhoneSignal.check, PhoneSignal.proof]);
    await app.close();
  });

  testWidgets('la carte suivante n’attend pas la précédente, et l’écran parle toujours de la dernière', (tester) async {
    final app = await open(tester);
    slow(app, const Duration(seconds: 3));
    await app.present(good);
    await app.present(ended);
    for (var i = 0; i < 40; i++) {
      await tester.pump(const Duration(milliseconds: 100));
      expect(find.text('En règle'), findsNothing, reason: 'réponse de la personne précédente');
    }
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(app.server.asked(ControleHarness.checks), hasLength(2), reason: 'les deux contrôles sont enregistrés');
    await app.close();
  });

  testWidgets('une réponse d’un serveur plus récent ne bloque pas le lecteur', (tester) async {
    final app = await open(tester);
    app.server.use({
      ControleHarness.checks: (Received request) =>
          ControleHarness.checkAnswer(request.body!)
            ..['lastPassage'] = {'at': '2026-12-23T07:10:00Z', 'lineCode': '4', 'sectionCode': null},
    });
    await app.present(good);
    expect(find.text('À vérifier'), findsOneWidget);
    expect(find.textContaining('Mettez-la à jour'), findsOneWidget);
    app.useDefaults();
    await app.present(ended);
    expect(find.text('Pas en règle'), findsOneWidget);
    await app.close();
  });

  testWidgets('le réseau revient : la file part seule, et « Hors réseau » disparaît', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    expect(find.textContaining('Hors réseau'), findsWidgets);
    app.server.online = true;
    await app.networkBack();
    expect(app.inspections.outbox.waiting, 0);
    expect(find.textContaining('Hors réseau'), findsNothing);
    await app.close();
  });

  testWidgets('« Envoyer maintenant » dit ce qui se passe', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    await app.tapText('Ma journée');
    expect(find.textContaining('Ouvrez-la avant 72 heures'), findsOneWidget);
    await app.tapText('Envoyer maintenant');
    expect(find.textContaining('Toujours pas de réseau'), findsOneWidget);
    app.server.online = true;
    await app.tapText('Envoyer maintenant');
    expect(find.textContaining('Ouvrez-la avant 72 heures'), findsNothing);
    await app.close();
  });

  testWidgets('trente contrôles envoyés à la suite ne relisent la journée que quelques fois', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    for (var i = 0; i < 30; i++) {
      await app.inspections.check('04A1B2C3D4E5${10 + i}', (line: '4', stop: 'BARDO'));
    }
    await app.tapText('Ma journée');
    app.server.online = true;
    final before = app.server.asked(ControleHarness.day).length;
    await app.networkBack();
    for (var i = 0; i < 100; i++) {
      await tester.pump(const Duration(milliseconds: 50));
    }
    expect(app.server.asked(ControleHarness.checks), hasLength(30));
    expect(app.server.asked(ControleHarness.day).length - before, lessThan(4));
    await app.close();
  });

  testWidgets('un réseau piégé se dit, et ne passe pas pour une absence de réseau', (tester) async {
    final app = await open(tester);
    app.server.trusted = false;
    await tester.pump(const Duration(minutes: 5));
    await app.settle();
    expect(find.textContaining('Ce réseau n’est pas sûr'), findsOneWidget);
    await app.close();
  });

  // ---------------------------------------------------------------- constat

  testWidgets('un objet qui passe pendant l’écriture d’un constat n’efface rien', (tester) async {
    final app = await open(tester);
    await app.present(ended);
    await app.tapText('Faire un constat');
    await tester.enterText(find.byType(TextField).last, 'Titre fini');
    await app.presentForeign();
    await app.present(good);
    expect(find.text('Titre fini'), findsOneWidget);
    await app.tapText('Annuler');
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(app.server.asked(ControleHarness.checks), hasLength(1));
    await app.close();
  });

  testWidgets('un constat oublié se fait plus tard, depuis la journée', (tester) async {
    final app = await open(tester);
    await app.tapText('Ma journée');
    await app.tapText('En règle');
    expect(find.text('Contrôle de 09:58'), findsOneWidget);
    await app.tapText('Faire un constat');
    expect(find.text('Pas de titre valable'), findsNothing, reason: 'le titre était valable');
    await app.tapText('Carte ou titre d’une autre personne');
    await app.tapText('Envoyer');
    expect(app.server.asked(ControleHarness.reports).single.body, containsPair('checkId', 30));
    expect(find.text('Constat fait'), findsOneWidget);
    await app.tapText('Retour');
    await app.tapText('Il n’y a pas d’abonnement sur cette carte.');
    expect(find.text('Constat fait'), findsOneWidget, reason: 'déjà fait, d’après le serveur');
    await app.close();
  });

  testWidgets('un constat en cours d’écriture reste à son auteur quand la session s’arrête', (tester) async {
    final app = await open(tester);
    await app.present(ended);
    final inspection = app.inspections.recent.single;
    app.server.use({ControleHarness.network: Reply.refusal(401, 'session_ended')});
    await app.tapText('Faire un constat');
    await tester.pump(const Duration(minutes: 5));
    await app.settle();
    expect(find.text('Connexion'), findsOneWidget);
    expect(find.text('Envoyer'), findsNothing, reason: 'rien de la personne précédente ne reste devant la suivante');
    // Le dernier appui était déjà parti : l'envoi porte quand même le bon nom.
    final item = await app.inspections.reportOffence(inspection, ReportKind.noValidTicket, null);
    expect((item.owner, item.state), ('sami.gharbi', SendState.waiting));
    await app.close();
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
    expect(find.textContaining('Liste des cartes bloquées reçue le 23/12/2026 à 10:10'), findsOneWidget);
    await app.tapText('Ma journée');
    expect(find.textContaining('Hors réseau\u00a0: données du'), findsOneWidget);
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

  testWidgets('toucher le lieu propose les arrêts, sans finir le service', (tester) async {
    final app = await open(tester);
    await app.tapText('Bardo');
    expect(find.text('Où êtes-vous\u00a0?'), findsOneWidget);
    await app.tapText('Habib Thameur');
    expect(find.text('Arrêt 2 sur 5'), findsOneWidget);
    await app.tapText('Habib Thameur');
    await app.tapText('Changer de ligne');
    expect(find.text('Commencer le service'), findsOneWidget);
    await app.close();
  });

  testWidgets('« Retour » remonte d’un pas, et ne quitte qu’à la fin', (tester) async {
    final app = await open(tester);
    await app.present(good);
    expect(await app.back(), isTrue);
    expect(find.text('Approchez une carte'), findsOneWidget);
    await app.tapText('Messages');
    expect(await app.back(), isTrue);
    expect(find.text('Approchez une carte').hitTestable(), findsOneWidget);
    expect(await app.back(), isFalse, reason: 'plus rien à fermer : Android quitte l’application');
    await app.close();
  });

  testWidgets('l’écran reste allumé pendant le contrôle, puis se repose', (tester) async {
    final app = await open(tester);
    List<Object?> light() => [
      for (final (method, on) in app.phone)
        if (method == 'keepScreenOn') on,
    ];
    expect(light(), [true]);
    await app.tapText('Messages');
    expect(light(), [true, false]);
    await app.tapText('Contrôler');
    await tester.pump(const Duration(minutes: 11));
    expect(light(), [true, false, true, false]);
    await app.present(good);
    expect(light().last, isTrue);
    await app.close();
  });

  testWidgets('le son se coupe, et reste coupé', (tester) async {
    final app = await open(tester);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Son à chaque contrôle');
    await app.back();
    await app.start();
    await app.present(good);
    final signal = app.phone.lastWhere((call) => call.$1 == 'signal').$2! as Map;
    expect(signal['tone'], isNull);
    await app.close();
  });

  testWidgets('derrière une autre application, plus rien n’est demandé', (tester) async {
    final app = await open(tester);
    void go(List<AppLifecycleState> states) => states.forEach(tester.binding.handleAppLifecycleStateChanged);
    app.server.use({
      ControleHarness.network: (Received _) async {
        await Future<void>.delayed(const Duration(seconds: 3));
        return Reply.refusal(503, 'service_busy');
      },
    });
    const away = [AppLifecycleState.inactive, AppLifecycleState.hidden, AppLifecycleState.paused];
    const back = [AppLifecycleState.hidden, AppLifecycleState.inactive, AppLifecycleState.resumed];
    go([...away, ...back]);
    await tester.pump(const Duration(milliseconds: 500));
    go(away);
    await tester.pump(const Duration(seconds: 5));
    final before = app.server.asked(ControleHarness.network).length;
    await tester.pump(const Duration(minutes: 11));
    expect(app.server.asked(ControleHarness.network).length, before);
    go(back);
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
    expect(find.byType(Badge), findsNothing);
    await app.close();
  });

  // ---------------------------------------------------------------- compte

  testWidgets('partir avec des contrôles en attente demande une confirmation', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    await app.tap(find.byTooltip('Mon compte'));
    await app.tapText('Se déconnecter');
    expect(find.textContaining('1 envoi attend le réseau'), findsOneWidget);
    await app.tapText('Rester');
    expect(app.server.asked('POST /api/mobile/session/end'), isEmpty);
    await app.tapText('Se déconnecter');
    await app.tapText('Se déconnecter');
    expect(find.text('Connexion'), findsOneWidget);
    expect(app.outbox.values, hasLength(1), reason: 'le contrôle attend sa prochaine connexion');
    expect(app.documents.values.keys, unorderedEquals(['last-login', 'clock']));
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

  testWidgets('dix heures sont la limite, même sans réseau et sans redémarrer', (tester) async {
    final app = await open(tester);
    app.server
      ..online = false
      ..now = app.server.now.add(const Duration(hours: 14));
    await tester.pump(const Duration(hours: 1));
    await app.settle();
    expect(find.text('Connexion'), findsOneWidget);
    await app.close();
  });

  testWidgets('un téléphone sans verrouillage n’ouvre rien', (tester) async {
    final app = ControleHarness(tester)
      ..useDefaults()
      ..locked = false;
    await app.open();
    expect(find.text('Verrouillez d’abord ce téléphone'), findsOneWidget);
    expect(find.text('Bardo'), findsNothing);
    await app.tapText('Ouvrir les réglages');
    expect(app.phone, contains(('openSettings', 'lock')));
    app.locked = true;
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await app.settle();
    expect(find.text('Bardo'), findsOneWidget);
    await app.close();
  });

  testWidgets('un coffre occupé au démarrage se dit, et se relit', (tester) async {
    final app = ControleHarness(tester)..useDefaults();
    await app.open();
    app.documents.busy = true;
    await app.start();
    expect(find.textContaining('n’a pas pu ouvrir la mémoire protégée'), findsOneWidget);
    app.documents.busy = false;
    await app.tapText('Réessayer');
    expect(find.text('Bardo'), findsOneWidget);
    await app.close();
  });

  testWidgets('un mot de passe refait ailleurs garde les contrôles en attente', (tester) async {
    final app = await open(tester);
    app.server.online = false;
    await app.present(good);
    app.server
      ..online = true
      ..use({
        ControleHarness.network: Reply.refusal(401, 'access_reset'),
        ControleHarness.checks: (Received request) => request.headers['authorization'] == 'DPoP jm_1'
            ? Reply.refusal(401, 'access_reset')
            : Reply.refusal(403, 'password_change_required'),
        'POST /api/mobile/session': {
          'token': 'jm_2',
          'session': ControleHarness.session(pending: 'password_change_required'),
        },
      });
    await app.networkBack();
    expect(find.textContaining('Votre accès a été refait'), findsOneWidget);
    await tester.enterText(find.byKey(const Key('password')), 'provisoire');
    await app.tapText('Entrer');
    await tester.pump(const Duration(seconds: 160));
    expect([for (final item in await app.outbox.all()) (item.state, item.error)], [(SendState.waiting, null)]);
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

  test('un motif n’est proposé que si le serveur l’a montré', () {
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
    expect(ReportKind.shownBy(of(Verdict.invalid, 'OUTSIDE_PERIMETER')), ReportKind.wrongLine);
    expect(ReportKind.shownBy(of(Verdict.invalid, 'NO_SUBSCRIPTION')), ReportKind.noValidTicket);
    expect(ReportKind.shownBy(of(Verdict.invalid, 'PROFILE_EXPIRED')), ReportKind.missingDocument);
    for (final verdict in [Verdict.blocked, Verdict.unverified, Verdict.valid]) {
      expect(ReportKind.shownBy(of(verdict)), isNull);
    }
    expect(ReportKind.possibleFor(of(Verdict.valid)), [ReportKind.otherPerson, ReportKind.missingDocument]);
    expect(ReportKind.possibleFor(of(Verdict.unverified)), hasLength(4));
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

  // ---------------------------------------------------------------- titre numérique

  /// Le serveur redit la réponse du téléphone, et peut montrer la photo.
  Map<String, Object?> passAnswer(Map<String, Object?> body, {String reason = 'VALID', bool shared = false}) => {
    'id': 500,
    'checkedAt': '2026-12-23T09:12:00Z',
    'accepted': reason == 'VALID',
    'reason': reason,
    'passId': 42,
    'displayName': 'أميرة ط.',
    'birthYear': 2004,
    'profileNature': 'UNIVERSITY',
    'kind': 'MOBILE',
    'firstServiceDay': '2026-12-22',
    'lastServiceDay': '2026-12-28',
    'shared': shared,
    'hasPhoto': false,
  };

  testWidgets('un titre se contrôle sans réseau, et sa réponse part ensuite', (tester) async {
    final app = await open(tester);
    final traveller = SoftwareKey();
    final ticket = await app.mint.ticket(phone: traveller);
    app.server.online = false;
    app.scanner.text = await presentPass(ticket, app.server.now, traveller);
    await app.tapText('Scanner un titre');
    expect(find.text('En règle'), findsOneWidget);
    expect(find.text('أميرة ط.'), findsOneWidget);
    expect(find.textContaining('la photo ne s’affiche pas'), findsOneWidget);
    expect(app.felt.last, PhoneSignal.yes);

    // La même copie, une minute plus tard : trop vieille, et déjà vue.
    app.server.now = app.server.now.add(const Duration(minutes: 1));
    await app.tapText('Titre suivant');
    expect(find.text('Pas en règle'), findsOneWidget);
    expect(find.textContaining('comme une capture d’écran'), findsOneWidget);
    expect(find.textContaining('déjà contrôlé ce titre'), findsOneWidget);
    expect(app.felt.last, PhoneSignal.no);

    app.server
      ..online = true
      ..use({ControleHarness.passChecks: (Received request) => passAnswer(request.body!)});
    await app.flush();
    final sent = app.server.asked(ControleHarness.passChecks).map((request) => request.body!).toList();
    expect(sent, hasLength(2));
    expect(sent.first, containsPair('deferred', true));
    expect(sent.first, containsPair('occurredAt', '2026-12-23T09:12:00.000Z'));
    await app.close();
  });

  testWidgets('chaque titre refusé dit pourquoi, et un texte fabriqué ne montre aucun nom', (tester) async {
    final app = await open(tester);
    app.server.use({
      ControleHarness.passMaterial: (Received _) => app.mint.material(blocked: ['BBBBBBBBBBBBBBBB']),
    });
    await app.inspections.refreshPasses();
    app.server.online = false;
    final traveller = SoftwareKey();
    final good = await app.mint.ticket(phone: traveller);
    for (final (code, text) in [
      (good, 'c’est une copie'),
      (await presentPass(good.replaceFirst('|2004|', '|1999|'), app.server.now, traveller), 'fabriqué ou modifié'),
      (await app.mint.ticket(credential: 'BBBBBBBBBBBBBBBB'), 'a été bloqué'),
      (await app.mint.ticket(perimeter: 'TGM:LA-GOULETTE'), 'ne comprend pas cette ligne'),
      ('JP1|DEMO', 'abîmé ou incomplet'),
    ]) {
      app.scanner.text = code;
      await app.tapText(find.text('Titre suivant').evaluate().isEmpty ? 'Scanner un titre' : 'Titre suivant');
      expect(find.textContaining(text), findsOneWidget, reason: text);
      if (text.contains('fabriqué') || text.contains('abîmé')) {
        expect(find.text('أميرة ط.'), findsNothing);
      }
    }
    await app.close();
  });

  testWidgets('la réponse du serveur remplace celle du téléphone, et un constat la suit', (tester) async {
    final app = await open(tester);
    app.server.use({
      ControleHarness.passChecks: (Received request) => passAnswer(request.body!, reason: 'BLOCKED', shared: true),
    });
    app.scanner.text = await app.mint.ticket();
    await app.tapText('Scanner un titre');
    expect(find.text('Titre bloqué'), findsOneWidget);
    expect(find.textContaining('sur une autre ligne'), findsOneWidget);
    await app.tapText('Faire un constat');
    await app.tapText('Carte ou titre d’une autre personne');
    await app.tapText('Envoyer');
    final report = app.server.asked(ControleHarness.reports).single.body!;
    expect((report['passCheckId'], report.containsKey('checkId'), report['kind']), (500, false, 'OTHER_PERSON'));
    expect(find.text('Constat fait'), findsOneWidget);
    await app.close();
  });

  testWidgets('sans rien pour vérifier, un titre reste à vérifier ; sans appareil photo, l’écran le dit', (
    tester,
  ) async {
    final app = await open(tester);
    app.scanner.problem = const ScanUnavailable(refused: true);
    await app.tapText('Scanner un titre');
    expect(find.textContaining('Permettez l’appareil photo'), findsOneWidget);
    await app.tapText('Ouvrir les réglages');
    expect(app.phone.last, ('openSettings', 'application'));
    await app.close();

    final fresh = ControleHarness(tester)..useDefaults();
    fresh.server.use({ControleHarness.passMaterial: Reply.refusal(503, 'unavailable')});
    await fresh.open();
    fresh.server.online = false;
    fresh.scanner.text = await fresh.mint.ticket();
    await fresh.tapText('Scanner un titre');
    expect(find.text('À vérifier'), findsOneWidget);
    expect(find.textContaining('n’a pas encore reçu'), findsOneWidget);
    await fresh.close();
  });

  testWidgets('avec une liste de plus de deux jours, une feuille imprimée est à vérifier ; un téléphone, non', (
    tester,
  ) async {
    final app = ControleHarness(tester)..useDefaults();
    app.server.use({ControleHarness.passMaterial: Reply.refusal(503, 'unavailable')});
    app.documents.values['pass-material'] = jsonEncode({
      'at': '2026-12-21T09:00:00Z',
      'tag': null,
      'material': await app.mint.material(),
    });
    await app.open();
    app.server.online = false;
    app.scanner.text = await app.mint.ticket();
    await app.tapText('Scanner un titre');
    expect(find.text('À vérifier'), findsOneWidget);
    expect(find.textContaining('la liste des titres bloqués depuis deux jours'), findsOneWidget);
    final traveller = SoftwareKey();
    app.scanner.text = await presentPass(
      await app.mint.ticket(phone: traveller, passId: 43),
      app.server.now,
      traveller,
    );
    await app.tapText('Titre suivant');
    expect(find.text('En règle'), findsOneWidget);
    await app.close();
  });
}
