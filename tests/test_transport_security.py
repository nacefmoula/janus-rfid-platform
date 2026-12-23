#!/usr/bin/env python3
"""
ADR-012 — transport et identité des équipements, vus de l'extérieur, sur la pile Docker Compose en marche.

Ce que les tests .NET ne peuvent pas voir : nginx et ses certificats, TLS, l'en-tête du certificat client écrit par un inconnu, les
en-têtes de sécurité de la page, la base de données jointe en clair. Rien n'est écrit dans le dépôt ; les clés tirées ici vivent le
temps du test. Il faut docker et openssl.

    python3 tests/test_transport_security.py
"""
import http.client
import json
import os
import re
import shlex
import socket
import ssl
import subprocess
import tempfile
import unittest
import urllib.parse
import uuid

HTTP_PORT = int(os.environ.get("FRONTEND_PORT", "4280"))
HTTPS_PORT = int(os.environ.get("FRONTEND_TLS_PORT", "4443"))
EQUIPMENT_PORT = int(os.environ.get("EQUIPMENT_TLS_PORT", "4444"))
SITE = os.environ.get("JANUS_SITE_NAME", "localhost")
ADMIN_TOKEN = os.environ.get("ADMIN_DEMO_TOKEN", "dev-admin-token-change-me")
ORGANIZATION = os.environ.get("JANUS_ORGANIZATION", "DEMO-TRANSIT")
COMPOSE = ["docker", "compose", *shlex.split(os.environ.get("JANUS_COMPOSE_ARGS", ""))]

FOLDER = tempfile.TemporaryDirectory(prefix="janus-tls-")


def path(name):
    return os.path.join(FOLDER.name, name)


def run(*command, stdin=None, check=True):
    result = subprocess.run(command, input=stdin, capture_output=True, text=True, timeout=120)
    if check and result.returncode != 0:
        raise AssertionError(f"{' '.join(command[:6])}… : {result.stderr[-800:]}")
    return result


def openssl(*arguments, stdin=None):
    return run("openssl", *arguments, stdin=stdin).stdout


def certificate_request(name):
    """Une clé P-256 neuve et sa demande de certificat."""
    openssl("genpkey", "-algorithm", "EC", "-pkeyopt", "ec_paramgen_curve:P-256", "-out", path(name + ".key"))
    return openssl("req", "-new", "-key", path(name + ".key"), "-subj", "/CN=ignored")


class Response:
    def __init__(self, raw):
        self.status = raw.status
        self.headers = raw.headers
        self.body = raw.read()

    def json(self):
        return json.loads(self.body)


def call(port, target, token=None, identity=None, body=None, headers=None, method=None, minimum=None, maximum=None, host=SITE):
    """Une requête ; tout port sauf celui du développement est en TLS, serveur vérifié avec l'autorité de la pile."""
    if port == HTTP_PORT:
        connection = http.client.HTTPConnection("127.0.0.1", port, timeout=20)
    else:
        context = ssl.create_default_context(cafile=path("server-ca.crt"))
        if minimum:
            context.minimum_version = minimum
        if maximum:
            context.maximum_version = maximum
        if identity:
            context.load_cert_chain(path(identity + ".crt"), path(identity + ".key"))
        connection = http.client.HTTPSConnection(host, port, timeout=20, context=context)
        # Le nom sert au certificat ; la pile, elle, est sur cette machine.
        connection._create_connection = lambda address, *rest, **options: socket.create_connection(("127.0.0.1", port), 20)
    sent = {"Host": host, **(headers or {})}
    if token:
        sent["Authorization"] = "Bearer " + token
    payload = None
    if body is not None:
        payload = json.dumps(body)
        sent["Content-Type"] = "application/json"
    connection.request(method or ("POST" if body is not None else "GET"), target, payload, sent)
    response = Response(connection.getresponse())
    connection.close()
    return response


class TransportSecurityTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(path("server-ca.crt"), "w", encoding="ascii") as file:
            file.write(run(*COMPOSE, "exec", "-T", "api", "cat", "/etc/janus/tls/server-ca.crt").stdout)
        cls.terminal = cls.enroll("first")
        cls.other = cls.enroll("second")

    @classmethod
    def enroll(cls, name):
        """Met une borne en service comme sur le terrain : enrôlement, puis premier certificat par l'entrée des équipements."""
        code = "BORNE-" + uuid.uuid4().hex[:8].upper()
        created = call(HTTPS_PORT, f"/api/organizations/{ORGANIZATION}/terminals", ADMIN_TOKEN, body={"code": code, "label": code})
        assert created.status == 201, created.body
        enrollment = created.json()["token"]
        answer = call(EQUIPMENT_PORT, "/api/equipment/me/credentials", enrollment, body={"certificateRequest": certificate_request(name)})
        assert answer.status == 200, answer.body
        with open(path(name + ".crt"), "w", encoding="ascii") as file:
            file.write(answer.json()["certificate"])
        return {"code": code, "enrollment": enrollment, "token": answer.json()["token"], "name": name}

    # ------------------------------------------------------------ le site

    def test_01_the_site_speaks_tls_1_2_and_1_3_only(self):
        for version in (ssl.TLSVersion.TLSv1_2, ssl.TLSVersion.TLSv1_3):
            self.assertEqual(200, call(HTTPS_PORT, "/", minimum=version, maximum=version).status)
        offered = subprocess.run(["openssl", "s_client", "-connect", f"127.0.0.1:{HTTPS_PORT}", "-tls1_1", "-cipher", "ALL:@SECLEVEL=0"],
                                 input="", capture_output=True, text=True, timeout=20)
        self.assertNotEqual(0, offered.returncode)
        self.assertIn("Cipher is (NONE)", offered.stdout)

    def test_02_clear_text_is_for_this_machine_only(self):
        self.assertEqual(200, call(HTTP_PORT, "/", host="localhost").status)
        for target in ("/", "/api/session", "/connexion?suite=/caisse"):
            answer = call(HTTP_PORT, target, host="janus.example.tn")
            self.assertEqual(308, answer.status)
            self.assertEqual("https://janus.example.tn" + target, answer.headers["Location"])

    def test_03_the_page_lets_no_inline_script_run_and_is_never_kept(self):
        nonces = set()
        for _ in range(2):
            page = call(HTTPS_PORT, "/connexion")
            policy = page.headers["Content-Security-Policy"]
            directives = dict(part.strip().split(" ", 1) for part in policy.split(";"))
            self.assertEqual("'self'", directives["script-src"])
            self.assertEqual("'none'", directives["default-src"])
            self.assertEqual("'none'", directives["frame-ancestors"])
            self.assertEqual("'script'", directives["require-trusted-types-for"])
            nonce = re.fullmatch(r"'self' 'nonce-([0-9a-f]{32})'", directives["style-src"]).group(1)
            self.assertIn(f'ngCspNonce="{nonce}"'.lower(), page.body.decode().lower())
            self.assertNotIn(b"janus-csp-nonce", page.body)
            self.assertNotRegex(page.body.decode(), r"(?i)<script(?![^>]*\ssrc=)|\son\w+=")
            self.assertEqual("no-store", page.headers["Cache-Control"])
            nonces.add(nonce)
        self.assertEqual(2, len(nonces))

    def test_04_security_headers_are_on_every_answer(self):
        script = re.search(r'src="(main-[^"]+\.js)"', call(HTTPS_PORT, "/").body.decode()).group(1)
        for target, status in (("/", 200), ("/" + script, 200), ("/api/dashboard/summary", 401), ("/absent.js", 404), ("/health", 200)):
            answer = call(HTTPS_PORT, target)
            self.assertEqual(status, answer.status, target)
            self.assertEqual("DENY", answer.headers["X-Frame-Options"], target)
            self.assertEqual({"nosniff"}, set(answer.headers.get_all("X-Content-Type-Options")), target)
            self.assertIn("frame-ancestors 'none'", answer.headers["Content-Security-Policy"], target)
            self.assertNotRegex(answer.headers.get("Server", ""), r"\d", target)
        self.assertIn("immutable", call(HTTPS_PORT, "/" + script).headers["Cache-Control"])
        self.assertEqual("no-store", call(HTTPS_PORT, "/api/dashboard/summary").headers["Cache-Control"])

    def test_05_hsts_is_sent_for_a_real_name_only(self):
        self.assertIsNone(call(HTTP_PORT, "/", host="localhost").headers["Strict-Transport-Security"])
        answer = subprocess.run(["curl", "-sk", "-o", os.devnull, "-D", "-", "--noproxy", "*", "--resolve", f"janus.example.tn:{HTTPS_PORT}:127.0.0.1",
                                 f"https://janus.example.tn:{HTTPS_PORT}/"], capture_output=True, text=True, timeout=20)
        self.assertRegex(answer.stdout.lower(), r"strict-transport-security: max-age=31536000")

    # ------------------------------------------------------------ les équipements

    def test_10_a_terminal_with_its_token_and_its_certificate_works(self):
        lists = call(EQUIPMENT_PORT, "/api/terminals/me/lists", self.terminal["token"], identity="first")
        self.assertEqual(200, lists.status, lists.body)
        self.assertEqual(3, len(lists.body.split(b".")))

    def test_11_without_a_certificate_only_the_first_request_is_possible(self):
        for target in ("/api/terminals/me/lists", "/api/counters/me/catalog"):
            answer = call(EQUIPMENT_PORT, target, self.terminal["token"])
            self.assertEqual((403, "client_certificate_missing"), (answer.status, answer.json()["error"]))
        # Le jeton d'un équipement qui a un certificat ne suffit pas non plus pour en demander un autre.
        stolen = call(EQUIPMENT_PORT, "/api/equipment/me/credentials", self.terminal["token"], body={"certificateRequest": certificate_request("thief")})
        self.assertEqual((401, "client_certificate_missing"), (stolen.status, stolen.json()["error"]))

    def test_12_the_certificate_of_another_terminal_is_refused(self):
        answer = call(EQUIPMENT_PORT, "/api/terminals/me/lists", self.terminal["token"], identity="second")
        self.assertEqual((401, "client_certificate_unknown"), (answer.status, answer.json()["error"]))

    def test_13_a_certificate_of_another_authority_is_refused_by_the_proxy(self):
        certificate_request("forged")
        openssl("req", "-x509", "-new", "-key", path("forged.key"), "-days", "2", "-subj", f"/O={ORGANIZATION}/CN={self.terminal['code']}",
                "-addext", "extendedKeyUsage=clientAuth", "-out", path("forged.crt"))
        answer = call(EQUIPMENT_PORT, "/api/terminals/me/lists", self.terminal["token"], identity="forged")
        self.assertEqual((403, "client_certificate_missing"), (answer.status, answer.json()["error"]))

    def test_14_an_expired_certificate_is_refused_by_the_proxy(self):
        request = certificate_request("expired")
        with open(path("expired.crt"), "w", encoding="ascii") as file:
            file.write(run(*COMPOSE, "run", "--rm", "-T", "--no-deps", "--entrypoint", "openssl", "certificates", "x509", "-req", "-in", "/dev/stdin",
                           "-CA", "/tls/api/equipment-ca.crt", "-CAkey", "/tls/api/equipment-ca.key", "-not_before", "20250101000000Z", "-not_after", "20250201000000Z",
                           stdin=request).stdout)
        for target, body in (("/api/terminals/me/lists", None), ("/api/equipment/me/credentials", {"certificateRequest": request})):
            answer = call(EQUIPMENT_PORT, target, self.terminal["token"], identity="expired", body=body)
            self.assertEqual((403, "client_certificate_missing"), (answer.status, answer.json()["error"]))

    def test_15_a_certificate_written_in_a_header_by_hand_never_counts(self):
        with open(path("first.crt"), encoding="ascii") as file:
            forged = {"X-Janus-Client-Certificate": urllib.parse.quote(file.read())}
        presence = "/api/simulator/cards/04AA00BB11CC22/presence"
        for port, target in ((HTTPS_PORT, presence), (HTTP_PORT, presence)):
            answer = call(port, target, self.terminal["token"], headers=forged, host="localhost" if port == HTTP_PORT else SITE)
            self.assertEqual((401, "client_certificate_missing"), (answer.status, answer.json()["error"]))
        # Par l'entrée des équipements, c'est le certificat de la connexion qui compte, pas celui de l'en-tête.
        answer = call(EQUIPMENT_PORT, "/api/terminals/me/lists", self.terminal["token"], identity="second", headers=forged)
        self.assertEqual((401, "client_certificate_unknown"), (answer.status, answer.json()["error"]))

    def test_16_each_entrance_serves_its_own_routes(self):
        for target in ("/", "/api/session", "/health", "/api/organizations", "/api/terminals/me", "/api/terminals/X/revocation", "/certificate-refused"):
            self.assertEqual(404, call(EQUIPMENT_PORT, target, ADMIN_TOKEN).status, target)
        # ASP.NET Core ne distingue pas les majuscules : nginx ne doit pas les distinguer non plus.
        for target in ("/api/terminals/me/lists", "/api/counters/me/catalog", "/api/equipment/me/credentials", "/api/Terminals/me/lists",
                       "/api/TERMINALS/ME/LISTS", "/api/counters/%6de/catalog", "/api/./terminals/me/lists", "//api//equipment//me//credentials"):
            self.assertEqual(404, call(HTTPS_PORT, target, self.terminal["token"]).status, target)

    def test_17_renewal_gives_a_new_pair_and_leaves_the_other_working(self):
        request = certificate_request("renewed")
        answer = call(EQUIPMENT_PORT, "/api/equipment/me/credentials", self.other["token"], identity="second", body={"certificateRequest": request})
        self.assertEqual(200, answer.status, answer.body)
        with open(path("renewed.crt"), "w", encoding="ascii") as file:
            file.write(answer.json()["certificate"])
        for token, identity, status in ((answer.json()["token"], "renewed", 200), (self.other["token"], "second", 200), (answer.json()["token"], "second", 401)):
            self.assertEqual(status, call(EQUIPMENT_PORT, "/api/terminals/me/lists", token, identity=identity).status)

    def test_18_a_revoked_terminal_is_refused_with_a_valid_certificate(self):
        lost = self.enroll("lost")
        self.assertEqual(200, call(EQUIPMENT_PORT, "/api/terminals/me/lists", lost["token"], identity="lost").status)
        self.assertEqual(200, call(HTTPS_PORT, f"/api/terminals/{lost['code']}/revocation", ADMIN_TOKEN, body={"reason": "Volée"}).status)
        answer = call(EQUIPMENT_PORT, "/api/terminals/me/lists", lost["token"], identity="lost")
        self.assertEqual((401, "revoked_token"), (answer.status, answer.json()["error"]))

    # ------------------------------------------------------------ la base de données

    def psql(self, sql, options="sslmode=verify-full sslrootcert=/tmp/server-ca.crt", check=True):
        script = f'cat > /tmp/server-ca.crt; PGPASSWORD="$POSTGRES_PASSWORD" psql -X -A -t -h db "{options} dbname=$POSTGRES_DB user=$POSTGRES_USER" -c "{sql}"'
        with open(path("server-ca.crt"), encoding="ascii") as file:
            return run(*COMPOSE, "exec", "-T", "db", "bash", "-c", script, stdin=file.read(), check=check)

    def test_20_the_database_refuses_clear_text_and_every_connection_is_encrypted(self):
        refused = self.psql("SELECT 1", options="sslmode=disable", check=False)
        self.assertNotEqual(0, refused.returncode)
        self.assertIn("no encryption", refused.stderr)
        old = self.psql("SELECT 1", options="sslmode=require ssl_max_protocol_version=TLSv1.2", check=False)
        self.assertNotEqual(0, old.returncode)
        rows = self.psql("SELECT DISTINCT s.ssl, s.version FROM pg_stat_ssl s JOIN pg_stat_activity a USING (pid) WHERE a.client_addr IS NOT NULL").stdout.split()
        self.assertEqual(["t|TLSv1.3"], rows)

    def test_21_no_role_of_the_application_administers_the_server(self):
        rows = self.psql("SELECT rolname FROM pg_roles WHERE rolcanlogin AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication)").stdout.split()
        superuser = run(*COMPOSE, "exec", "-T", "db", "printenv", "POSTGRES_USER").stdout.strip()
        self.assertEqual([superuser], rows)

    # ------------------------------------------------------------ les sauvegardes

    def test_30_a_backup_is_encrypted_restorable_and_refused_once_altered(self):
        output = run(*COMPOSE, "run", "--rm", "-T", "backup").stdout
        name = re.search(r"Sauvegarde (janus-\S+) :", output).group(1)
        restored = run(*COMPOSE, "run", "--rm", "-T", "restore-check", name).stdout
        self.assertIn("identiques à l'original", restored)

        def shell(script):
            return run(*COMPOSE, "run", "--rm", "-T", "--entrypoint", "bash", "backup", "-c", script).stdout.strip()

        # Ni l'en-tête de pg_dump, ni un nom de table en clair.
        self.assertEqual("0", shell(f"cat /backups/{name}.*.cms | grep -acE 'PGDMP|CardAuditLogs' || true"))
        altered = "janus-20200101T000000Z"
        shell(f"cd /backups && cp {name}.manifest.cms {altered}.manifest.cms && cp {name}.dump.cms {altered}.dump.cms"
              f" && printf 'x' | dd of={altered}.dump.cms bs=1 seek=$(( $(stat -c %s {altered}.dump.cms) / 2 )) conv=notrunc status=none")
        try:
            refused = run(*COMPOSE, "run", "--rm", "-T", "restore-check", altered, check=False)
            self.assertNotEqual(0, refused.returncode)
            self.assertNotIn("identiques", refused.stdout)
        finally:
            shell(f"rm -f /backups/{altered}.*")
        self.assertNotEqual(0, run(*COMPOSE, "run", "--rm", "-T", "restore-check", "../keys", check=False).returncode)


if __name__ == "__main__":
    unittest.main(verbosity=2)
