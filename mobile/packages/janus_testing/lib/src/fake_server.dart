import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:janus_core/janus_core.dart';

/// Demande reçue par le faux serveur.
final class Received {
  const Received(this.method, this.path, this.headers, this.body);

  final String method;
  final String path;
  final Map<String, String> headers;
  final Map<String, Object?>? body;

  String get key => '$method $path';
}

/// Réponse écrite à la main.
final class Reply {
  const Reply(this.status, [this.body, this.headers = const {}]);

  /// Refus avec sa raison, comme l'API.
  Reply.refusal(int status, String error, [Map<String, String> headers = const {}])
    : this(status, {'error': error, 'message': error}, headers);

  final int status;
  final Object? body;
  final Map<String, String> headers;
}

typedef Answer = FutureOr<Object?> Function(Received request);

/// Faux serveur : répond à une liste fermée de routes, garde ce qu'il reçoit, et peut disparaître comme un réseau.
class FakeServer {
  FakeServer({DateTime? now}) : now = now ?? DateTime.utc(2026, 12, 23, 9, 30);

  DateTime now;

  /// Faux : le certificat présenté n'est pas celui de Janus.
  bool trusted = true;

  /// Faux : aucune réponse, comme dans un tunnel.
  bool online = true;

  /// Vrai : la demande est traitée, mais sa réponse se perd.
  bool losesReplies = false;
  final Map<String, Object?> _answers = {};
  final List<Received> received = [];

  late final http.Client client = MockClient(_handle);

  /// Pose des réponses : un contenu, une [Reply], ou une fonction qui la calcule.
  void use(Map<String, Object?> answers) => _answers.addAll(answers);

  List<Received> asked(String key) => [
    for (final request in received)
      if (request.key == key) request,
  ];

  JanusApi api({ServerClock? clock, DeviceKey? key, required DeviceKey Function() fallbackKey}) {
    final used = clock ?? ServerClock(device: () => now);
    return JanusApi(
      server: Uri.parse('https://janus.test'),
      client: client,
      signer: ProofSigner(key ?? fallbackKey(), used),
      clock: used,
    );
  }

  Future<http.Response> _handle(http.Request request) async {
    if (!online) {
      throw const SocketException('Network is unreachable');
    }
    if (!trusted) {
      throw const HandshakeException('CERTIFICATE_VERIFY_FAILED');
    }
    final path = request.url.hasQuery ? '${request.url.path}?${request.url.query}' : request.url.path;
    final item = Received(
      request.method,
      path,
      request.headers,
      request.body.isEmpty ? null : jsonDecode(request.body) as Map<String, Object?>,
    );
    received.add(item);
    var answer = _answers.containsKey(item.key)
        ? _answers[item.key]
        : throw StateError('Demande inattendue : ${item.key}');
    if (answer is Answer) {
      answer = await answer(item);
    }
    if (losesReplies) {
      throw const SocketException('Connection reset by peer');
    }
    final reply = answer is Reply ? answer : Reply(answer == null ? 204 : 200, answer);
    return http.Response.bytes(
      reply.body == null ? const [] : utf8.encode(jsonEncode(reply.body)),
      reply.status,
      headers: {'date': HttpDate.format(now), ...reply.headers},
    );
  }
}
