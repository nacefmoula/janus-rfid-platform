import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:janus_scanner/janus_scanner.dart';

void main() {
  const texts = (title: 't', hint: 'h', wrong: 'w', close: 'c');

  test('un accès Janus se lit, et rien d’autre', () {
    final access = AccessCode.parse('JANUS1:voyageur-42\nmot-provisoire')!;
    expect((access.login, access.password), ('voyageur-42', 'mot-provisoire'));
    for (final other in [
      '',
      'JANUS1:',
      'JANUS1:seul',
      'JANUS1:\nx',
      'JANUS1:a\nb\nc',
      'JANUS2:a\nb',
      'https://example.com',
      'JANUS1:a\n${'b' * 400}',
    ]) {
      expect(AccessCode.parse(other), isNull, reason: other);
    }
  });

  test('l’appareil photo peut lire, être fermé ou manquer', () async {
    final messenger = TestWidgetsFlutterBinding.ensureInitialized().defaultBinaryMessenger;
    const channel = MethodChannel('janus/scanner');
    Future<ScanResult<AccessCode>> scan(Future<Object?> Function(MethodCall) answer) {
      messenger.setMockMethodCallHandler(channel, answer);
      return const CameraScanner().scan(AccessCode.shape, texts);
    }

    expect(await scan((call) async => 'JANUS1:a\nb'), isA<Scanned<AccessCode>>());
    expect(await scan((call) async => null), isA<ScanCancelled<AccessCode>>());
    expect(await scan((call) async => throw PlatformException(code: 'camera')), isA<ScanUnavailable<AccessCode>>());
  });
}
