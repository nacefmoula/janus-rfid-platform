import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;
import 'package:http/io_client.dart';

/// Client HTTP des applications.
///
/// Avec [authority] (certificat PEM de l'exploitant, en base64), seul un serveur signé par cette autorité est accepté : une autorité
/// publique compromise, ou ajoutée dans le téléphone, ne suffit plus. Sans elle, celles d'Android sont utilisées.
http.Client newServerClient({String authority = ''}) {
  final context = SecurityContext(withTrustedRoots: authority.isEmpty)
    ..minimumTlsProtocolVersion = TlsProtocolVersion.tls1_2;
  if (authority.isNotEmpty) {
    context.setTrustedCertificatesBytes(base64.decode(authority));
  }
  final client = HttpClient(context: context)
    ..connectionTimeout = const Duration(seconds: 5)
    ..idleTimeout = const Duration(seconds: 30)
    ..maxConnectionsPerHost = 4
    ..userAgent = 'JanusMobile/1';
  return IOClient(client);
}
