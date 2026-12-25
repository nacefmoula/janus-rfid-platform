import 'dart:async';
import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:janus_controle/data/inspection_repository.dart';
import 'package:janus_controle/ui/app.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/testing.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:material_ui/material_ui.dart';

/// Téléphones sur lesquels chaque écran est vérifié.
enum TestScreen {
  usual(Size(412, 915), 1, 2),
  small(Size(320, 568), 1, 1),
  largeText(Size(412, 915), 1.8, 1),
  hugeText(Size(412, 915), 2, 1),
  lying(Size(800, 360), 1, 1),
  tablet(Size(840, 1180), 1, 1);

  const TestScreen(this.size, this.text, this.density);

  final Size size;
  final double text;

  /// Finesse des images de référence : seule la première sert à juger le dessin de près.
  final double density;
}

/// Toute l'application devant un faux serveur : vrais écrans, vrais dépôts, vraie file d'envoi, clé logicielle.
class ControleHarness {
  ControleHarness(this.tester, {this.simulation = true, this.readerState = ReaderState.ready});

  /// État du lecteur sans contact du téléphone.
  final ReaderState readerState;

  static const String network = 'GET /api/inspection/network';
  static const String checks = 'POST /api/inspection/checks';
  static const String day = 'GET /api/inspection/checks';
  static const String reports = 'POST /api/inspection/reports';
  static const String messages = 'GET /api/inspection/messages';
  static const String passMaterial = 'GET /api/inspection/pass-material';
  static const String passChecks = 'POST /api/inspection/pass-checks';
  static const String blocked = 'GET /api/inspection/blocked-cards';

  final WidgetTester tester;
  final bool simulation;

  /// 23 décembre 2026, 10 h 12 à Tunis.
  final FakeServer server = FakeServer(now: DateTime.utc(2026, 12, 23, 9, 12));
  final MemoryDocuments documents = MemoryDocuments();

  /// La clé du téléphone survit à l'application, comme dans le coffre d'Android.
  final SoftwareKey key = SoftwareKey();
  SessionRepository? _sessions;
  final MemoryOutbox outbox = MemoryOutbox();
  late final _TestReader _simulated = _TestReader(readerState);

  final FakeScanner scanner = FakeScanner();

  /// Serveur qui délivre les titres d'essai.
  final PassMint mint = PassMint();

  /// Ce que l'application a demandé au téléphone : `signal`, `keepScreenOn`…
  final List<(String, Object?)> phone = [];

  /// Le téléphone a un code ou une empreinte.
  bool locked = true;
  MockStreamHandlerEventSink? _network;

  /// Les réponses senties, de la première à la dernière.
  List<PhoneSignal> get felt => [
    for (final (method, arguments) in phone)
      if (method == 'signal')
        PhoneSignal.values.firstWhere((signal) => '${signal.pattern}' == '${(arguments! as Map)['pattern']}'),
  ];
  InspectionRepository? _open;

  InspectionRepository get inspections => _open!;

  /// Réponses d'une journée ordinaire.
  void useDefaults() => server.use({
    'POST /api/mobile/session': {'token': 'jm_1', 'session': session()},
    'POST /api/mobile/session/end': null,
    'GET /api/mobile/session': session(),
    'GET /api/session/demo-accounts': [
      {'login': 'sami.ouni', 'displayName': 'Sami Ouni', 'role': 'INSPECTOR', 'password': 'demo'},
      {'login': 'voyageur.demo', 'displayName': 'Voyageur', 'role': 'TRAVELLER', 'password': 'demo'},
    ],
    'GET /api/account/devices': [
      {
        'id': 1,
        'client': 'CONTROLE',
        'deviceName': 'Samsung SM-A155F',
        'createdAt': '2026-12-23T07:00:00Z',
        'lastSeenAt': '2026-12-23T09:00:00Z',
        'current': true,
      },
      {
        'id': 2,
        'client': 'WEB',
        'deviceName': null,
        'createdAt': '2026-12-22T07:00:00Z',
        'lastSeenAt': '2026-12-22T16:20:00Z',
        'current': false,
      },
    ],
    network: {
      'serviceDay': '2026-12-23',
      'lines': [
        line('1', 'Ligne 1', '#0b6fbf', ['Place de Barcelone', 'Bab Alioua', 'El Ouardia', 'Ben Arous']),
        line('2', 'Ligne 2', '#d92d27', ['République', 'Palestine', 'Mohamed V', 'Ariana']),
        line('3', 'Ligne 3', '#f59a00', ['Tunis Marine', 'République', 'Ibn Khaldoun']),
        line('4', 'Ligne 4', '#0f7b3c', ['Place de Barcelone', 'Habib Thameur', 'Bab Saadoun', 'Bardo', 'Kheireddine']),
        line('5', 'Ligne 5', '#8b46d1', ['Place de Barcelone', 'Bab Saadoun', 'Intilaka']),
        line('6', 'Ligne 6', '#cf2e8a', ['Place de Barcelone', 'Ben Arous', 'El Mourouj 4']),
        line('TGM', 'TGM', '#0b7f7c', ['Tunis Marine', 'La Goulette', 'La Marsa Plage']),
        line('20B', 'Bus 20B', '#3446a8', ['Tunis Marine', 'Gammarth']),
      ],
      'nextHoliday': null,
    },
    messages: [
      {
        'id': 8,
        'text': 'Contrôle renforcé sur la ligne 4 entre 16 h et 19 h.',
        'createdBy': 'rania.sassi',
        'createdAt': '2026-12-23T07:40:00Z',
      },
      {
        'id': 5,
        'text': 'La borne 12 de Bab Saadoun est réparée.',
        'createdBy': 'rania.sassi',
        'createdAt': '2026-12-21T15:05:00Z',
      },
    ],
    blocked: const Reply(
      200,
      {
        'issuedAt': '2026-12-23T09:10:00Z',
        'cards': ['04DEAD00000001'],
      },
      {'etag': '"v1"'},
    ),
    day: dayAnswer(),
    checks: (Received request) => checkAnswer(request.body!),
    reports: {'id': 900, 'category': 'OFFENCE'},
    passMaterial: (Received _) => mint.material(),
    'GET /api/simulator/inspection/cards': [
      {'cardUid': '04A1B2C3D4E5F6', 'situation': 'RUNNING', 'productName': 'Réseau 30 jours'},
      {'cardUid': '04A1B2C3D4E5F7', 'situation': 'ENDED', 'productName': 'Ligne 4, 7 jours'},
      {'cardUid': '04DEAD00000001', 'situation': 'BLOCKED', 'productName': null},
    ],
  });

  static Map<String, Object?> session({String login = 'sami.gharbi', String name = 'Sami Gharbi', String? pending}) => {
    'login': login,
    'displayName': name,
    'client': 'CONTROLE',
    'organizationName': 'Transport du Grand Tunis',
    'pendingStep': pending,
    'expiresAt': '2026-12-23T19:00:00Z',
  };

  static Map<String, Object?> line(String code, String name, String color, List<String> stops) => {
    'code': code,
    'name': name,
    'mode': code == 'TGM' ? 'TRAIN' : 'METRO',
    'color': color,
    'stops': [
      for (final stop in stops) {'code': stop.toUpperCase().replaceAll(' ', '-'), 'name': stop},
    ],
  };

  static Map<String, Object?> dayAnswer({int checked = 12, int accepted = 10, int reports = 1}) => {
    'serviceDay': '2026-12-23',
    'checked': checked,
    'accepted': accepted,
    'reports': reports,
    'items': [
      if (checked > 0) ...[
        {
          'id': 31,
          'checkedAt': '2026-12-23T09:02:00Z',
          'cardEnd': 'EEFF',
          'lineCode': '4',
          'sectionCode': 'BARDO',
          'accepted': false,
          'reason': 'NO_SUBSCRIPTION',
          'reported': true,
        },
        {
          'id': 30,
          'checkedAt': '2026-12-23T08:58:00Z',
          'cardEnd': '21C4',
          'lineCode': '4',
          'sectionCode': 'BAB-SAADOUN',
          'accepted': true,
          'reason': 'ACCEPTED',
          'reported': false,
        },
      ],
    ],
  };

  static Map<String, Object?> checkAnswer(Map<String, Object?> body) {
    final uid = body['cardUid']! as String;
    final accepted = uid.endsWith('F6');
    return {
      'id': 100,
      'checkedAt': '2026-12-23T09:12:00Z',
      'cardUid': uid,
      'lineCode': body['lineCode'],
      'sectionCode': body['sectionCode'],
      'accepted': accepted,
      'reason': accepted
          ? 'ACCEPTED'
          : uid.startsWith('04DEAD')
          ? 'CARD_OPPOSED'
          : 'SUBSCRIPTION_NOT_IN_PERIOD',
      'productName': uid.startsWith('04DEAD') ? null : 'Réseau 30 jours',
      'lastServiceDay': accepted ? '2027-01-08' : '2026-12-20',
      'profileName': accepted ? 'Scolaire' : 'Civil',
      'profileNature': accepted ? 'SCHOOL' : 'CIVIL',
      'lastPassage': accepted ? {'at': '2026-12-23T07:10:00Z', 'lineCode': '4', 'sectionCode': 'HABIB-THAMEUR'} : null,
    };
  }

  /// Ouvre l'application. [signedIn] saute l'écran de connexion, avec une session gardée dans le téléphone.
  Future<void> open({
    TestScreen screen = TestScreen.usual,
    ThemeMode theme = ThemeMode.light,
    bool signedIn = true,
    bool onDuty = true,
  }) async {
    tester.view
      ..physicalSize = screen.size * screen.density
      ..devicePixelRatio = screen.density
      ..padding = FakeViewPadding(top: 28 * screen.density, bottom: 24 * screen.density)
      ..viewPadding = FakeViewPadding(top: 28 * screen.density, bottom: 24 * screen.density);
    tester.platformDispatcher
      ..textScaleFactorTestValue = screen.text
      ..accessibilityFeaturesTestValue = const FakeAccessibilityFeatures(disableAnimations: true);
    addTearDown(tester.view.reset);
    addTearDown(tester.platformDispatcher.clearAllTestValues);
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
      const MethodChannel('janus/phone'),
      (call) async => call.method == 'name' ? 'Samsung SM-A155F' : null,
    );
    if (signedIn) {
      documents.values['session'] = jsonEncode({
        'token': 'jm_1',
        'key': base64UrlOf((await key.publicPoint()).x),
        'session': session(),
      });
      documents.values['last-login'] = 'sami.gharbi';
      if (onDuty) {
        documents.values['place'] = jsonEncode({'line': '4', 'stop': 'BARDO'});
      }
    }
    await start(theme: theme);
  }

  void _mockPhone() {
    tester.binding.defaultBinaryMessenger
      ..setMockMethodCallHandler(const MethodChannel('janus/phone'), (call) async {
        phone.add((call.method, call.arguments));
        return switch (call.method) {
          'name' => 'Samsung SM-A155F',
          'isLocked' => locked,
          _ => null,
        };
      })
      ..setMockStreamHandler(
        const EventChannel('janus/network'),
        MockStreamHandler.inline(
          onListen: (_, events) {
            _network = events;
          },
          onCancel: (_) {
            _network = null;
          },
        ),
      );
  }

  /// Android annonce qu'un réseau est revenu.
  Future<void> networkBack() async {
    _network?.success(true);
    await settle();
  }

  /// Le geste « Retour » d'Android ; faux si l'application se quitterait.
  Future<bool> back() async {
    final stays = await tester.binding.handlePopRoute();
    await settle();
    return stays;
  }

  /// Démarre l'application sur la mémoire du téléphone, comme après l'avoir tuée.
  Future<void> start({ThemeMode theme = ThemeMode.light}) async {
    _mockPhone();
    unawaited(_sessions?.dispose());
    final clock = ServerClock(device: () => server.now);
    final api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
    final sessions = _sessions = SessionRepository(
      app: JanusApp.inspector,
      api: api,
      store: documents,
      key: key,
      clock: clock,
    );
    final repository = _open = InspectionRepository(
      api: api,
      store: documents,
      clock: clock,
      outbox: Outbox(store: outbox, api: api, clock: clock),
      sessions: sessions,
      verifier: const SoftwareVerifier(),
    );
    await tester.pumpWidget(
      ControleApp(
        key: UniqueKey(),
        services: JanusServices(
          environment: JanusEnvironment(server: api.server, simulation: simulation, release: false),
          phone: const Phone(),
          clock: clock,
          api: api,
          documents: documents,
          outbox: outbox,
          sessions: sessions,
          key: key,
          verifier: const SoftwareVerifier(),
        ),
        inspections: repository,
        reader: _simulated,
        scanner: scanner,
        themeMode: theme,
      ),
    );
    await settle();
  }

  /// Laisse finir les demandes et les animations. Les minuteurs périodiques, eux, continuent.
  Future<void> settle() async {
    for (var i = 0; i < 12; i++) {
      await tester.pump(const Duration(milliseconds: 60));
    }
  }

  Future<void> tap(Finder finder) async {
    await tester.ensureVisible(finder);
    await tester.pump();
    await tester.tap(finder);
    await settle();
  }

  /// Touche un texte ; fait défiler l'écran s'il n'est pas encore construit.
  Future<void> tapText(String text) async {
    final target = find.text(text);
    for (var i = 0; i < 40 && target.evaluate().isEmpty; i++) {
      // Couché, l'écran a aussi une barre d'onglets qui défile : ce n'est pas elle qu'on veut.
      final inTab = find.descendant(of: find.byType(IndexedStack), matching: find.byType(Scrollable)).hitTestable();
      final scrollable = inTab.evaluate().isEmpty ? find.byType(Scrollable).hitTestable() : inTab;
      await tester.drag(scrollable.first, const Offset(0, -160));
      await tester.pump();
    }
    await tap(target.last);
  }

  Future<void> present(String card) async {
    _simulated.present(card);
    await settle();
  }

  Future<void> presentForeign() async {
    _simulated.presentForeign();
    await settle();
  }

  /// Le réseau est revenu : la file repart.
  Future<void> flush() async {
    unawaited(inspections.outbox.flush());
    await settle();
  }

  /// À la fin d'un test : ferme l'application et ses minuteurs.
  Future<void> close() async {
    await tester.pumpWidget(const SizedBox());
    unawaited(_sessions?.dispose());
    unawaited(inspections.dispose());
    await tester.pump(const Duration(minutes: 20));
  }
}

/// Lecteur simulé dont l'état se choisit.
class _TestReader extends SimulatedCardReader {
  _TestReader(this._state);

  final ReaderState _state;

  @override
  Future<ReaderState> state() async => _state;
}
