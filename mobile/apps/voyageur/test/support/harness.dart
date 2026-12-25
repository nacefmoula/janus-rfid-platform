import 'dart:async';
import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:janus_core/janus_core.dart';
import 'package:janus_device/janus_device.dart';
import 'package:janus_scanner/testing.dart';
import 'package:janus_testing/janus_testing.dart';
import 'package:janus_voyageur/data/phone_services.dart';
import 'package:janus_voyageur/data/traveller_repository.dart';
import 'package:janus_voyageur/ui/app.dart';
import 'package:janus_voyageur/ui/scope.dart';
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
  final double density;
}

class FakePresence implements Presence {
  PresenceAnswer answer = PresenceAnswer.confirmed;
  int asked = 0;

  @override
  Future<PresenceAnswer> confirm(String reason) async {
    asked++;
    return answer;
  }
}

class FakeNotifier implements Notifier {
  bool allowed = true;
  List<NoticeText> planned = const [];

  @override
  Future<bool> allow() async => allowed;

  @override
  Future<bool> isAllowed() async => allowed;

  @override
  Future<void> clear() async => planned = const [];

  @override
  Future<void> plan(List<NoticeText> notices, {required String channelName}) async => planned = notices;
}

/// Toute l'application devant un faux serveur : vrais écrans, vrais dépôts, clé logicielle.
class VoyageurHarness {
  VoyageurHarness(this.tester, {this.helpPhone = ''});

  final String helpPhone;

  static const String cards = 'GET /api/traveller/cards';
  static const String trips = 'GET /api/traveller/trips';
  static const String network = 'GET /api/traveller/network';
  static const String passes = 'GET /api/traveller/passes';
  static const String losses = 'POST /api/traveller/loss-declarations';

  final WidgetTester tester;

  /// 23 décembre 2026, 10 h 12 à Tunis.
  final FakeServer server = FakeServer(now: DateTime.utc(2026, 12, 23, 9, 12));
  final MemoryDocuments documents = MemoryDocuments();

  /// La clé du téléphone survit à l'application, comme dans le coffre d'Android.
  final SoftwareKey key = SoftwareKey();
  SessionRepository? _sessions;
  SessionRepository get sessions => _sessions!;
  final FakeScanner scanner = FakeScanner();
  final FakePresence presence = FakePresence();
  final FakeNotifier notifier = FakeNotifier();

  /// Serveur qui délivre les titres d'essai.
  final PassMint mint = PassMint();
  final MemoryOutbox outbox = MemoryOutbox();

  /// Ce que l'application a demandé au téléphone : `openSettings`, `dial`…
  final List<(String, Object?)> phone = [];

  /// Le téléphone a un code ou une empreinte.
  bool locked = true;

  void useDefaults() => server.use({
    'POST /api/mobile/session': {'token': 'jm_1', 'session': session()},
    'POST /api/mobile/session/end': null,
    'GET /api/mobile/session': session(),
    'GET /api/session/demo-accounts': const <Object>[],
    'GET /api/account/devices': [
      {
        'id': 1,
        'client': 'VOYAGEUR',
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
    cards: myCards(),
    trips: {
      'asOf': '2026-12-23T09:12:00Z',
      'trips': [
        trip('2026-12-23T07:10:00Z', '2026-12-23', '4', 'HABIB-THAMEUR'),
        trip('2026-12-22T16:10:00Z', '2026-12-22', 'TGM', 'LA-GOULETTE'),
        trip('2026-12-22T07:05:00Z', '2026-12-22', '4', 'PLACE-DE-BARCELONE'),
      ],
    },
    network: {
      'serviceDay': '2026-12-23',
      'lines': [
        line('1', '#0b6fbf', ['Place de Barcelone', 'Bab Alioua', 'El Ouardia', 'Ben Arous']),
        line('2', '#d92d27', ['République', 'Palestine', 'Mohamed V', 'Ariana']),
        line('4', '#0f7b3c', ['Place de Barcelone', 'Habib Thameur', 'Bab Saadoun', 'Bardo', 'Kheireddine']),
        line('TGM', '#0b7f7c', ['Tunis Marine', 'La Goulette', 'La Marsa Plage']),
        line('20B', '#3446a8', ['Tunis Marine', 'Gammarth']),
      ],
      'nextHoliday': {'day': '2027-01-01', 'name': 'Jour de l’An'},
    },
    passes: const <Object>[],
    losses: const {'cardUid': '04E5D8EB8A8B7A'},
  });

  static Map<String, Object?> session({String login = 'voyageur-42', String? pending}) => {
    'login': login,
    'displayName': 'Amira Trabelsi',
    'client': 'VOYAGEUR',
    'organizationName': 'Transport du Grand Tunis',
    'pendingStep': pending,
    'expiresAt': '2027-01-22T09:12:00Z',
  };

  static Map<String, Object?> trip(String at, String day, String line, String stop) => {
    'at': at,
    'serviceDay': day,
    'lineCode': line,
    'sectionCode': stop,
    'cardEnd': '8B7A',
  };

  static Map<String, Object?> line(String code, String color, List<String> stops) => {
    'code': code,
    'name': 'Ligne $code',
    'mode': code == 'TGM'
        ? 'TRAIN'
        : code.length > 2
        ? 'BUS'
        : 'METRO',
    'color': color,
    'stops': [
      for (final stop in stops) {'code': stop.toUpperCase().replaceAll(' ', '-'), 'name': stop},
    ],
  };

  static Map<String, Object?> contract(String name, String first, String last, {List<String> lines = const []}) => {
    'slot': 1,
    'productCode': 'X',
    'productName': name,
    'wholeNetwork': lines.isEmpty,
    'lines': lines,
    'firstServiceDay': first,
    'lastServiceDay': last,
  };

  static Map<String, Object?> card({
    String uid = '04E5D8EB8A8B7A',
    String state = 'USABLE',
    String nature = 'SCHOOL',
    List<Object?>? contracts,
    String? replacedBy,
    String? fareEnd = '2027-09-15',
    String? cardEnd = '2031-10-01',
  }) => {
    'cardUid': uid,
    'state': state,
    'declaredAt': state == 'LOST' || state == 'STOLEN' ? '2026-12-23T08:00:00Z' : null,
    'replacedBy': replacedBy,
    'profileCode': 'P',
    'profileName': nature == 'CIVIL' ? 'Plein tarif' : 'Scolaire',
    'profileNature': nature,
    'profileLastServiceDay': fareEnd,
    'cardLastServiceDay': cardEnd,
    'contracts':
        contracts ??
        [
          contract('Réseau 30 jours', '2026-12-10', '2027-01-08'),
          contract('Ligne 4, 30 jours', '2026-11-01', '2026-11-30', lines: ['4']),
        ],
  };

  static Map<String, Object?> myCards({String? firstName = 'Amira', List<Object?>? cards}) => {
    'serviceDay': '2026-12-23',
    'firstName': firstName,
    'cards': cards ?? [card()],
  };

  Future<void> open({
    TestScreen screen = TestScreen.usual,
    ThemeMode theme = ThemeMode.light,
    bool signedIn = true,
    String language = 'fr',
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
    documents.values['language'] = language;
    if (signedIn) {
      documents.values['session'] = jsonEncode({
        'token': 'jm_1',
        'key': base64UrlOf((await key.publicPoint()).x),
        'session': session(),
      });
      documents.values['last-login'] = 'voyageur-42';
    }
    await start(theme: theme);
  }

  /// Démarre l'application sur la mémoire du téléphone, comme après l'avoir tuée.
  Future<void> start({ThemeMode theme = ThemeMode.light}) async {
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('janus/phone'), (call) async {
      phone.add((call.method, call.arguments));
      return switch (call.method) {
        'name' => 'Samsung SM-A155F',
        'isLocked' => locked,
        _ => null,
      };
    });
    final clock = ServerClock(device: () => server.now);
    final api = server.api(clock: clock, key: key, fallbackKey: SoftwareKey.new);
    final services = JanusServices(
      environment: JanusEnvironment(server: api.server, helpPhone: helpPhone, release: false),
      phone: const Phone(),
      clock: clock,
      api: api,
      documents: documents,
      outbox: outbox,
      sessions: SessionRepository(app: JanusApp.traveller, api: api, store: documents, key: key, clock: clock),
      key: key,
      verifier: const SoftwareVerifier(),
    );
    addTearDown(services.sessions.dispose);
    // Les images de la carte se décodent pour de vrai : l'horloge des tests ne les attend pas.
    await tester.runAsync(() async {
      final binding = TestWidgetsFlutterBinding.instance;
      await tester.pumpWidget(const SizedBox());
      unawaited(_sessions?.dispose());
      _sessions = services.sessions;
      for (final family in ['civil', 'sco', 'uni', 'grat']) {
        await precacheImage(AssetImage('assets/cards/card-$family.webp'), binding.rootElement!);
      }
    });
    await tester.pumpWidget(
      VoyageurApp(
        key: UniqueKey(),
        traveller: Traveller(
          repository: TravellerRepository(
            api: api,
            store: documents,
            clock: clock,
            owner: () => services.sessions.session?.login,
          ),
          services: services,
          scanner: scanner,
          presence: presence,
          notifier: notifier,
        ),
        themeMode: theme,
      ),
    );
    await settle();
  }

  /// Le geste « Retour » d'Android ; faux si l'application se quitterait.
  Future<bool> back() async {
    final stays = await tester.binding.handlePopRoute();
    await settle();
    return stays;
  }

  /// Tire l'écran vers le bas pour relire.
  Future<void> pullDown() async {
    unawaited(tester.state<RefreshIndicatorState>(find.byType(RefreshIndicator).hitTestable().first).show());
    await settle();
    await settle();
  }

  Future<void> settle() async {
    for (var i = 0; i < 14; i++) {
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
}
