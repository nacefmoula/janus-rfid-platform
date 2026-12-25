import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../foundation/failure.dart';
import '../foundation/server_clock.dart';
import '../security/proof_signer.dart';

/// Réponse du serveur : son contenu, et l'étiquette de sa version s'il en donne une.
typedef ApiAnswer = ({Object? body, String? tag, bool unchanged});

/// Seul point de sortie vers le serveur. Chaque demande est signée par la clé du téléphone, bornée dans le temps, et son échec est
/// une [Failure] ; rien d'autre ne traverse cette frontière.
class JanusApi {
  JanusApi({
    required this.server,
    required this._client,
    required this._signer,
    required this._clock,
    this._timeout = const Duration(seconds: 12),
  });

  /// Taille maximale d'une réponse : au-delà, ce n'est pas notre serveur.
  static const int maxBytes = 4 * 1024 * 1024;

  final Uri server;
  final http.Client _client;
  final ProofSigner _signer;
  final ServerClock _clock;
  final Duration _timeout;
  final StreamController<SessionEnded> _ended = StreamController.broadcast(sync: true);

  /// Jeton de la session ouverte ; il n'est écrit dans aucun journal.
  String? token;

  /// Le serveur ne reconnaît plus la session.
  Stream<SessionEnded> get sessionEnded => _ended.stream;

  Future<Object?> get(String path) async => (await send('GET', path)).body;

  /// Image donnée par le serveur. Elle ne s'écrit nulle part dans le téléphone.
  Future<Uint8List> image(String path) async =>
      (await _request('GET', path, read: (response) => response.bodyBytes)).body! as Uint8List;

  Future<Object?> post(String path, [Map<String, Object?> body = const {}, Duration? timeout]) async =>
      (await send('POST', path, body: body, timeout: timeout)).body;

  /// Envoie une demande. [knownTag] évite de recevoir un contenu déjà connu ; la réponse est alors `unchanged`. [anonymous] ne présente
  /// aucune session : la connexion ne dépend pas de celle qui est ouverte, et ne l'abîme pas si elle échoue.
  ///
  /// Une réponse arrivée après la fin de la session qui l'a demandée est jetée : elle ne peut pas parvenir à la personne suivante.
  Future<ApiAnswer> send(
    String method,
    String path, {
    Map<String, Object?>? body,
    String? knownTag,
    Duration? timeout,
    bool anonymous = false,
  }) => _request(method, path, body: body, knownTag: knownTag, timeout: timeout, anonymous: anonymous, read: _decode);

  Future<ApiAnswer> _request(
    String method,
    String path, {
    required Object? Function(http.Response response) read,
    Map<String, Object?>? body,
    String? knownTag,
    Duration? timeout,
    bool anonymous = false,
  }) async {
    final used = anonymous ? null : token;
    for (var attempt = 0; ; attempt++) {
      final response = await _exchange(method, path, body, knownTag, used, timeout ?? _timeout);
      if (used != null && token != used) {
        throw const SessionEnded();
      }
      if (response.statusCode == HttpStatus.notModified) {
        return (body: null, tag: knownTag, unchanged: true);
      }
      if (response.statusCode >= 200 && response.statusCode < 300) {
        return (body: read(response), tag: response.headers['etag'], unchanged: false);
      }
      final code = _codeOf(response);
      // L'horloge du téléphone est fausse, ou la preuve s'est perdue en route : une preuve neuve, à l'heure du serveur, suffit.
      if (attempt == 0 &&
          response.statusCode == HttpStatus.unauthorized &&
          (code == 'proof_wrong_time' || code == 'proof_replayed')) {
        continue;
      }
      if (response.statusCode == HttpStatus.unauthorized && used != null) {
        final ended = SessionEnded(givenAgain: code == 'access_reset');
        _ended.add(ended);
        throw ended;
      }
      throw Refused(response.statusCode, code, retryAfter: _retryAfter(response));
    }
  }

  Future<void> close() async {
    _client.close();
    await _ended.close();
  }

  Future<http.Response> _exchange(
    String method,
    String path,
    Map<String, Object?>? body,
    String? knownTag,
    String? used,
    Duration timeout,
  ) async {
    final uri = server.resolve(path);
    final request = http.Request(method, uri)
      // Une redirection emporterait le jeton vers une autre adresse.
      ..followRedirects = false
      ..headers['accept'] = 'application/json'
      ..headers['dpop'] = await _signer.sign(method: method, uri: uri, token: used);
    if (used != null) {
      request.headers['authorization'] = 'DPoP $used';
    }
    if (knownTag != null) {
      request.headers['if-none-match'] = knownTag;
    }
    if (body != null) {
      request.headers['content-type'] = 'application/json; charset=utf-8';
      request.body = jsonEncode(body);
    }
    try {
      final response = await _receive(request).timeout(timeout);
      if (response.headers['date'] case final date?) {
        _learn(date);
      }
      return response;
    } on HandshakeException {
      throw const UntrustedServer();
    } on TlsException {
      throw const UntrustedServer();
    } on TimeoutException {
      throw const NoConnection();
    } on IOException {
      throw const NoConnection();
    } on http.ClientException {
      throw const NoConnection();
    }
  }

  Future<http.Response> _receive(http.Request request) async {
    final streamed = await _client.send(request);
    final bytes = BytesBuilder(copy: false);
    await for (final chunk in streamed.stream) {
      bytes.add(chunk);
      if (bytes.length > maxBytes) {
        throw const Unreadable('size');
      }
    }
    return http.Response.bytes(bytes.takeBytes(), streamed.statusCode, headers: streamed.headers, request: request);
  }

  void _learn(String date) {
    try {
      _clock.learn(HttpDate.parse(date));
    } on HttpException {
      // Un en-tête illisible ne change pas l'heure retenue.
    }
  }

  static Object? _decode(http.Response response) {
    if (response.bodyBytes.isEmpty) {
      return null;
    }
    try {
      return jsonDecode(utf8.decode(response.bodyBytes));
    } on FormatException {
      throw const Unreadable('json');
    }
  }

  static String _codeOf(http.Response response) {
    try {
      final body = jsonDecode(utf8.decode(response.bodyBytes));
      if (body case {'error': final String code}) {
        return code;
      }
    } on FormatException {
      // Page d'erreur d'un proxy : le statut suffit.
    }
    return 'http_${response.statusCode}';
  }

  static Duration? _retryAfter(http.Response response) {
    final seconds = int.tryParse(response.headers['retry-after'] ?? '');
    return seconds == null || seconds < 0 ? null : Duration(seconds: seconds);
  }
}
