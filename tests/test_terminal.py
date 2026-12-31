#!/usr/bin/env python3
"""
ADR-016 — le programme de la borne, tel qu'il est livré, sur la pile en marche : mise en service par le vrai port des équipements
(certificat client), carte vendue au guichet, coupure du réseau, programme tué net, puis retour.

    JANUS_TERMINAL=service python3 tests/test_terminal.py             borne installée par deploy/borne/install.sh (CI)
    JANUS_TERMINAL=/chemin/janus-terminal python3 tests/test_terminal.py   programme lancé à la main

Avec JANUS_PCSC=1, une carte virtuelle est aussi posée sur un vrai service PC/SC (pcscd et son lecteur virtuel vsmartcard-vpcd).

Il faut docker, sauf si JANUS_SERVER_CA, JANUS_CUT et JANUS_RESTORE disent comment lire l'autorité, couper et rétablir le réseau.
"""
import json
import os
import shlex
import signal
import socket
import struct
import subprocess
import tempfile
import threading
import time
import unittest
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timezone

API = os.environ.get("JANUS_BASE_URL", "http://localhost:5080")
EQUIPMENT = f"https://localhost:{os.environ.get('EQUIPMENT_TLS_PORT', '4444')}"
ORGANIZATION = os.environ.get("JANUS_ORGANIZATION", "DEMO-TRANSIT")
ADMIN_TOKEN = os.environ.get("ADMIN_DEMO_TOKEN", "dev-admin-token-change-me")
TERMINAL = os.environ.get("JANUS_TERMINAL", "service")
CUT = shlex.split(os.environ.get("JANUS_CUT", "docker compose stop web"))
RESTORE = shlex.split(os.environ.get("JANUS_RESTORE", "docker compose start web"))
CODE = f"BORNE-{uuid.uuid4().hex[:8].upper()}"
FOLDER = tempfile.TemporaryDirectory(prefix="janus-borne-")


def run(*command, stdin=None, check=True):
    result = subprocess.run(command, input=stdin, capture_output=True, text=True, timeout=120)
    if check and result.returncode != 0:
        raise AssertionError(f"{' '.join(command[:5])}… ({result.returncode}) : {result.stdout[-400:]}{result.stderr[-800:]}")
    return result


def api(path, payload=None):
    request = urllib.request.Request(API + path, data=None if payload is None else json.dumps(payload).encode(),
                                     headers={"Authorization": f"Bearer {ADMIN_TOKEN}", "Content-Type": "application/json"})
    for _ in range(8):
        try:
            with urllib.request.urlopen(request, timeout=20) as response:
                return json.load(response)
        except urllib.error.HTTPError as error:
            if error.code != 429:
                raise AssertionError(f"{path} : {error.code} {error.read()[:300]}") from error
            time.sleep(int(error.headers.get("Retry-After", "10")) + 1)
    raise AssertionError(f"{path} : toujours freiné")


class Installed:
    """La borne installée comme sur un bus : service systemd, compte à part, durcissement."""

    settings = "/etc/janus-terminal/appsettings.json"
    data, runtime, boarding = "/var/lib/janus-terminal", "/run/janus-terminal", "/run/janus-vehicle/boarding.json"

    def write_position(self, content):
        """Le logiciel de bord : un autre compte, qui n'a que son groupe à lui."""
        run("sudo", "useradd", "--system", "--groups", "janus-vehicle", "bord", check=False)
        run("sudo", "-u", "bord", "tee", self.boarding, stdin=content)
        for forbidden in (self.data, self.runtime):
            if run("sudo", "-u", "bord", "touch", f"{forbidden}/intrus", check=False).returncode == 0:
                raise AssertionError(f"le logiciel de bord écrit dans {forbidden}")

    def configure(self, content, authority):
        run("sudo", "tee", "/etc/janus-terminal/server-ca.crt", stdin=authority)
        content["ServerAuthority"] = "/etc/janus-terminal/server-ca.crt"
        run("sudo", "tee", self.settings, stdin=json.dumps({"Terminal": content}))
        run("sudo", "tee", "/etc/janus-terminal/environment", stdin="DOTNET_ENVIRONMENT=Development\n")

    def command(self, *arguments, stdin=None, check=True):
        return run("sudo", "janus-terminal", *arguments, stdin=stdin, check=check)

    def start(self):
        run("sudo", "systemctl", "start", "janus-terminal")

    def kill(self):
        run("sudo", "systemctl", "kill", "--signal=KILL", "janus-terminal")

    def restarts(self):
        """Le service se relève seul : rien à faire, sinon attendre."""

    def stop(self):
        run("sudo", "systemctl", "stop", "janus-terminal", check=False)

    def logs(self):
        return run("sudo", "journalctl", "-u", "janus-terminal", "--no-pager", "-n", "80", check=False).stdout


class ByHand:
    """Le programme lancé à la main, pour essayer sans rien installer."""

    data = runtime = os.path.join(FOLDER.name, "data")
    boarding = os.path.join(FOLDER.name, "boarding.json")

    def write_position(self, content):
        with open(self.boarding, "w", encoding="utf-8") as file:
            file.write(content)
    process = None

    def configure(self, content, authority):
        path = os.path.join(FOLDER.name, "server-ca.crt")
        with open(path, "w", encoding="ascii") as file:
            file.write(authority)
        content["ServerAuthority"] = path
        self.environment = {**os.environ, "DOTNET_ENVIRONMENT": "Development", **{f"Terminal__{key}": value for key, value in content.items()}}

    def command(self, *arguments, stdin=None, check=True):
        result = subprocess.run([TERMINAL, *arguments], input=stdin, capture_output=True, text=True, timeout=120, env=self.environment)
        if check and result.returncode != 0:
            raise AssertionError(f"{arguments} ({result.returncode}) : {result.stdout}{result.stderr}")
        return result

    def start(self):
        # Le canal que systemd ouvre à ses services : la borne doit dire qu'elle est prête, puis nourrir le chien de garde.
        path = os.path.join(FOLDER.name, f"notify-{uuid.uuid4().hex[:8]}")
        with socket.socket(socket.AF_UNIX, socket.SOCK_DGRAM) as channel, open(os.path.join(FOLDER.name, "log"), "a", encoding="utf-8") as log:
            channel.bind(path)
            channel.settimeout(30)
            self.process = subprocess.Popen([TERMINAL], env={**self.environment, "NOTIFY_SOCKET": path}, stdout=log, stderr=log)
            heard = b""
            while not (b"READY=1" in heard and b"WATCHDOG=1" in heard):
                heard += channel.recv(256)
        # Le canal est fermé ici : la borne doit continuer sans lui.

    def kill(self):
        self.process.send_signal(signal.SIGKILL)
        self.process.wait()

    restarts = start

    def stop(self):
        if self.process and self.process.poll() is None:
            self.process.terminate()
            self.process.wait(timeout=30)

    def logs(self):
        with open(os.path.join(FOLDER.name, "log"), encoding="utf-8") as log:
            return log.read()


class CardOnReader:
    """Carte sans contact posée sur le lecteur virtuel de pcscd, pendant un bloc « with »."""

    def __init__(self, uid):
        self.uid = bytes.fromhex(uid)

    def __enter__(self):
        self.connection = socket.create_connection(("127.0.0.1", 35963), timeout=10)
        self.connection.settimeout(None)
        threading.Thread(target=self.answer, daemon=True).start()

    def __exit__(self, *_):
        self.connection.shutdown(socket.SHUT_RDWR)
        self.connection.close()

    def read(self, size):
        data = b""
        while len(data) < size:
            part = self.connection.recv(size - len(data))
            if not part:
                raise ConnectionError
            data += part
        return data

    def answer(self):
        try:
            while True:
                message = self.read(struct.unpack(">H", self.read(2))[0])
                if message in (b"\x00", b"\x01", b"\x02"):  # éteint, allumé, remis à zéro
                    continue
                reply = bytes.fromhex("3B8180018080") if message == b"\x04" else self.uid + b"\x90\x00" if message[:2] == b"\xff\xca" else b"\x6d\x00"
                self.connection.sendall(struct.pack(">H", len(reply)) + reply)
        except OSError:
            pass  # carte retirée


class TerminalInService(unittest.TestCase):
    """Une seule histoire, dans l'ordre : chaque étape part de l'état laissé par la précédente."""

    @classmethod
    def setUpClass(cls):
        cls.terminal = Installed() if TERMINAL == "service" else ByHand()
        authority = os.environ.get("JANUS_SERVER_CA")
        if authority:
            with open(authority, encoding="ascii") as file:
                pem = file.read()
        else:
            pem = run("docker", "compose", "exec", "-T", "api", "cat", "/etc/janus/tls/server-ca.crt").stdout
        cls.authority = pem
        cls.choose("Simulated")

    @classmethod
    def choose(cls, hardware, **others):
        cls.terminal.configure({
            "Code": CODE, "Organization": ORGANIZATION, "Platform": EQUIPMENT, "DataDirectory": cls.terminal.data, "RuntimeDirectory": cls.terminal.runtime,
            "BoardingFile": cls.terminal.boarding, "Hardware": hardware, "Line": "4", "Section": "S01", "SyncInterval": "00:00:05", **others
        }, cls.authority)

    @classmethod
    def tearDownClass(cls):
        cls.terminal.stop()

    def status(self):
        result = self.terminal.command("status", check=False)
        return json.loads(result.stdout) if result.stdout.startswith("{") else {"state": result.stderr.strip()}

    def wait_for(self, what, ready, seconds=60):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            status = self.status()
            if ready(status):
                return status
            time.sleep(1)
        self.fail(f"{what} : {status}\n{self.terminal.logs()}")

    def tap(self, uid):
        result = self.terminal.command("tap", uid, check=False)
        self.assertIn(result.returncode, (0, 3), result.stderr + self.terminal.logs())
        return result.stdout

    def sold_card(self):
        issued = api("/api/simulator/counter/cards", {"requestId": str(uuid.uuid4()), "profileCode": "CIVIL"})
        uid = issued["cardUid"]
        quote = api("/api/simulator/counter/quotes", {"cardUid": uid, "productCode": "RESEAU-30"})
        sale = api("/api/simulator/counter/sales", {"requestId": str(uuid.uuid4()), "cardUid": uid, "productCode": "RESEAU-30",
                                                    "expectedAmountMillimes": quote["amountMillimes"], "expectedLastServiceDay": quote["lastServiceDay"]})
        self.assertTrue(sale["succeeded"], sale)
        self.assertEqual("UpToDate", api("/api/simulator/counter/sync", {})["status"])
        return uid

    def test_a_terminal_from_its_first_day_to_a_power_cut(self):
        key = api(f"/api/organizations/{ORGANIZATION}/terminals", {"code": CODE, "label": "Essai de bout en bout", "type": "TERMINAL"})["token"]

        with self.subTest("before its enrolment, it says what is missing"):
            check = self.terminal.command("check", check=False)
            self.assertEqual(1, check.returncode)
            self.assertIn("pas encore enrôlée", check.stdout)
            self.assertNotEqual(0, self.terminal.command("enroll", stdin="not-the-key\n", check=False).returncode)

        self.terminal.command("enroll", stdin=key + "\n")
        self.assertIn("Horloge", self.terminal.command("check").stdout)
        self.terminal.start()
        self.wait_for("mise en service", lambda s: s["state"] == "InService")

        self.terminal.write_position(json.dumps({"line": "4", "section": "S04", "source": "GPS", "at": datetime.now(timezone.utc).isoformat()}))
        time.sleep(1)
        first, second = self.sold_card(), self.sold_card()
        self.assertIn("VERT", self.tap(first))
        self.assertIn("ALREADY_VALIDATED", self.tap(first))
        self.assertIn("CARD_NOT_AUTHENTICATED", self.tap("04FFFFFFFFFFFF"))
        self.assertIn("VERT", self.tap(second))
        scan = self.terminal.command("scan", stdin="https://example.com/\n", check=False)
        self.assertEqual(3, scan.returncode, scan.stderr + self.terminal.logs())
        self.assertIn("UNREADABLE", scan.stdout)
        self.wait_for("envoi", lambda s: s["unsent"] == 0)

        run(*CUT)
        try:
            self.wait_for("coupure", lambda s: "problem" in s)
            self.assertIn("ALREADY_VALIDATED", self.tap(second))
            self.terminal.kill()
            time.sleep(4)
            self.terminal.restarts()
            # Rallumée sans réseau, elle reprend ses listes, son journal et ses cartes.
            self.wait_for("reprise hors réseau", lambda s: s["state"] == "InService" and s["unsent"] == 1)
            self.assertIn("CARD_NOT_AUTHENTICATED", self.tap("04EEEEEEEEEEEE"))
            self.assertEqual(2, self.status()["unsent"])
        finally:
            run(*RESTORE)
        self.wait_for("retour du réseau", lambda s: s["unsent"] == 0 and "problem" not in s, seconds=120)

        live = api(f"/api/organizations/{ORGANIZATION}/passages/live")
        mine = [p for p in live["recent"] if p["terminalCode"] == CODE]
        self.assertEqual([True, False, False, True, False, False, False], [p["accepted"] for p in reversed(mine)], live["recent"])
        self.assertEqual(["UNREADABLE"], [p["reason"] for p in mine if p["source"] == "READER"], "le code QR illisible, compté une fois")
        self.assertEqual({("4", "S04")}, {(p["lineCode"], p["sectionCode"]) for p in mine}, "la position écrite par le véhicule")

    @unittest.skipUnless(os.environ.get("JANUS_PCSC") == "1", "pcscd et vsmartcard-vpcd absents (JANUS_PCSC=1)")
    def test_b_then_a_card_on_a_real_reader_service(self):
        uid = self.sold_card()
        self.terminal.stop()
        self.assertEqual("Stopped", self.status()["state"])
        self.choose("SimulatedCards")
        with self.subTest("a reader that does not exist is named"):
            self.choose("SimulatedCards", ReaderName="INTROUVABLE")
            check = self.terminal.command("check", check=False)
            self.assertEqual(1, check.returncode)
            self.assertIn("Aucun lecteur ne s'appelle « INTROUVABLE »", check.stdout)
        self.choose("SimulatedCards")
        self.assertIn("Virtual PCD", self.terminal.command("check").stdout)
        before = self.status().get("startedAt")
        self.terminal.start()
        self.wait_for("remise en service", lambda s: s["state"] == "InService" and s["startedAt"] != before and "lastContactAt" in s)
        with CardOnReader(uid):
            status = self.wait_for("lecture", lambda s: s.get("lastPassage", {}).get("card") == "…" + uid[-4:], seconds=15)
        self.assertTrue(status["lastPassage"]["accepted"], status)


if __name__ == "__main__":
    unittest.main(verbosity=2)
