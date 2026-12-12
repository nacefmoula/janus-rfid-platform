#!/usr/bin/env python3
import base64
import concurrent.futures
import hashlib
import json
import os
import secrets
import shutil
import subprocess
import time
import unittest
import urllib.request
import urllib.error
import uuid
from datetime import datetime, time as dtime, timedelta, timezone
from zoneinfo import ZoneInfo

BASE = os.environ.get("JANUS_BASE_URL", os.environ.get("RFID_BASE_URL", "http://localhost:5080"))
TERMINAL_TOKEN = os.environ.get("TERMINAL_DEMO_TOKEN", "dev-terminal-token-change-me")
TERMINAL_02_TOKEN = os.environ.get("TERMINAL_02_TOKEN", "dev-terminal-02-token-change-me")
ADMIN_TOKEN = os.environ.get("ADMIN_DEMO_TOKEN", "dev-admin-token-change-me")
SCRAPE_TOKEN = os.environ.get("METRICS_SCRAPE_TOKEN", "dev-metrics-scrape-token-change-me")

TUNIS = ZoneInfo("Africa/Tunis")


def tunis_service_day(instant):
    """Journée de service (ADR-010 §2.3) : heure de Tunis, la journée finit à 3 h."""
    local = instant.astimezone(TUNIS)
    return local.date() - timedelta(days=1) if local.time() < dtime(3, 0) else local.date()


def call(path, method="GET", payload=None, token=TERMINAL_TOKEN, custom_headers=None, retry_on_429=True):
    h = {}
    if token is not None:
        h["Authorization"] = f"Bearer {token}"
    if custom_headers:
        h.update(custom_headers)
    data = None
    if payload is not None:
        data = json.dumps(payload).encode()
        h["Content-Type"] = "application/json"
    for attempt in range(12):
        req = urllib.request.Request(BASE + path, data=data, headers=h, method=method)
        try:
            with urllib.request.urlopen(req, timeout=10) as r:
                raw = r.read().decode()
                try:
                    return r.status, json.loads(raw)
                except ValueError:
                    return r.status, raw
        except urllib.error.HTTPError as e:
            raw = e.read().decode()
            code = e.code
            e.close()
            if code == 429 and retry_on_429 and attempt < 11:
                time.sleep(0.25)
                continue
            try:
                body = json.loads(raw)
            except ValueError:
                body = raw
            return code, body

def get_card(uid, token=ADMIN_TOKEN, query=""):
    q = f"?{query}" if query else ""
    return call(f"/api/cards/{uid}{q}", token=token)

def get_presence(uid, token=TERMINAL_TOKEN):
    return call(f"/api/simulator/cards/{uid}/presence", token=token)

def get_audit(uid, token=ADMIN_TOKEN, page=None, page_size=None, query=""):
    params = []
    if page is not None:
        params.append(f"page={page}")
    if page_size is not None:
        params.append(f"pageSize={page_size}")
    if query:
        params.append(query)
    q = f"?{'&'.join(params)}" if params else ""
    return call(f"/api/cards/{uid}/audit{q}", token=token)

def prepare_card(uid, balance_millimes, status="Active", label=None, reason=None, token=ADMIN_TOKEN):
    payload = {
        "balanceMillimes": balance_millimes,
        "label": label or f"Card {uid}"
    }
    if status is not None:
        payload["status"] = status
    if reason is not None:
        payload["reason"] = reason
    # LOT-3D : toute correction absolue du solde d'une carte existante exige la garde optimiste
    # expectedBalanceMillimes (428 sinon). On lit donc le solde courant avant de le réinitialiser.
    s_current, b_current = call(f"/api/cards/{uid}", token=ADMIN_TOKEN)
    if s_current == 200 and isinstance(b_current, dict):
        payload["expectedBalanceMillimes"] = b_current["balanceMillimes"]
    return call(f"/api/cards/{uid}", method="PUT", payload=payload, token=token)

def fresh_active_card(prefix, balance_millimes=10000):
    """Carte active propre au test : aucune validation antérieure, donc aucun effet de l'anti-passback
    d'une exécution précédente (relancer le script moins de 30 s après reste déterministe)."""
    uid = f"{prefix}{uuid.uuid4().hex[:8].upper()}"
    s, _ = prepare_card(uid, balance_millimes=balance_millimes, status="Active")
    if s != 200:
        raise AssertionError(f"card preparation failed for {uid}: HTTP {s}")
    return uid

def event(uid="04A1B2C3D4E5F6", event_id=None):
    return {
        "eventId": event_id or str(uuid.uuid4()),
        "cardUid": uid,
        "occurredAt": datetime.now(timezone.utc).isoformat(),
        "eventType": "TRANSPORT_VALIDATION"
    }

# ---- Lot 7.2a : journal signé du guichet (ECDSA P-256 / SHA-256, sans dépendance : la CI n'installe aucun paquet) ----
_P256_P = 0xFFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF
_P256_N = 0xFFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551
_P256_G = (0x6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296,
           0x4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5)
_P256_SPKI_PREFIX = bytes.fromhex("3059301306072a8648ce3d020106082a8648ce3d030107034200")
SALE_GENESIS = "0" * 64


def _p256_add(a, b):
    if a is None:
        return b
    if b is None:
        return a
    if a[0] == b[0] and (a[1] + b[1]) % _P256_P == 0:
        return None
    if a == b:
        lam = (3 * a[0] * a[0] - 3) * pow(2 * a[1], -1, _P256_P) % _P256_P
    else:
        lam = (b[1] - a[1]) * pow(b[0] - a[0], -1, _P256_P) % _P256_P
    x = (lam * lam - a[0] - b[0]) % _P256_P
    return x, (lam * (a[0] - x) - a[1]) % _P256_P


def _p256_mul(k, point=_P256_G):
    result = None
    while k:
        if k & 1:
            result = _p256_add(result, point)
        point = _p256_add(point, point)
        k >>= 1
    return result


class CounterSigner:
    """Clé de journal d'un guichet simulé : clé publique SPKI en Base64, signature IEEE P1363 en hexadécimal."""

    def __init__(self):
        self.private = secrets.randbelow(_P256_N - 1) + 1
        x, y = _p256_mul(self.private)
        der = _P256_SPKI_PREFIX + b"\x04" + x.to_bytes(32, "big") + y.to_bytes(32, "big")
        self.public_key = base64.b64encode(der).decode()

    def sign(self, text):
        e = int.from_bytes(hashlib.sha256(text.encode()).digest(), "big")
        while True:
            k = secrets.randbelow(_P256_N - 1) + 1
            r = _p256_mul(k)[0] % _P256_N
            s = pow(k, -1, _P256_N) * (e + r * self.private) % _P256_N
            if r and s:
                return (r.to_bytes(32, "big") + s.to_bytes(32, "big")).hex().upper()


SALE_FIELDS = ["holderId", "proofId", "profileCode", "profileLastServiceDay", "cardLastServiceDay", "productCode", "contractIndex",
               "firstServiceDay", "lastServiceDay", "originalSaleCounterCode", "originalSaleNumber", "replacedCardUid",
               "amountMillimes", "gridVersion", "cardCounter", "cardSeal", "keyVersion"]


def sale_canonical(counter_code, sale):
    """Ligne canonique JANUS-SALE/1 (format figé par SaleRulesTests.Ven01) ; un champ absent est une chaîne vide."""
    sold_ms = int(datetime.fromisoformat(sale["soldAt"]).timestamp() * 1000)
    head = ["JANUS-SALE/1", counter_code, str(sale["saleNumber"]), sale["previousHash"], str(sold_ms), sale["type"], sale["cardUid"]]
    return "|".join(head + ["" if sale.get(f) is None else str(sale[f]) for f in SALE_FIELDS])


def sale_hash(counter_code, sale):
    return hashlib.sha256(sale_canonical(counter_code, sale).encode()).hexdigest().upper()


# Lot 7.2b-2 : clé publique du guichet de démonstration, dérivée du libellé public (figée par SaleRulesTests.Ven42).
DEMO_COUNTER_KEY_LABEL = "JANUS-SIMULATION-ONLY/DEMO-COUNTER-JOURNAL/v1"


def p256_verify(public_key_b64, text, signature_hex):
    """Vérifie une signature ECDSA P-256/SHA-256 (IEEE P1363, hexadécimal) avec une clé publique SPKI en Base64."""
    der = base64.b64decode(public_key_b64)
    if not der.startswith(_P256_SPKI_PREFIX + b"\x04") or len(der) != len(_P256_SPKI_PREFIX) + 65:
        return False
    point = (int.from_bytes(der[-64:-32], "big"), int.from_bytes(der[-32:], "big"))
    raw = bytes.fromhex(signature_hex)
    r, s = int.from_bytes(raw[:32], "big"), int.from_bytes(raw[32:], "big")
    if not (0 < r < _P256_N and 0 < s < _P256_N):
        return False
    e = int.from_bytes(hashlib.sha256(text.encode()).digest(), "big")
    w = pow(s, -1, _P256_N)
    total = _p256_add(_p256_mul(e * w % _P256_N), _p256_mul(r * w % _P256_N, point))
    return total is not None and total[0] % _P256_N == r


def demo_counter_public_key():
    private = int.from_bytes(hashlib.sha256(DEMO_COUNTER_KEY_LABEL.encode()).digest(), "big")
    x, y = _p256_mul(private)
    return base64.b64encode(_P256_SPKI_PREFIX + b"\x04" + x.to_bytes(32, "big") + y.to_bytes(32, "big")).decode()


class ApiTests(unittest.TestCase):
    def setUp(self):
        # Garantit l'état nominal des cartes communes de démo avant chaque test via le rôle admin
        prepare_card("04A1B2C3D4E5F6", balance_millimes=10000, status="Active", label="Carte démo active")
        prepare_card("04DEAD00000001", balance_millimes=5000, status="Revoked", label="Carte démo révoquée")

    # --- 8 Tests de référence initiaux conservés ---
    def test_health(self):
        s, b = call("/health")
        self.assertEqual(s, 200)
        self.assertEqual(b["status"], "healthy")
        self.assertEqual(b["service"], "janus-api")

    def test_health_ready(self):
        s, b = call("/health/ready")
        self.assertEqual(s, 200)
        self.assertEqual(b["status"], "ready")
        self.assertEqual(b["service"], "janus-api")
        self.assertEqual(b["database"], "connected")

    def test_health_live(self):
        s, b = call("/health/live")
        self.assertEqual(s, 200)
        self.assertEqual(b["status"], "live")
        self.assertEqual(b["service"], "janus-api")

    def test_active_card(self):
        s, b = call("/api/validations", "POST", event(fresh_active_card("04ACT")))
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "ACCEPTED")
        self.assertFalse(b["duplicate"])

    def test_exact_replay(self):
        p = event(fresh_active_card("04RPL"))
        s1, _ = call("/api/validations", "POST", p)
        s2, b2 = call("/api/validations", "POST", p)
        self.assertEqual((s1, s2), (200, 200))
        self.assertTrue(b2["duplicate"])

    def test_changed_payload_conflicts(self):
        p = event(fresh_active_card("04CHP"))
        s1, _ = call("/api/validations", "POST", p)
        p2 = dict(p)
        p2["cardUid"] = "04DEAD00000001"
        s2, b2 = call("/api/validations", "POST", p2)
        self.assertEqual(s1, 200)
        self.assertEqual(s2, 409)
        self.assertEqual(b2["error"], "idempotency_conflict")

    def test_revoked_card(self):
        s, b = call("/api/validations", "POST", event("04DEAD00000001"))
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "REJECTED")
        self.assertEqual(b["reason"], "CARD_REVOKED")

    def test_unknown_card(self):
        s, b = call("/api/validations", "POST", event("04FFFFFFFFFFFF"))
        self.assertEqual(s, 200)
        self.assertEqual(b["reason"], "UNKNOWN_CARD")

    def test_bad_token(self):
        s, _ = call("/api/validations", "POST", event(), token="wrong")
        self.assertEqual(s, 401)

    def test_client_cannot_choose_terminal_identity(self):
        p = event(fresh_active_card("04TID"))
        p["terminalId"] = "ATTACKER"
        s, b = call("/api/validations", "POST", p)
        self.assertEqual(s, 200)
        self.assertEqual(b["terminalId"], "TERMINAL-DEMO-01")

    # --- Tests pour le débit billettique atomique ---

    def test_1_debit_accepted_with_sufficient_balance(self):
        """1. Débit accepté avec solde suffisant : vérifie le solde et la transaction créée."""
        uid = f"04DEBIT{uuid.uuid4().hex[:8].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=10000, status="Active")
        self.assertEqual(s_prep, 200)

        s0, c0 = get_card(uid)
        self.assertEqual(s0, 200)
        init_balance = c0["balanceMillimes"]
        init_tx_count = c0["transactionsCount"]
        self.assertEqual(init_balance, 10000)

        p = event(uid)
        s, b = call("/api/validations", "POST", p)
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "ACCEPTED")
        self.assertEqual(b["amountDebited"], 1500)
        self.assertEqual(b["balanceMillimes"], init_balance - 1500)

        s1, c1 = get_card(uid)
        self.assertEqual(s1, 200)
        self.assertEqual(c1["balanceMillimes"], init_balance - 1500)
        self.assertEqual(c1["transactionsCount"], init_tx_count + 1)
        last_tx = c1["transactions"][0]
        self.assertEqual(last_tx["amountMillimes"], 1500)
        self.assertEqual(last_tx["balanceAfterMillimes"], init_balance - 1500)
        self.assertEqual(last_tx["eventId"], p["eventId"])

    def test_2_insufficient_funds_rejected_balance_unchanged(self):
        """2. Solde insuffisant : rejet INSUFFICIENT_FUNDS, solde inchangé, aucune transaction."""
        uid = f"04LOW{uuid.uuid4().hex[:9].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=500, status="Active")
        self.assertEqual(s_prep, 200)

        s0, c0 = get_card(uid)
        self.assertEqual(s0, 200)
        init_balance = c0["balanceMillimes"]
        init_tx_count = c0["transactionsCount"]
        self.assertLess(init_balance, 1500)

        s, b = call("/api/validations", "POST", event(uid))
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "REJECTED")
        self.assertEqual(b["reason"], "INSUFFICIENT_FUNDS")
        self.assertEqual(b.get("amountDebited", 0), 0)

        s1, c1 = get_card(uid)
        self.assertEqual(s1, 200)
        self.assertEqual(c1["balanceMillimes"], init_balance)
        self.assertEqual(c1["transactionsCount"], init_tx_count)

    def test_3_revoked_card_no_debit(self):
        """3. Carte révoquée : aucun débit, solde inchangé, aucune transaction financière."""
        uid = f"04REV{uuid.uuid4().hex[:9].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=5000, status="Revoked")
        self.assertEqual(s_prep, 200)

        s0, c0 = get_card(uid)
        self.assertEqual(s0, 200)
        init_balance = c0["balanceMillimes"]
        init_tx_count = c0["transactionsCount"]

        s, b = call("/api/validations", "POST", event(uid))
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "REJECTED")
        self.assertEqual(b["reason"], "CARD_REVOKED")

        s1, c1 = get_card(uid)
        self.assertEqual(s1, 200)
        self.assertEqual(c1["balanceMillimes"], init_balance)
        self.assertEqual(c1["transactionsCount"], init_tx_count)

    def test_4_unknown_card_no_debit(self):
        """4. Carte inconnue : aucun débit, carte introuvable."""
        s, b = call("/api/validations", "POST", event("04FFFFFFFFFFFF"))
        self.assertEqual(s, 200)
        self.assertEqual(b["decision"], "REJECTED")
        self.assertEqual(b["reason"], "UNKNOWN_CARD")

        s_card, _ = get_card("04FFFFFFFFFFFF")
        self.assertEqual(s_card, 404)

    def test_5_exact_replay_single_debit(self):
        """5. Rejeu exact : un seul débit financier même avec plusieurs transmissions."""
        uid = f"04REP{uuid.uuid4().hex[:9].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=10000, status="Active")
        self.assertEqual(s_prep, 200)

        s0, c0 = get_card(uid)
        init_balance = c0["balanceMillimes"]
        init_tx_count = c0["transactionsCount"]

        p = event(uid)
        s1, b1 = call("/api/validations", "POST", p)
        self.assertEqual(s1, 200)
        self.assertFalse(b1["duplicate"])

        s2, b2 = call("/api/validations", "POST", p)
        self.assertEqual(s2, 200)
        self.assertTrue(b2["duplicate"])

        s1, c1 = get_card(uid)
        self.assertEqual(c1["balanceMillimes"], init_balance - 1500)
        self.assertEqual(c1["transactionsCount"], init_tx_count + 1)

    def test_6_changed_payload_conflict_single_debit(self):
        """6. Même eventId avec payload différent : conflit 409 et un seul débit pour la première carte."""
        eid = str(uuid.uuid4())
        card_a = f"04CNFA{uuid.uuid4().hex[:8].upper()}"
        card_b = f"04CNFB{uuid.uuid4().hex[:8].upper()}"
        prepare_card(card_a, balance_millimes=10000, status="Active")
        prepare_card(card_b, balance_millimes=5000, status="Revoked")

        s0_a, c0_a = get_card(card_a)
        s0_r, c0_r = get_card(card_b)

        p1 = event(card_a, event_id=eid)
        s1, b1 = call("/api/validations", "POST", p1)
        self.assertEqual(s1, 200)

        p2 = dict(p1)
        p2["cardUid"] = card_b
        s2, b2 = call("/api/validations", "POST", p2)
        self.assertEqual(s2, 409)
        self.assertEqual(b2["error"], "idempotency_conflict")

        _, c1_a = get_card(card_a)
        _, c1_r = get_card(card_b)
        self.assertEqual(c1_a["balanceMillimes"], c0_a["balanceMillimes"] - 1500)
        self.assertEqual(c1_r["balanceMillimes"], c0_r["balanceMillimes"])
        self.assertEqual(c1_r["transactionsCount"], c0_r["transactionsCount"])

    def test_7_concurrent_exact_replay_single_debit(self):
        """7. Deux requêtes concurrentes utilisant le même événement : exactement un seul débit."""
        uid = f"04CREP{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        s0, c0 = get_card(uid)
        init_balance = c0["balanceMillimes"]
        init_tx_count = c0["transactionsCount"]

        p = event(uid)
        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
            f1 = executor.submit(call, "/api/validations", "POST", p)
            f2 = executor.submit(call, "/api/validations", "POST", p)
            r1 = f1.result()
            r2 = f2.result()

        self.assertEqual(r1[0], 200)
        self.assertEqual(r2[0], 200)
        duplicates = [r1[1]["duplicate"], r2[1]["duplicate"]]
        self.assertIn(True, duplicates)
        self.assertIn(False, duplicates)

        _, c1 = get_card(uid)
        self.assertEqual(c1["balanceMillimes"], init_balance - 1500)
        self.assertEqual(c1["transactionsCount"], init_tx_count + 1)

    def test_8_concurrent_distinct_events_exceeding_balance(self):
        """8. Deux événements distincts concurrents dont le cumul dépasse le solde :
           Solde initial 2000 millimes, tarif 1500. Au plus un débit accepté, solde final 500, JAMAIS négatif."""
        uid = f"04RACE{uuid.uuid4().hex[:8].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=2000, status="Active", label="Carte test concurrence")
        self.assertEqual(s_prep, 200)

        s0, c0 = get_card(uid)
        self.assertEqual(s0, 200)
        self.assertEqual(c0["balanceMillimes"], 2000)
        self.assertEqual(c0["transactionsCount"], 0)

        p1 = event(uid)
        p2 = event(uid)

        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
            f1 = executor.submit(call, "/api/validations", "POST", p1)
            f2 = executor.submit(call, "/api/validations", "POST", p2)
            r1 = f1.result()
            r2 = f2.result()

        self.assertEqual(r1[0], 200)
        self.assertEqual(r2[0], 200)
        decisions = [r1[1]["decision"], r2[1]["decision"]]
        self.assertIn("ACCEPTED", decisions)
        self.assertIn("REJECTED", decisions)

        _, c1 = get_card(uid)
        self.assertEqual(c1["balanceMillimes"], 500)
        self.assertGreaterEqual(c1["balanceMillimes"], 0)
        self.assertEqual(c1["transactionsCount"], 1)

    def test_9_failed_operation_no_partial_financial_write(self):
        """9. Échec de validation d'entrée : aucune écriture financière partielle."""
        uid = f"04FAIL{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")
        s0, c0 = get_card(uid)

        # EventId vide
        p_bad = {"eventId": "00000000-0000-0000-0000-000000000000", "cardUid": uid, "eventType": "TRANSPORT_VALIDATION"}
        s, b = call("/api/validations", "POST", p_bad)
        self.assertEqual(s, 400)

        # Type d'événement non supporté
        p_unsupported = {"eventId": str(uuid.uuid4()), "cardUid": uid, "eventType": "PARKING_ACCESS"}
        s2, b2 = call("/api/validations", "POST", p_unsupported)
        self.assertEqual(s2, 400)

        s1, c1 = get_card(uid)
        self.assertEqual(c1["balanceMillimes"], c0["balanceMillimes"])
        self.assertEqual(c1["transactionsCount"], c0["transactionsCount"])

    def test_10_missing_or_invalid_card_endpoint_protection(self):
        """10. Séparation stricte des rôles : le terminal ne peut pas administrer les cartes."""
        # Consultation sans token ou avec mauvais token -> 401
        s, _ = call("/api/cards/04A1B2C3D4E5F6", token="bad")
        self.assertEqual(s, 401)

        s_no_tok, _ = call("/api/cards/04A1B2C3D4E5F6", token=None)
        self.assertEqual(s_no_tok, 401)

        # PUT avec token terminal -> 403 Forbidden (Terminal credential rejeté)
        s_put_terminal, b_put_terminal = call("/api/cards/04A1B2C3D4E5F6", method="PUT", payload={"balanceMillimes": 10000}, token=TERMINAL_TOKEN)
        self.assertEqual(s_put_terminal, 403)
        self.assertEqual(b_put_terminal.get("error"), "forbidden")

        # PUT sans token -> 401 Unauthorized
        s_put_bad, _ = call("/api/cards/04A1B2C3D4E5F6", method="PUT", payload={"balanceMillimes": 10000}, token="bad")
        self.assertEqual(s_put_bad, 401)

        # GET /api/cards/{uid}/audit avec token terminal -> 403 Forbidden
        s_audit_terminal, b_audit_terminal = call("/api/cards/04A1B2C3D4E5F6/audit", token=TERMINAL_TOKEN)
        self.assertEqual(s_audit_terminal, 403)
        self.assertEqual(b_audit_terminal.get("error"), "forbidden")

        # GET /api/cards/{uid}/audit sans token ou mauvais token -> 401 Unauthorized
        s_audit_bad, _ = call("/api/cards/04A1B2C3D4E5F6/audit", token="bad")
        self.assertEqual(s_audit_bad, 401)

        # POST /api/validations avec token Admin -> 403 Forbidden ou 401 Unauthorized
        s_post_admin, _ = call("/api/validations", method="POST", payload=event(), token=ADMIN_TOKEN)
        self.assertIn(s_post_admin, (401, 403))

    def test_11_concurrent_different_payloads_conflict_single_debit(self):
        """11. Deux requêtes concurrentes avec le MÊME eventId mais des payloads DIFFÉRENTS :
           Exactement une gagne (200), l'autre reçoit un conflit (409), exactement un seul débit."""
        eid = str(uuid.uuid4())
        card_a = f"04RACA{uuid.uuid4().hex[:8].upper()}"
        card_b = f"04RACB{uuid.uuid4().hex[:8].upper()}"
        prepare_card(card_a, balance_millimes=10000, status="Active")
        prepare_card(card_b, balance_millimes=10000, status="Active")

        s0_a, c0_a = get_card(card_a)
        s0_b, c0_b = get_card(card_b)
        self.assertEqual((s0_a, s0_b), (200, 200))
        self.assertEqual((c0_a["balanceMillimes"], c0_b["balanceMillimes"]), (10000, 10000))
        self.assertEqual((c0_a["transactionsCount"], c0_b["transactionsCount"]), (0, 0))

        p1 = event(card_a, event_id=eid)
        p2 = event(card_b, event_id=eid)

        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
            f1 = executor.submit(call, "/api/validations", "POST", p1)
            f2 = executor.submit(call, "/api/validations", "POST", p2)
            r1 = f1.result()
            r2 = f2.result()

        status_codes = [r1[0], r2[0]]
        self.assertIn(200, status_codes)
        self.assertIn(409, status_codes)

        # Identifier la carte gagnante et la carte perdante
        if r1[0] == 200:
            win_card, lose_card = card_a, card_b
            err_body = r2[1]
        else:
            win_card, lose_card = card_b, card_a
            err_body = r1[1]

        self.assertEqual(err_body.get("error"), "idempotency_conflict")

        # Vérifier les soldes et transactions finales
        _, c1_win = get_card(win_card)
        _, c1_lose = get_card(lose_card)

        # La carte gagnante est débitée de 1500 millimes et a 1 transaction financière
        self.assertEqual(c1_win["balanceMillimes"], 8500)
        self.assertEqual(c1_win["transactionsCount"], 1)
        self.assertEqual(c1_win["transactions"][0]["eventId"], eid)
        self.assertEqual(c1_win["transactions"][0]["amountMillimes"], 1500)

        # La carte perdante n'est JAMAIS débitée et n'a aucune transaction
        self.assertEqual(c1_lose["balanceMillimes"], 10000)
        self.assertEqual(c1_lose["transactionsCount"], 0)

    def test_12_transactions_pagination(self):
        """12. Pagination de l'historique des transactions sur GET /api/cards/{uid}."""
        uid = f"04PAGE{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        # Effectuer deux débits sur deux bornes distinctes pour respecter l'anti-passback
        s_v1, b_v1 = call("/api/validations", "POST", event(uid), token=TERMINAL_TOKEN)
        self.assertEqual(s_v1, 200)
        self.assertEqual(b_v1["decision"], "ACCEPTED")
        s_v2, b_v2 = call("/api/validations", "POST", event(uid), token=TERMINAL_02_TOKEN)
        self.assertEqual(s_v2, 200)
        self.assertEqual(b_v2["decision"], "ACCEPTED")

        # Requête avec limit=1, offset=0
        s, b = get_card(uid, query="limit=1&offset=0")
        self.assertEqual(s, 200)
        self.assertEqual(b["transactionsCount"], 2)
        self.assertEqual(b["limit"], 1)
        self.assertEqual(b["offset"], 0)
        self.assertEqual(len(b["transactions"]), 1)

        # Requête avec limit=1, offset=1
        s2, b2 = get_card(uid, query="limit=1&offset=1")
        self.assertEqual(s2, 200)
        self.assertEqual(len(b2["transactions"]), 1)
        self.assertNotEqual(b["transactions"][0]["id"], b2["transactions"][0]["id"])

    # --- Nouveaux tests pour l'intégrité des statuts et l'audit administratif ---

    def test_13_audit_revocation_preserved_on_balance_update(self):
        """Test A — Conservation d'une révocation :
           Modifier uniquement le solde d'une carte révoquée ne la réactive pas, et l'audit indique Revoked -> Revoked."""
        uid = f"04REVA{uuid.uuid4().hex[:8].upper()}"
        s0, _ = prepare_card(uid, balance_millimes=5000, status="Revoked", label="Carte révoquée initiale")
        self.assertEqual(s0, 200)

        # Mise à jour du solde SANS fournir status
        s_up, b_up = prepare_card(uid, balance_millimes=8000, status=None, label="Carte révoquée solde maj")
        self.assertEqual(s_up, 200)
        self.assertEqual(b_up["status"], "Revoked")
        self.assertEqual(b_up["balanceMillimes"], 8000)

        # Vérification de l'état de la carte (GET /api/cards/{uid} sans auditLogs)
        _, card = get_card(uid)
        self.assertEqual(card["status"], "Revoked")
        self.assertEqual(card["balanceMillimes"], 8000)
        self.assertNotIn("auditLogs", card)

        # Vérification du journal d'audit via GET /api/cards/{uid}/audit (réservé admin)
        s_aud, aud_body = get_audit(uid)
        self.assertEqual(s_aud, 200)
        self.assertGreaterEqual(aud_body["totalCount"], 2)
        latest_audit = aud_body["items"][0]
        self.assertEqual(latest_audit["action"], "ADMIN_CARD_UPDATED")
        self.assertEqual(latest_audit["previousStatus"], "Revoked")
        self.assertEqual(latest_audit["newStatus"], "Revoked")
        self.assertEqual(latest_audit["previousBalanceMillimes"], 5000)
        self.assertEqual(latest_audit["newBalanceMillimes"], 8000)

    def test_14_audit_active_status_preserved_on_balance_update(self):
        """Test B — Conservation d'un statut actif :
           Modifier uniquement le solde d'une carte active conserve son statut Active et trace Active -> Active."""
        uid = f"04ACTB{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=6000, status="Active")

        # Mise à jour du solde sans spécifier de statut
        s_up, b_up = prepare_card(uid, balance_millimes=9000, status=None)
        self.assertEqual(s_up, 200)
        self.assertEqual(b_up["status"], "Active")

        _, card = get_card(uid)
        self.assertEqual(card["status"], "Active")
        self.assertNotIn("auditLogs", card)

        s_aud, aud_body = get_audit(uid)
        self.assertEqual(s_aud, 200)
        latest_audit = aud_body["items"][0]
        self.assertEqual(latest_audit["previousStatus"], "Active")
        self.assertEqual(latest_audit["newStatus"], "Active")
        self.assertEqual(latest_audit["previousBalanceMillimes"], 6000)
        self.assertEqual(latest_audit["newBalanceMillimes"], 9000)

    def test_15_audit_creation_defaults_to_active(self):
        """Test C — Création sans statut explicite :
           Créer une carte sans fournir Status l'initialise à Active et trace NewStatus=Active sans PreviousStatus."""
        uid = f"04NEWC{uuid.uuid4().hex[:8].upper()}"
        s, b = prepare_card(uid, balance_millimes=3500, status=None)
        self.assertEqual(s, 200)
        self.assertEqual(b["status"], "Active")
        self.assertEqual(b["balanceMillimes"], 3500)

        _, card = get_card(uid)
        self.assertEqual(card["status"], "Active")
        self.assertNotIn("auditLogs", card)

        s_aud, aud_body = get_audit(uid)
        self.assertEqual(s_aud, 200)
        latest_audit = aud_body["items"][0]
        self.assertEqual(latest_audit["action"], "ADMIN_CARD_CREATED")
        self.assertIsNone(latest_audit["previousStatus"])
        self.assertIsNone(latest_audit["previousBalanceMillimes"])
        self.assertEqual(latest_audit["newStatus"], "Active")
        self.assertEqual(latest_audit["newBalanceMillimes"], 3500)

    def test_16_audit_explicit_status_transitions(self):
        """Test D — Changement explicite de statut :
           Vérifie le passage explicite de Active à Revoked, puis de Revoked à Active."""
        uid = f"04CHGD{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=4000, status="Active")

        # 1. Révocation explicite
        s_rev, b_rev = prepare_card(uid, balance_millimes=4000, status="Revoked")
        self.assertEqual(s_rev, 200)
        self.assertEqual(b_rev["status"], "Revoked")

        _, card_rev = get_card(uid)
        self.assertEqual(card_rev["status"], "Revoked")
        self.assertNotIn("auditLogs", card_rev)

        s_aud_rev, aud_rev_body = get_audit(uid)
        self.assertEqual(s_aud_rev, 200)
        audit_rev = aud_rev_body["items"][0]
        self.assertEqual(audit_rev["previousStatus"], "Active")
        self.assertEqual(audit_rev["newStatus"], "Revoked")

        # 2. Réactivation explicite (insensible à la casse 'active')
        s_act, b_act = prepare_card(uid, balance_millimes=4000, status="active")
        self.assertEqual(s_act, 200)
        self.assertEqual(b_act["status"], "Active")

        _, card_act = get_card(uid)
        self.assertEqual(card_act["status"], "Active")
        self.assertNotIn("auditLogs", card_act)

        s_aud_act, aud_act_body = get_audit(uid)
        self.assertEqual(s_aud_act, 200)
        audit_act = aud_act_body["items"][0]
        self.assertEqual(audit_act["previousStatus"], "Revoked")
        self.assertEqual(audit_act["newStatus"], "Active")

    def test_17_invalid_status_rejected_with_400(self):
        """Test E — Statut invalide :
           Envoyer un statut non reconnu renvoie HTTP 400 et ne modifie ni la carte ni son journal d'audit."""
        uid = f"04INVE{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=5000, status="Active")
        _, card_before = get_card(uid)
        self.assertNotIn("auditLogs", card_before)

        s_aud_b, aud_before = get_audit(uid)
        self.assertEqual(s_aud_b, 200)
        audits_count_before = aud_before["totalCount"]

        # Requête avec statut inconnu
        payload = {"balanceMillimes": 7000, "status": "SUSPENDED_UNKNOWN"}
        s, b = call(f"/api/cards/{uid}", method="PUT", payload=payload, token=ADMIN_TOKEN)
        self.assertEqual(s, 400)
        self.assertEqual(b.get("error"), "invalid_status")

        # Vérification qu'aucune modification n'a eu lieu
        _, card_after = get_card(uid)
        self.assertEqual(card_after["status"], "Active")
        self.assertEqual(card_after["balanceMillimes"], 5000)
        self.assertNotIn("auditLogs", card_after)

        s_aud_a, aud_after = get_audit(uid)
        self.assertEqual(s_aud_a, 200)
        self.assertEqual(aud_after["totalCount"], audits_count_before)

    def test_18_audit_reason_independent_of_label(self):
        """Test F — Motif d'audit indépendant du libellé :
           Envoyer Reason explicite est tracé dans CardAuditLogs sans affecter le Label commercial de la carte."""
        uid = f"04RSNF{uuid.uuid4().hex[:8].upper()}"
        s, b = prepare_card(uid, balance_millimes=7500, status="Active",
                            label="Pass Navigo Démo #99",
                            reason="Remboursement suite réclamation voyageur #1042")
        self.assertEqual(s, 200)
        self.assertEqual(b["label"], "Pass Navigo Démo #99")

        _, card = get_card(uid)
        self.assertEqual(card["label"], "Pass Navigo Démo #99")
        self.assertNotIn("auditLogs", card)

        # Test endpoint dédié GET /api/cards/{uid}/audit avec token administrateur
        s_aud, audit_body = get_audit(uid)
        self.assertEqual(s_aud, 200)
        self.assertEqual(audit_body["cardUid"], uid)
        self.assertGreaterEqual(audit_body["totalCount"], 1)
        latest_audit = audit_body["items"][0]
        self.assertEqual(latest_audit["reason"], "Remboursement suite réclamation voyageur #1042")
        self.assertNotEqual(latest_audit["reason"], card["label"])

    def test_19_audit_endpoint_permissions_and_pagination(self):
        """Test G — Sécurité d'accès et pagination sur GET /api/cards/{uid}/audit :
           - Terminal credentials -> 403 Forbidden sur /audit.
           - Mauvais token ou absence de token -> 401 Unauthorized sur /audit.
           - Terminal credentials sur GET /api/cards/{uid} -> 200 sans auditLogs.
           - Admin credentials -> 200 OK sur /audit avec pagination (limit, offset, totalCount, auditLogs)."""
        uid = f"04SECG{uuid.uuid4().hex[:8].upper()}"
        # 1. Création puis 2 modifications pour accumuler 3 traces d'audit
        prepare_card(uid, balance_millimes=1000, status="Active", reason="Création carte")
        prepare_card(uid, balance_millimes=2000, reason="Recharge 1")
        prepare_card(uid, balance_millimes=3000, reason="Recharge 2")

        # 2. Terminal token sur GET /api/cards/{uid}/audit -> 403 Forbidden
        s_term, b_term = get_audit(uid, token=TERMINAL_TOKEN)
        self.assertEqual(s_term, 403)
        self.assertEqual(b_term.get("error"), "forbidden")
        self.assertIn("Terminal credentials cannot view", b_term.get("message", ""))

        # 3. Bad token / Missing token sur GET /api/cards/{uid}/audit -> 401 Unauthorized
        s_bad, _ = get_audit(uid, token="bad-token")
        self.assertEqual(s_bad, 401)
        s_none, _ = get_audit(uid, token=None)
        self.assertEqual(s_none, 401)

        # 4. JANUS-SEC-002: Terminal token sur GET /api/cards/{uid} -> 403 Forbidden (protection anti-BOLA)
        s_card_term, b_card_term = get_card(uid, token=TERMINAL_TOKEN)
        self.assertEqual(s_card_term, 403)
        self.assertEqual(b_card_term.get("error"), "forbidden")

        # 4b. Terminal token sur GET /api/simulator/cards/{uid}/presence -> 200 OK (présence sans solde)
        s_pres, b_pres = get_presence(uid, token=TERMINAL_TOKEN)
        self.assertEqual(s_pres, 200)
        self.assertEqual(b_pres["uid"], uid)
        self.assertNotIn("balanceMillimes", b_pres)

        # 4c. Admin token sur GET /api/cards/{uid} -> 200 OK sans auditLogs
        s_card_admin, b_card_admin = get_card(uid, token=ADMIN_TOKEN)
        self.assertEqual(s_card_admin, 200)
        self.assertEqual(b_card_admin["uid"], uid)
        self.assertNotIn("auditLogs", b_card_admin)

        # 5. Admin token sur GET /api/cards/{uid}/audit -> 200 OK avec pagination
        s_aud, b_aud = get_audit(uid, token=ADMIN_TOKEN)
        self.assertEqual(s_aud, 200)
        self.assertEqual(b_aud["cardUid"], uid)
        self.assertEqual(b_aud["totalCount"], 3)
        self.assertEqual(len(b_aud["items"]), 3)

        # Test pagination page=1, pageSize=1
        s_p1, b_p1 = get_audit(uid, page=1, page_size=1)
        self.assertEqual(s_p1, 200)
        self.assertEqual(b_p1["page"], 1)
        self.assertEqual(b_p1["pageSize"], 1)
        self.assertEqual(b_p1["totalPages"], 3)
        self.assertEqual(b_p1["totalCount"], 3)
        self.assertEqual(len(b_p1["items"]), 1)
        self.assertEqual(b_p1["items"][0]["reason"], "Recharge 2")
        first_id = b_p1["items"][0]["id"]

        # Test pagination page=2, pageSize=1
        s_p2, b_p2 = get_audit(uid, page=2, page_size=1)
        self.assertEqual(s_p2, 200)
        self.assertEqual(b_p2["page"], 2)
        self.assertEqual(b_p2["pageSize"], 1)
        self.assertEqual(len(b_p2["items"]), 1)
        self.assertEqual(b_p2["items"][0]["reason"], "Recharge 1")
        self.assertNotEqual(first_id, b_p2["items"][0]["id"])

    # --- Tests Anti-Passback ---

    def test_20_anti_passback_same_terminal_rejected(self):
        """20. Anti-passback : Deux validations successives sur la même borne sont refusées (PASSBACK_VIOLATION), aucun débit supplémentaire."""
        uid = f"04APB{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        # 1er passage : Accepté
        s1, b1 = call("/api/validations", "POST", event(uid), token=TERMINAL_TOKEN)
        self.assertEqual(s1, 200)
        self.assertEqual(b1["decision"], "ACCEPTED")
        self.assertEqual(b1.get("amountDebited"), 1500)
        self.assertFalse(b1["duplicate"])

        # 2ème passage immédiat sur la même borne : Refusé pour PASSBACK_VIOLATION
        s2, b2 = call("/api/validations", "POST", event(uid), token=TERMINAL_TOKEN)
        self.assertEqual(s2, 200)
        self.assertEqual(b2["decision"], "REJECTED")
        self.assertEqual(b2["reason"], "PASSBACK_VIOLATION")
        self.assertEqual(b2.get("amountDebited", 0), 0)
        self.assertFalse(b2["duplicate"])

        # Contrôle solde et transactions : exactement 1 débit de 1500 millimes
        s_card, card = get_card(uid)
        self.assertEqual(s_card, 200)
        self.assertEqual(card["balanceMillimes"], 8500)
        self.assertEqual(card["transactionsCount"], 1)

    def test_21_anti_passback_different_terminal_accepted(self):
        """21. Anti-passback : Deux validations sur deux bornes distinctes sont autorisées sans blocage local."""
        uid = f"04APBD{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        # 1er passage sur Borne 1 (TERMINAL-DEMO-01)
        s1, b1 = call("/api/validations", "POST", event(uid), token=TERMINAL_TOKEN)
        self.assertEqual(s1, 200)
        self.assertEqual(b1["decision"], "ACCEPTED")
        self.assertEqual(b1["terminalId"], "TERMINAL-DEMO-01")

        # 2ème passage immédiat sur Borne 2 (TERMINAL-DEMO-02)
        s2, b2 = call("/api/validations", "POST", event(uid), token=TERMINAL_02_TOKEN)
        self.assertEqual(s2, 200)
        self.assertEqual(b2["decision"], "ACCEPTED")
        self.assertEqual(b2["terminalId"], "TERMINAL-DEMO-02")

        # Contrôle solde et transactions : 2 débits légitimes
        s_card, card = get_card(uid)
        self.assertEqual(s_card, 200)
        self.assertEqual(card["balanceMillimes"], 7000)
        self.assertEqual(card["transactionsCount"], 2)

    def test_22_anti_passback_idempotent_replay_prevails(self):
        """22. Priorité de l'idempotence : Un rejeu exact du même événement retourne le résultat idempotent et n'est pas bloqué par l'anti-passback."""
        uid = f"04APBR{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        p = event(uid)
        # 1er envoi
        s1, b1 = call("/api/validations", "POST", p, token=TERMINAL_TOKEN)
        self.assertEqual(s1, 200)
        self.assertEqual(b1["decision"], "ACCEPTED")
        self.assertFalse(b1["duplicate"])

        # Rejeu exact du même événement
        s2, b2 = call("/api/validations", "POST", p, token=TERMINAL_TOKEN)
        self.assertEqual(s2, 200)
        self.assertEqual(b2["decision"], "ACCEPTED")
        self.assertTrue(b2["duplicate"])
        self.assertEqual(b2["reason"], "ACTIVE_CARD")

        # Contrôle solde et transactions : 1 seul débit
        s_card, card = get_card(uid)
        self.assertEqual(s_card, 200)
        self.assertEqual(card["balanceMillimes"], 8500)
        self.assertEqual(card["transactionsCount"], 1)

    def test_23_anti_passback_concurrent_requests_single_debit(self):
        """23. Anti-passback sous concurrence réelle : Deux requêtes distinctes pour la même carte sur la même borne mènent à 1 seul débit et 1 refus PASSBACK_VIOLATION."""
        uid = f"04APBC{uuid.uuid4().hex[:8].upper()}"
        prepare_card(uid, balance_millimes=10000, status="Active")

        p1 = event(uid)
        p2 = event(uid)

        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as executor:
            f1 = executor.submit(call, "/api/validations", "POST", p1, token=TERMINAL_TOKEN)
            f2 = executor.submit(call, "/api/validations", "POST", p2, token=TERMINAL_TOKEN)
            r1 = f1.result()
            r2 = f2.result()

        decisions = [r1[1]["decision"], r2[1]["decision"]]
        self.assertIn("ACCEPTED", decisions)
        self.assertIn("REJECTED", decisions)

        rejected_body = r1[1] if r1[1]["decision"] == "REJECTED" else r2[1]
        self.assertEqual(rejected_body["reason"], "PASSBACK_VIOLATION")

        # Vérification finale du solde et du nombre de transactions
        s_card, card = get_card(uid)
        self.assertEqual(s_card, 200)
        self.assertEqual(card["balanceMillimes"], 8500)
        self.assertEqual(card["transactionsCount"], 1)

    # --- Nouveaux tests Lot 2 : Sécurité applicative, authentification et autorisations ---

    def test_24_terminal_02_can_read_card_details(self):
        """24. JANUS-SEC-002 : TERMINAL-DEMO-02 est rejeté avec 403 sur /api/cards/{uid} (anti-BOLA) mais peut vérifier la présence via /api/simulator/cards/{uid}/presence."""
        uid = "04A1B2C3D4E5F6"
        s_bola, b_bola = get_card(uid, token=TERMINAL_02_TOKEN)
        self.assertEqual(s_bola, 403)
        self.assertEqual(b_bola.get("error"), "forbidden")

        s_pres, b_pres = get_presence(uid, token=TERMINAL_02_TOKEN)
        self.assertEqual(s_pres, 200)
        self.assertEqual(b_pres["uid"], uid)
        self.assertNotIn("balanceMillimes", b_pres)

    def test_25_card_inventory_endpoint_security(self):
        """25. SEC-01 : GET /api/cards exige les droits administrateur (refus anonyme 401 et terminal 403)."""
        # Anonyme -> 401
        s_anon, b_anon = call("/api/cards", token=None)
        self.assertEqual(s_anon, 401)
        self.assertEqual(b_anon.get("error"), "unauthorized")

        # Terminal 1 -> 403
        s_term1, b_term1 = call("/api/cards", token=TERMINAL_TOKEN)
        self.assertEqual(s_term1, 403)
        self.assertEqual(b_term1.get("error"), "forbidden")

        # Terminal 2 -> 403
        s_term2, b_term2 = call("/api/cards", token=TERMINAL_02_TOKEN)
        self.assertEqual(s_term2, 403)
        self.assertEqual(b_term2.get("error"), "forbidden")

        # Admin -> 200
        s_admin, b_admin = call("/api/cards", token=ADMIN_TOKEN)
        self.assertEqual(s_admin, 200)
        self.assertIsInstance(b_admin["items"], list)
        self.assertTrue(len(b_admin["items"]) > 0)

        # L'ancien doublon /api/demo/cards n'existe plus
        self.assertEqual(call("/api/demo/cards", token=ADMIN_TOKEN)[0], 404)

    def test_26_metrics_endpoint_security(self):
        """26. SEC-05 : GET /metrics protégé contre l'accès anonyme (401) et terminal (403), accessible par l'admin (200)."""
        # Anonyme -> 401
        s_anon, b_anon = call("/metrics", token=None)
        self.assertEqual(s_anon, 401)

        # Terminal -> 403
        s_term, b_term = call("/metrics", token=TERMINAL_TOKEN)
        self.assertEqual(s_term, 403)

        # Admin -> 200
        s_admin, b_admin = call("/metrics", token=ADMIN_TOKEN)
        self.assertEqual(s_admin, 200)

    def test_27_admin_audit_actor_logged_from_principal(self):
        """27. SEC-06 : La modification administrative d'une carte renseigne l'acteur dans l'audit trail."""
        uid = f"04SEC6{uuid.uuid4().hex[:8].upper()}"
        s_prep, _ = prepare_card(uid, balance_millimes=4000, label="Actor Audit Test", reason="Vérification imputabilité", token=ADMIN_TOKEN)
        self.assertEqual(s_prep, 200)

        s_aud, b_aud = get_audit(uid, token=ADMIN_TOKEN)
        self.assertEqual(s_aud, 200)
        self.assertGreaterEqual(b_aud["totalCount"], 1)
        self.assertEqual(b_aud["items"][0]["actor"], "ADMIN")

    def test_28_scraper_role_least_privilege(self):
        """28. REV-01 : Le jeton de scraping Prometheus accède uniquement à /metrics et reçoit 403 sur tous les autres endpoints."""
        s_met, b_met = call("/metrics", token=SCRAPE_TOKEN)
        self.assertEqual(s_met, 200)
        self.assertIn("janus_validations_total", b_met)

        self.assertEqual(call("/api/cards/04A1B2C3D4E5F6", token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/cards/04A1B2C3D4E5F6", method="PUT", payload={"balanceMillimes": 5000}, token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/cards/04A1B2C3D4E5F6/audit", token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/cards", token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/simulator/cards", token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/dashboard/summary", token=SCRAPE_TOKEN)[0], 403)
        self.assertEqual(call("/api/validations", method="POST", payload=event(), token=SCRAPE_TOKEN)[0], 403)

    def test_29_dashboard_summary_and_simulator_cards_endpoints(self):
        """29. REV-02 / LOT-3C : /api/dashboard/summary est réservé à l'Admin (403 pour les bornes) ; /api/simulator/cards reste accessible aux bornes."""
        # Anonyme -> 401
        self.assertEqual(call("/api/dashboard/summary", token=None)[0], 401)
        self.assertEqual(call("/api/simulator/cards", token=None)[0], 401)

        # Terminal 1 & 2 -> 403 (agrégats financiers réservés à l'administration)
        self.assertEqual(call("/api/dashboard/summary", token=TERMINAL_TOKEN)[0], 403)
        self.assertEqual(call("/api/dashboard/summary", token=TERMINAL_02_TOKEN)[0], 403)

        # Admin -> 200 sur /api/dashboard/summary
        s_dash, b_dash = call("/api/dashboard/summary", token=ADMIN_TOKEN)
        self.assertEqual(s_dash, 200)
        self.assertIn("totalValidations", b_dash)
        self.assertIn("acceptedValidations", b_dash)
        self.assertIn("rejectedValidations", b_dash)
        self.assertIn("conflictValidations", b_dash)
        self.assertIn("totalDebitedMillimes", b_dash)
        self.assertIn("activeCardsCount", b_dash)

        # Terminal 2 -> 200 sur /api/simulator/cards avec champs strictement minimaux (sans balanceMillimes) et pagination
        s_sim, b_sim = call("/api/simulator/cards?limit=1&offset=0", token=TERMINAL_02_TOKEN)
        self.assertEqual(s_sim, 200)
        self.assertIsInstance(b_sim, list)
        self.assertEqual(len(b_sim), 1)
        first = b_sim[0]
        self.assertEqual(set(first.keys()), {"uid", "status", "label"})
        self.assertNotIn("balanceMillimes", first)

    def test_30_malformed_and_non_bearer_headers_telemetry(self):
        """30. REV-07 : Les en-têtes Authorization absents, non-Bearer ou Bearer vides sont rejetés (401) et tracés dans janus_security_auth_failures_total."""
        s_missing, _ = call("/api/cards/04A1B2C3D4E5F6", token=None)
        self.assertEqual(s_missing, 401)

        s_basic, _ = call("/api/cards/04A1B2C3D4E5F6", token=None, custom_headers={"Authorization": "Basic dGVzdDp0ZXN0"})
        self.assertEqual(s_basic, 401)

        s_empty, _ = call("/api/cards/04A1B2C3D4E5F6", token=None, custom_headers={"Authorization": "Bearer   "})
        self.assertEqual(s_empty, 401)

        expected_reasons = {'reason="missing_token"', 'reason="non_bearer"', 'reason="malformed_header"'}
        raw_metrics = ""
        deadline = time.time() + 3.0
        while time.time() < deadline:
            s_met, raw_metrics = call("/metrics", token=SCRAPE_TOKEN)
            self.assertEqual(s_met, 200)
            if all(r in raw_metrics for r in expected_reasons):
                break
            time.sleep(0.2)
        else:
            missing = [r for r in expected_reasons if r not in raw_metrics]
            self.fail(f"Prometheus metrics timed out waiting for: {missing}. Last raw_metrics extract:\n{raw_metrics[:1500]}")

        self.assertIn("janus_security_auth_failures_total", raw_metrics)
        for r in expected_reasons:
            self.assertIn(r, raw_metrics)

    def test_31_nginx_security_headers_and_server_tokens(self):
        """31. JANUS-SEC-016 : Vérification des en-têtes de sécurité Nginx et masquage des versions."""
        web_base = os.environ.get("JANUS_WEB_URL", "http://localhost:4280")
        req = urllib.request.Request(web_base + "/")
        try:
            with urllib.request.urlopen(req, timeout=5) as resp:
                headers = {k.lower(): v for k, v in resp.headers.items()}
                # 1. En-têtes de sécurité essentiels
                self.assertEqual(headers.get("x-content-type-options"), "nosniff")
                self.assertEqual(headers.get("x-frame-options"), "DENY")
                self.assertEqual(headers.get("referrer-policy"), "strict-origin-when-cross-origin")

                # 2. Content Security Policy stricte et compatible Angular
                csp = headers.get("content-security-policy", "")
                self.assertIn("default-src 'self'", csp)
                self.assertIn("frame-ancestors 'none'", csp)

                # 3. Masquage de la version de serveur (server_tokens off)
                server = headers.get("server", "")
                self.assertEqual(server, "nginx")
                self.assertNotIn("1.", server)
        except urllib.error.URLError as e:
            self.skipTest(f"Nginx web demonstrator not reachable on {web_base}: {e}")

    def test_32_edge_batch_envelope(self):
        """32. Lots 6A.1 et 7.0b : réception des lots de bornes, contrat v2 (enveloppe, rejeu, événement « en cours »,
        événement v1 refusé). Les passages scellés par la carte sont testés en .NET
        (tests/Janus.Api.Tests/EdgeBatchReceptionTests.cs) : ce script ne sait pas calculer le sceau AES-CMAC d'une carte."""
        url = "/api/terminals/me/validation-batches"
        now = datetime.now(timezone.utc)

        def refusal(status="FINAL", occurred_at=now):
            # Refus sans écriture carte : pas de sceau. Séquence 1 : jamais de trou de séquence, même rejoué d'une exécution à l'autre.
            return {
                "eventId": str(uuid.uuid4()), "cardUid": "04" + uuid.uuid4().hex[:12].upper(), "occurredAt": occurred_at.isoformat(),
                "eventType": "TRANSPORT_VALIDATION", "decisionSource": "CARD", "sequence": 1,
                "kind": "VALIDATION", "status": status, "decision": "REJECTED", "reason": "CARD_NOT_AUTHENTICATED",
                "usage": "NONE", "serviceDay": tunis_service_day(occurred_at).isoformat(), "listVersion": 7,
                "lineId": "L1", "sectionId": "S1", "sectionSource": "GPS",
            }

        def batch(events, batch_id=None):
            return {"batchId": batch_id or str(uuid.uuid4()), "edgeSoftwareVersion": "test_api", "events": events}

        s_anon, _ = call(url, "POST", batch([refusal()]), token=None)
        self.assertEqual(s_anon, 401)
        s_admin, _ = call(url, "POST", batch([refusal()]), token=ADMIN_TOKEN)
        self.assertEqual(s_admin, 403)
        s_empty, b_empty = call(url, "POST", batch([]), token=TERMINAL_TOKEN)
        self.assertEqual((s_empty, b_empty.get("error")), (400, "empty_batch"))
        s_big, b_big = call(url, "POST", batch([refusal() for _ in range(501)]), token=TERMINAL_TOKEN)
        self.assertEqual((s_big, b_big.get("error")), (413, "batch_too_large"))

        payload = batch([refusal(), refusal("IN_PROGRESS")])
        s_ok, b_ok = call(url, "POST", payload, token=TERMINAL_TOKEN)
        self.assertEqual(s_ok, 200, b_ok)
        self.assertFalse(b_ok["replayed"])
        self.assertEqual([r["result"] for r in b_ok["results"]], ["RECORDED", "INVALID"])
        self.assertEqual(b_ok["results"][1]["reason"], "event_in_progress")

        s_replay, b_replay = call(url, "POST", payload, token=TERMINAL_TOKEN)
        self.assertEqual(s_replay, 200)
        self.assertTrue(b_replay["replayed"])
        self.assertEqual(b_replay["results"], b_ok["results"])

        payload["events"][1]["status"] = "FINAL"
        s_conflict, b_conflict = call(url, "POST", payload, token=TERMINAL_TOKEN)
        self.assertEqual((s_conflict, b_conflict.get("error")), (409, "batch_conflict"))

        # Contrat v1 (porte-monnaie, zone) : refusé événement par événement, sans rien écrire.
        legacy = refusal()
        del legacy["sectionId"], legacy["sectionSource"], legacy["serviceDay"]
        legacy.update({"debitMillimes": 0, "zoneId": "Z1", "zoneSource": "GPS"})
        s_legacy, b_legacy = call(url, "POST", batch([legacy]), token=TERMINAL_TOKEN)
        self.assertEqual(s_legacy, 200, b_legacy)
        self.assertEqual((b_legacy["results"][0]["result"], b_legacy["results"][0]["reason"]), ("INVALID", "legacy_format"))

    def test_34_service_day_is_computed_in_tunis_inside_the_container(self):
        """34. Lot 7.0b : la journée de service est calculée dans le fuseau Africa/Tunis, fin à 3 h, par l'API du
        conteneur (l'image doit embarquer les données de fuseaux : sans elles, l'API refuse de démarrer).
        Hier à 2 h 30 UTC = 3 h 30 à Tunis : journée d'hier à Tunis, mais avant-hier pour un calcul en UTC."""
        url = "/api/terminals/me/validation-batches"
        occurred = datetime.combine((datetime.now(timezone.utc) - timedelta(days=1)).date(), dtime(2, 30), tzinfo=timezone.utc)
        expected = occurred.date()
        self.assertEqual(tunis_service_day(occurred), expected)

        def refusal(service_day):
            return {
                "eventId": str(uuid.uuid4()), "cardUid": "04" + uuid.uuid4().hex[:12].upper(), "occurredAt": occurred.isoformat(),
                "eventType": "TRANSPORT_VALIDATION", "decisionSource": "CARD", "sequence": 1,
                "kind": "VALIDATION", "status": "FINAL", "decision": "REJECTED", "reason": "CARD_NOT_AUTHENTICATED",
                "usage": "NONE", "serviceDay": service_day.isoformat(), "listVersion": 7,
                "lineId": "L1", "sectionId": "S1", "sectionSource": "GPS",
            }

        s_ok, b_ok = call(url, "POST", {"batchId": str(uuid.uuid4()), "edgeSoftwareVersion": "test_api",
                                        "events": [refusal(expected), refusal(expected - timedelta(days=1))]}, token=TERMINAL_TOKEN)
        self.assertEqual(s_ok, 200, b_ok)
        self.assertEqual(b_ok["results"][0]["anomalies"], [])
        self.assertEqual(b_ok["results"][1]["anomalies"], ["SERVICE_DAY_MISMATCH"])

    def test_33_edge_anomalies_admin_listing(self):
        """33. Lot 6A.2 : GET /api/edge-anomalies, réservé à l'administrateur (les anomalies portent des soldes).
        Le règlement lui-même (K12, concurrence, trou puis retard) est testé en .NET (EdgeSettlementTests.cs)."""
        url = "/api/edge-anomalies"
        s_anon, _ = call(url, token=None)
        self.assertEqual(s_anon, 401)
        s_terminal, _ = call(url, token=TERMINAL_TOKEN)
        self.assertEqual(s_terminal, 403)

        s_ok, b_ok = call(url + "?limit=5", token=ADMIN_TOKEN)
        self.assertEqual(s_ok, 200, b_ok)
        self.assertEqual(b_ok["limit"], 5)
        self.assertLessEqual(len(b_ok["items"]), 5)
        ids = [item["id"] for item in b_ok["items"]]
        self.assertEqual(ids, sorted(ids, reverse=True))
        if b_ok["nextAfterId"] is not None:
            s_next, b_next = call(f"{url}?limit=5&afterId={b_ok['nextAfterId']}", token=ADMIN_TOKEN)
            self.assertEqual(s_next, 200)
            self.assertTrue(all(item["id"] < b_ok["nextAfterId"] for item in b_next["items"]))

        for query, error in [("type=NOT_A_TYPE", "invalid_type"), ("limit=201", "invalid_limit"), ("afterId=x", "invalid_after_id")]:
            s_bad, b_bad = call(f"{url}?{query}", token=ADMIN_TOKEN)
            self.assertEqual((s_bad, b_bad.get("error")), (400, error))

    def test_35_network_referential_demo_lines_and_versions(self):
        """35. Lot 7.1a : référentiel du réseau, administrateur seul. DEMO-TRANSIT porte les 5 lignes réelles de la
        SORETRAK (arrêts réels, sections fictives S01, S02...) ; une nouvelle version prend effet au plus tôt demain."""
        url = "/api/organizations/DEMO-TRANSIT/lines"
        self.assertEqual(call(url, token=None)[0], 401)
        self.assertEqual(call(url, token=TERMINAL_TOKEN)[0], 403)
        s, b = call(url, token=ADMIN_TOKEN)
        self.assertEqual(s, 200, b)
        lines = {line["lineCode"]: line for line in b["lines"]}
        for code in ["3", "264", "316", "320", "360"]:
            self.assertIn(code, lines)
        self.assertEqual(lines["264"]["sections"][0], {"position": 1, "code": "S01", "name": "Gare Kairouan"})
        self.assertEqual(lines["264"]["defaultSectionCode"], "S01")
        self.assertIn("sections fictives", lines["264"]["reason"])

        org = "NET-" + uuid.uuid4().hex[:8].upper()
        self.assertEqual(call("/api/organizations", "POST", {"code": org, "name": "Réseau test_api"}, token=ADMIN_TOKEN)[0], 201)
        today = tunis_service_day(datetime.now(timezone.utc))
        line = {"code": "10", "name": "Ligne 10", "sections": [{"code": "S01", "name": "Départ"}, {"code": "S02", "name": "Terminus"}],
                "reason": "test_api"}
        s_early, b_early = call(f"/api/organizations/{org}/lines", "POST", {**line, "effectiveFrom": today.isoformat()}, token=ADMIN_TOKEN)
        self.assertEqual((s_early, b_early.get("error")), (400, "effective_from_too_early"))
        tomorrow = (today + timedelta(days=1)).isoformat()
        s_new, b_new = call(f"/api/organizations/{org}/lines", "POST", {**line, "effectiveFrom": tomorrow}, token=ADMIN_TOKEN)
        self.assertEqual(s_new, 201, b_new)
        self.assertEqual(b_new["version"], 1)
        s_dup, b_dup = call(f"/api/organizations/{org}/lines", "POST", {**line, "effectiveFrom": tomorrow}, token=ADMIN_TOKEN)
        self.assertEqual((s_dup, b_dup.get("error")), (409, "line_code_taken"))
        s_stale, b_stale = call(f"/api/organizations/{org}/lines/10/versions", "POST",
                                {**line, "baseVersion": 2, "effectiveFrom": tomorrow}, token=ADMIN_TOKEN)
        self.assertEqual((s_stale, b_stale.get("error"), b_stale.get("currentVersion")), (409, "stale_version", 1))
        s_day, b_day = call(f"/api/organizations/{org}/lines?day={tomorrow}", token=ADMIN_TOKEN)
        self.assertEqual([l["lineCode"] for l in b_day["lines"]], ["10"])

    def test_36_holidays_can_change_until_the_eve(self):
        """36. Lot 7.1a : jours fériés en journal. Une fête lunaire annoncée peut être déplacée ou retirée jusqu'à la veille ;
        la journée en cours ne change plus."""
        org = "HOL-" + uuid.uuid4().hex[:8].upper()
        self.assertEqual(call("/api/organizations", "POST", {"code": org, "name": "Calendrier test_api"}, token=ADMIN_TOKEN)[0], 201)
        base = f"/api/organizations/{org}/holidays"
        self.assertEqual(call(base, token=TERMINAL_TOKEN)[0], 403)
        today = tunis_service_day(datetime.now(timezone.utc))
        announced, confirmed = today + timedelta(days=5), today + timedelta(days=6)

        s_add, b_add = call(base, "POST", {"day": announced.isoformat(), "name": "Aïd el-Fitr", "reason": "Annonce"}, token=ADMIN_TOKEN)
        self.assertEqual(s_add, 201, b_add)
        s_move, b_move = call(f"{base}/{announced.isoformat()}/move", "POST", {"to": confirmed.isoformat(), "reason": "Date confirmée"}, token=ADMIN_TOKEN)
        self.assertEqual(s_move, 200, b_move)
        self.assertEqual(b_move["movedFrom"], announced.isoformat())
        s_cal, b_cal = call(base, token=ADMIN_TOKEN)
        self.assertEqual(b_cal["holidays"], [{"day": confirmed.isoformat(), "name": "Aïd el-Fitr"}])

        s_today, b_today = call(base, "POST", {"day": today.isoformat(), "name": "Trop tard", "reason": "x"}, token=ADMIN_TOKEN)
        self.assertEqual((s_today, b_today.get("error")), (400, "holiday_change_too_late"))
        s_none, b_none = call(f"{base}/{announced.isoformat()}/removal", "POST", {"reason": "x"}, token=ADMIN_TOKEN)
        self.assertEqual((s_none, b_none.get("error")), (404, "holiday_not_found"))
        s_events, b_events = call(f"{base}/events", token=ADMIN_TOKEN)
        self.assertEqual([e["action"] for e in b_events], ["ADDED", "REMOVED", "ADDED"])

    def test_37_demo_catalog_and_fixed_holidays(self):
        """37. Lot 7.1b : DEMO-TRANSIT porte un catalogue fictif (profils, produits, grille de prix) et les huit jours
        fériés fixes officiels (décret présidentiel n° 2021-223) ; le 14 janvier n'est plus férié. Prix : administrateur seul."""
        base = "/api/organizations/DEMO-TRANSIT"
        self.assertEqual(call(f"{base}/price-grids", token=None)[0], 401)
        self.assertEqual(call(f"{base}/price-grids", token=TERMINAL_TOKEN)[0], 403)
        s_prof, b_prof = call(f"{base}/profiles", token=ADMIN_TOKEN)
        self.assertEqual(s_prof, 200, b_prof)
        natures = {p["profileCode"]: (p["nature"], p["endOfYear"]) for p in b_prof["profiles"]}
        self.assertEqual(natures["SCOLAIRE"], ("SCHOOL", "06-30"))
        self.assertEqual(natures["UNIVERSITAIRE"], ("UNIVERSITY", "07-31"))
        self.assertEqual(natures["CIVIL"], ("CIVIL", None))
        s_prod, b_prod = call(f"{base}/products/L3-DIM-30", token=ADMIN_TOKEN)
        self.assertEqual((s_prod, b_prod["variant"], b_prod["lines"][0]["lineCode"]), (200, "SUNDAYS_AND_HOLIDAYS", "3"))
        s_grid, b_grid = call(f"{base}/price-grids", token=ADMIN_TOKEN)
        self.assertEqual(s_grid, 200, b_grid)
        free = [p for p in b_grid["prices"] if natures[p["profileCode"]][0] == "FREE"]
        self.assertTrue(free)
        self.assertTrue(all(p["priceMillimes"] == 0 for p in free))

        s_hol, b_hol = call(f"{base}/holidays", token=ADMIN_TOKEN)
        self.assertEqual(s_hol, 200, b_hol)
        next_year = tunis_service_day(datetime.now(timezone.utc)).year + 1
        fixed = [h["day"][5:] for h in b_hol["holidays"] if h["day"].startswith(str(next_year))]
        self.assertEqual(fixed, ["01-01", "03-20", "04-09", "05-01", "07-25", "08-13", "10-15", "12-17"])

    def test_38_price_grid_versions_and_refusals(self):
        """38. Lot 7.1b : une grille de prix prend effet au plus tôt demain ; un profil à gratuité est à 0 ; plafond de
        1 000 TND ; deux publications sur la même version de base : la seconde est refusée (409 stale_version)."""
        org = "CAT-" + uuid.uuid4().hex[:8].upper()
        self.assertEqual(call("/api/organizations", "POST", {"code": org, "name": "Catalogue test_api"}, token=ADMIN_TOKEN)[0], 201)
        base = f"/api/organizations/{org}"
        today = tunis_service_day(datetime.now(timezone.utc))
        tomorrow = (today + timedelta(days=1)).isoformat()
        for code, nature in [("CIVIL", "CIVIL"), ("GRATUIT", "FREE")]:
            s, b = call(f"{base}/profiles", "POST", {"code": code, "nature": nature, "name": code, "effectiveFrom": tomorrow, "reason": "test_api"}, token=ADMIN_TOKEN)
            self.assertEqual(s, 201, b)
        s_p, b_p = call(f"{base}/products", "POST", {"code": "RESEAU-30", "name": "Réseau 30 jours", "durationDays": 30, "wholeNetwork": True, "reason": "test_api"}, token=ADMIN_TOKEN)
        self.assertEqual(s_p, 201, b_p)
        s_dup, b_dup = call(f"{base}/products", "POST", {"code": "RESEAU-30", "name": "x", "durationDays": 7, "wholeNetwork": True, "reason": "x"}, token=ADMIN_TOKEN)
        self.assertEqual((s_dup, b_dup.get("error")), (409, "product_code_taken"))

        def grid(base_version, day, prices, fee=5000):
            return call(f"{base}/price-grids", "POST", {"baseVersion": base_version, "effectiveFrom": day, "newCardFeeMillimes": fee,
                                                      "prices": prices, "reason": "test_api"}, token=ADMIN_TOKEN)
        civil = {"productCode": "RESEAU-30", "profileCode": "CIVIL", "priceMillimes": 60000}
        cases = [
            (grid(0, today.isoformat(), [civil]), "effective_from_too_early"),
            (grid(0, tomorrow, [{**civil, "profileCode": "GRATUIT", "priceMillimes": 1}]), "free_profile_price"),
            (grid(0, tomorrow, [{**civil, "priceMillimes": 1000001}]), "invalid_price"),
            (grid(0, tomorrow, [civil], fee=1000001), "invalid_card_fee"),
        ]
        for (status, body), error in cases:
            self.assertEqual((status, body.get("error")), (400, error))
        s_v1, b_v1 = grid(0, tomorrow, [civil, {**civil, "profileCode": "GRATUIT", "priceMillimes": 0}])
        self.assertEqual((s_v1, b_v1.get("version")), (201, 1), b_v1)
        s_stale, b_stale = grid(0, tomorrow, [civil])
        self.assertEqual((s_stale, b_stale.get("error"), b_stale.get("currentVersion")), (409, "stale_version", 1))
        s_now, b_now = call(f"{base}/price-grids?day={tomorrow}", token=ADMIN_TOKEN)
        self.assertEqual((s_now, b_now["version"], b_now["newCardFeeMillimes"]), (200, 1, 5000))
        self.assertEqual(call(f"{base}/price-grids?day={today.isoformat()}", token=ADMIN_TOKEN)[0], 404)

    def test_39_holder_and_school_proof(self):
        """39. Lot 7.1c : un porteur créé de façon idempotente reçoit un justificatif scolaire (une référence, jamais une
        copie) valable jusqu'à la fin d'année du profil ; recherche par le corps de la requête ; une borne n'y accède pas."""
        base = "/api/organizations/DEMO-TRANSIT/holders"
        name = "Testapi" + "".join(chr(ord("a") + int(c, 16) % 26) for c in uuid.uuid4().hex[:8])
        holder = {"requestId": str(uuid.uuid4()), "lastName": name, "firstName": "Amira", "birthDate": "2010-05-04"}
        s_new, b_new = call(base, "POST", holder, token=ADMIN_TOKEN)
        self.assertEqual(s_new, 201, b_new)
        s_again, b_again = call(base, "POST", holder, token=ADMIN_TOKEN)
        self.assertEqual((s_again, b_again.get("id")), (200, b_new["id"]))
        self.assertEqual(call(base, "POST", {**holder, "firstName": "Autre"}, token=ADMIN_TOKEN)[1].get("error"), "request_id_conflict")
        self.assertEqual(call(base + "/search", "POST", {"lastName": name}, token=TERMINAL_TOKEN)[0], 403)

        proof = {"requestId": str(uuid.uuid4()), "profileCode": "SCOLAIRE", "documentReference": "CERT-TESTAPI"}
        s_p, b_p = call(f"{base}/{b_new['id']}/proofs", "POST", proof, token=ADMIN_TOKEN)
        self.assertEqual(s_p, 201, b_p)
        self.assertEqual((b_p["documentReference"], b_p["status"]), ("CERT-TESTAPI", "VALID"))
        self.assertEqual(b_p["lastValidDay"][5:], "06-30")
        s_civil, b_civil = call(f"{base}/{b_new['id']}/proofs", "POST", {**proof, "requestId": str(uuid.uuid4()), "profileCode": "CIVIL"}, token=ADMIN_TOKEN)
        self.assertEqual((s_civil, b_civil.get("error")), (400, "proof_not_required"))

        s_find, b_find = call(base + "/search", "POST", {"lastName": name.upper()}, token=ADMIN_TOKEN)
        self.assertEqual((s_find, b_find["totalCount"]), (200, 1), b_find)

    def test_40_holder_erasure_keeps_only_the_profile(self):
        """40. Lot 7.1c : l'effacement est irréversible ; il retire l'identité, les références et les émetteurs, et ne
        laisse que l'identifiant du porteur et le profil de chaque justificatif ; l'audit ne contient aucune valeur."""
        base = "/api/organizations/DEMO-TRANSIT/holders"
        name = "Efface" + "".join(chr(ord("a") + int(c, 16) % 26) for c in uuid.uuid4().hex[:8])
        s_new, b_new = call(base, "POST", {"requestId": str(uuid.uuid4()), "lastName": name, "firstName": "Sami", "birthDate": "1990-01-02"}, token=ADMIN_TOKEN)
        self.assertEqual(s_new, 201, b_new)
        holder = f"{base}/{b_new['id']}"
        until = (tunis_service_day(datetime.now(timezone.utc)) + timedelta(days=90)).isoformat()
        s_p, b_p = call(f"{holder}/proofs", "POST", {"requestId": str(uuid.uuid4()), "profileCode": "GRAT-MILITAIRE",
                                                    "documentReference": "CM-TESTAPI", "issuer": "Ministère", "validUntil": until}, token=ADMIN_TOKEN)
        self.assertEqual((s_p, b_p.get("lastValidDay")), (201, until), b_p)
        self.assertEqual(call(f"{holder}/erasure", "POST", {"reasonCode": "texte libre"}, token=ADMIN_TOKEN)[1].get("error"), "invalid_reason_code")

        s_er, b_er = call(f"{holder}/erasure", "POST", {"reasonCode": "HOLDER_REQUEST"}, token=ADMIN_TOKEN)
        self.assertEqual(s_er, 200, b_er)
        self.assertTrue(b_er["erased"])
        self.assertEqual((b_er["lastName"], b_er["firstName"], b_er["birthDate"]), (None, None, None))
        kept = b_er["proofs"][0]
        self.assertEqual((kept["profileCode"], kept["documentReference"], kept["issuer"]), ("GRAT-MILITAIRE", None, None))

        self.assertEqual(call(f"{holder}/erasure", "POST", {"reasonCode": "HOLDER_REQUEST"}, token=ADMIN_TOKEN)[1].get("error"), "holder_erased")
        rectify = {"expectedRevision": b_er["revision"], "lastName": name, "firstName": "Sami", "birthDate": "1990-01-02", "reasonCode": "HOLDER_REQUEST"}
        self.assertEqual(call(f"{holder}/identity", "PUT", rectify, token=ADMIN_TOKEN)[1].get("error"), "holder_erased")
        self.assertEqual(call(base + "/search", "POST", {"lastName": name}, token=ADMIN_TOKEN)[1]["totalCount"], 0)
        s_audit, b_audit = call(f"{holder}/audit", token=ADMIN_TOKEN)
        self.assertEqual([i["action"] for i in b_audit["items"]], ["ERASED", "PROOF_ADDED", "CREATED"])
        self.assertNotIn(name, json.dumps(b_audit))

    def test_41_counter_sales_signed_journal(self):
        """41. Lot 7.2a : un guichet enrôlé avec sa clé de journal envoie des ventes signées et chaînées ; l'émission crée
        la carte sans écriture de porte-monnaie ; un lot rejoué renvoie les mêmes résultats ; une signature fausse est refusée."""
        org = "DEMO-TRANSIT"
        signer = CounterSigner()
        code = "GUICHET-" + uuid.uuid4().hex[:8].upper()
        enroll = {"code": code, "label": "Guichet test_api", "type": "COUNTER", "journalPublicKey": signer.public_key}
        s_enr, b_enr = call(f"/api/organizations/{org}/terminals", "POST", enroll, token=ADMIN_TOKEN)
        self.assertEqual((s_enr, b_enr.get("type")), (201, "COUNTER"), b_enr)
        counter_token = b_enr["token"]
        no_key = {**enroll, "code": code + "X", "journalPublicKey": None}
        self.assertEqual(call(f"/api/organizations/{org}/terminals", "POST", no_key, token=ADMIN_TOKEN)[1].get("error"), "invalid_journal_public_key")

        now = datetime.now(timezone.utc).replace(microsecond=(datetime.now(timezone.utc).microsecond // 1000) * 1000)
        day = tunis_service_day(now)
        uid = "04" + uuid.uuid4().hex[:12].upper()
        sale = {"saleNumber": 1, "previousHash": SALE_GENESIS, "soldAt": now.isoformat(timespec="milliseconds"), "type": "CARD_ISSUE",
                "cardUid": uid, "profileCode": "CIVIL", "cardLastServiceDay": day.replace(year=day.year + 5).isoformat(), "amountMillimes": 0}
        sale["signature"] = signer.sign(sale_canonical(code, sale))
        batch = {"batchId": str(uuid.uuid4()), "sales": [sale]}

        self.assertEqual(call("/api/counters/me/sale-batches", "POST", batch, token=TERMINAL_TOKEN)[0], 403)
        s_post, b_post = call("/api/counters/me/sale-batches", "POST", batch, token=counter_token)
        self.assertEqual(s_post, 200, b_post)
        self.assertEqual((b_post["results"][0]["result"], b_post["replayed"]), ("RECORDED", False), b_post)
        s_rep, b_rep = call("/api/counters/me/sale-batches", "POST", batch, token=counter_token)
        self.assertEqual((s_rep, b_rep["replayed"], b_rep["results"][0]["result"]), (200, True, "RECORDED"))

        s_card, b_card = get_card(uid)
        self.assertEqual((s_card, b_card.get("balanceMillimes")), (200, 0), b_card)
        s_led, b_led = call(f"/api/cards/{uid}/ledger", token=ADMIN_TOKEN)
        self.assertEqual((s_led, b_led["totalCount"], b_led["isBalanced"]), (200, 0, True), b_led)

        second = {"saleNumber": 2, "previousHash": sale_hash(code, sale), "soldAt": sale["soldAt"], "type": "CARD_ISSUE",
                  "cardUid": "04" + uuid.uuid4().hex[:12].upper(), "profileCode": "CIVIL", "cardLastServiceDay": sale["cardLastServiceDay"], "amountMillimes": 0}
        second["signature"] = CounterSigner().sign(sale_canonical(code, second))
        s_bad, b_bad = call("/api/counters/me/sale-batches", "POST", {"batchId": str(uuid.uuid4()), "sales": [second]}, token=counter_token)
        self.assertEqual(s_bad, 200, b_bad)
        self.assertEqual((b_bad["results"][0]["result"], b_bad["results"][0]["anomalies"]), ("INVALID", ["SALE_SIGNATURE_INVALID"]))
        second["signature"] = signer.sign(sale_canonical(code, second))
        s_ok, b_ok = call("/api/counters/me/sale-batches", "POST", {"batchId": str(uuid.uuid4()), "sales": [second]}, token=counter_token)
        self.assertEqual((s_ok, b_ok["results"][0]["result"]), (200, "RECORDED"), b_ok)

        s_cat, b_cat = call("/api/counters/me/catalog", token=counter_token)
        self.assertEqual(s_cat, 200, b_cat)
        self.assertTrue(b_cat["profiles"])
        self.assertNotIn("holders", json.dumps(b_cat))

    def test_42_sales_journal_and_takings_are_admin_only(self):
        """42. Lot 7.2a : le journal des ventes, la recette et les anomalies de vente sont réservés à l'administrateur."""
        base = "/api/organizations/DEMO-TRANSIT"
        today = tunis_service_day(datetime.now(timezone.utc)).isoformat()
        for path in [f"{base}/sales", f"{base}/sales/summary?from={today}&to={today}", f"{base}/sale-anomalies"]:
            self.assertEqual(call(path, token=TERMINAL_TOKEN)[0], 403, path)
            self.assertEqual(call(path, token=None)[0], 401, path)
        s_sum, b_sum = call(f"{base}/sales/summary?from={today}&to={today}", token=ADMIN_TOKEN)
        self.assertEqual(s_sum, 200, b_sum)
        self.assertEqual([t["type"] for t in b_sum["types"]], ["SUBSCRIPTION", "CARD_ISSUE", "PROFILE_RENEWAL", "RECONSTITUTION", "NEW_CARD_FEE"])
        self.assertEqual(call(f"{base}/sales/summary?from={today}", token=ADMIN_TOKEN)[1].get("error"), "invalid_period")
        s_list, b_list = call(f"{base}/sales?limit=5", token=ADMIN_TOKEN)
        self.assertEqual(s_list, 200, b_list)
        self.assertLessEqual(len(b_list["items"]), 5)
        self.assertEqual(call(f"{base}/sales?limit=0", token=ADMIN_TOKEN)[1].get("error"), "invalid_limit")
        self.assertEqual(call(f"{base}/sale-anomalies?type=NOPE", token=ADMIN_TOKEN)[1].get("error"), "invalid_type")

    @unittest.skipUnless(shutil.which("docker"), "docker absent : journal d'accès de nginx non lisible")
    def test_43_nginx_access_log_never_contains_a_card_uid(self):
        """43. Risque 14 : le journal d'accès de nginx remplace l'UID des routes /api/cards/{uid}… par {uid} et ne garde
        ni la chaîne de requête ni le Referer ; la route reste lisible pour l'exploitation."""
        web_base = os.environ.get("JANUS_WEB_URL", "http://localhost:4280")
        uid = "04" + uuid.uuid4().hex[:12].upper()
        # User-Agent propre à l'exécution (journalisé) : retrouve les lignes de ce test, quel que soit le statut
        # (le limiteur de débit de l'API peut répondre 429 en fin de suite ; nginx journalise alors la même ligne).
        agent = f"janus-test-43/{uuid.uuid4().hex}"
        for path in [f"/api/cards/{uid}/holder", f"/api/organizations/DEMO-TRANSIT/sales?cardUid={uid}"]:
            req = urllib.request.Request(web_base + path, headers={"Authorization": f"Bearer {ADMIN_TOKEN}", "Referer": f"{web_base}/cards?uid={uid}", "User-Agent": agent})
            try:
                urllib.request.urlopen(req, timeout=10).close()
            except urllib.error.HTTPError as e:
                e.close()
        root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        logs, mine = "", []
        for _ in range(20):
            logs = subprocess.run(["docker", "compose", "logs", "--no-log-prefix", "--since", "5m", "web"], cwd=root,
                                  capture_output=True, text=True, timeout=30).stdout
            mine = [line for line in logs.splitlines() if agent in line]
            if len(mine) == 2:
                break
            time.sleep(0.25)
        self.assertEqual(2, len(mine), mine)
        self.assertIn('"GET /api/cards/{uid}/holder HTTP/1.1" ', mine[0])
        self.assertIn('"GET /api/organizations/DEMO-TRANSIT/sales HTTP/1.1" ', mine[1])
        self.assertNotIn(uid, logs)

    def test_44_loss_declaration_and_replacement_plan(self):
        """44. Lot 7.2b-2 : l'administrateur déclare une carte perdue ou volée (opposition, audit, porte-monnaie intact) ;
        la déclaration est idempotente par requestId, irréversible, et ouvre le plan de reconstitution."""
        uid = fresh_active_card("04D7", balance_millimes=4200)
        request_id = str(uuid.uuid4())
        url = f"/api/cards/{uid}/loss-declarations"
        self.assertEqual(call(url, "POST", {"reason": "LOST", "requestId": request_id}, token=TERMINAL_TOKEN)[0], 403)
        s_decl, b_decl = call(url, "POST", {"reason": "LOST", "requestId": request_id}, token=ADMIN_TOKEN)
        self.assertEqual((s_decl, b_decl.get("reason"), b_decl.get("duplicate")), (201, "LOST", False), b_decl)
        self.assertEqual(b_decl["plan"]["contracts"], [])
        s_rep, b_rep = call(url, "POST", {"reason": "LOST", "requestId": request_id}, token=ADMIN_TOKEN)
        self.assertEqual((s_rep, b_rep.get("duplicate")), (200, True), b_rep)
        s_conf, b_conf = call(url, "POST", {"reason": "STOLEN", "requestId": request_id}, token=ADMIN_TOKEN)
        self.assertEqual((s_conf, b_conf.get("error")), (409, "idempotency_conflict"))
        s_again, b_again = call(url, "POST", {"reason": "STOLEN", "requestId": str(uuid.uuid4())}, token=ADMIN_TOKEN)
        self.assertEqual((s_again, b_again.get("error")), (409, "card_already_declared"))

        s_card, b_card = get_card(uid)
        self.assertEqual((s_card, b_card["status"], b_card["balanceMillimes"]), (200, "Revoked", 4200), b_card)
        s_led, b_led = call(f"/api/cards/{uid}/ledger", token=ADMIN_TOKEN)
        self.assertEqual((s_led, b_led["isBalanced"]), (200, True), b_led)
        s_aud, b_aud = get_audit(uid)
        self.assertIn("CARD_LOSS_DECLARED", [a["action"] for a in b_aud["items"]], b_aud)
        s_act, b_act = call(f"/api/cards/{uid}", "PUT", {"status": "Active", "reason": "Retrouvée"}, token=ADMIN_TOKEN)
        self.assertEqual((s_act, b_act.get("error")), (409, "card_declared_lost"))
        s_plan, b_plan = call(f"/api/cards/{uid}/replacement-plan", token=ADMIN_TOKEN)
        self.assertEqual((s_plan, b_plan.get("reason"), b_plan.get("replacementCardUid")), (200, "LOST", None), b_plan)
        self.assertEqual(call(f"/api/cards/{uid}/replacement-plan", token=TERMINAL_TOKEN)[0], 403)

    def test_45_demo_counter_journey_signed_by_the_demo_key(self):
        """45. Lot 7.2b-2 : le guichet de démonstration hébergé (Development, clés de simulation) vend par la vraie route ;
        chaque ligne de son journal se vérifie ici, en Python, avec la clé de démonstration dérivée de son libellé public ;
        après déclaration de perte, le passage de remplacement émet, reconstitue et facture avec des numéros consécutifs."""
        sim = "/api/simulator/counter"
        self.assertEqual(call(f"{sim}/journal", token=TERMINAL_TOKEN)[0], 403)
        s_issue, b_issue = call(f"{sim}/cards", "POST", {"profileCode": "CIVIL"}, token=ADMIN_TOKEN)
        self.assertEqual((s_issue, b_issue["outcome"]["succeeded"]), (200, True), b_issue)
        uid = b_issue["cardUid"]
        s_quote, quote = call(f"{sim}/quotes", "POST", {"cardUid": uid, "productCode": "RESEAU-30"}, token=ADMIN_TOKEN)
        self.assertEqual((s_quote, quote.get("isAllowed")), (200, True), quote)
        s_sale, b_sale = call(f"{sim}/sales", "POST", {"cardUid": uid, "productCode": "RESEAU-30", "expectedAmountMillimes": quote["amountMillimes"],
                                                       "expectedLastServiceDay": quote["lastServiceDay"]}, token=ADMIN_TOKEN)
        self.assertEqual((s_sale, b_sale.get("succeeded")), (200, True), b_sale)
        s_img, b_img = call(f"/api/simulator/cards/{uid}/image", token=ADMIN_TOKEN)
        self.assertEqual((s_img, [c["productCode"] for c in b_img["contracts"]]), (200, ["RESEAU-30"]), b_img)
        s_sync, b_sync = call(f"{sim}/sync", "POST", {}, token=ADMIN_TOKEN)
        self.assertEqual((s_sync, b_sync.get("status")), (200, "UpToDate"), b_sync)

        s_dec, b_dec = call(f"/api/cards/{uid}/loss-declarations", "POST", {"reason": "STOLEN", "requestId": str(uuid.uuid4())}, token=ADMIN_TOKEN)
        self.assertEqual(s_dec, 201, b_dec)
        s_rep, b_rep = call(f"{sim}/replacements", "POST", {"lostCardUid": uid}, token=ADMIN_TOKEN)
        self.assertEqual(s_rep, 200, b_rep)
        self.assertTrue(all(o["succeeded"] for o in b_rep["outcomes"]), b_rep)
        self.assertEqual([o["sale"]["type"] for o in b_rep["outcomes"]], ["CARD_ISSUE", "RECONSTITUTION", "NEW_CARD_FEE"])
        numbers = [o["sale"]["saleNumber"] for o in b_rep["outcomes"]]
        self.assertEqual(numbers, list(range(numbers[0], numbers[0] + 3)))
        self.assertEqual(call(f"{sim}/sync", "POST", {}, token=ADMIN_TOKEN)[1].get("status"), "UpToDate")

        s_j, journal = call(f"{sim}/journal", token=ADMIN_TOKEN)
        self.assertEqual(s_j, 200, journal)
        self.assertEqual(journal["journalPublicKey"], demo_counter_public_key())
        self.assertTrue(journal["entries"])
        previous = journal["origin"]["lineHash"]
        for entry in journal["entries"]:
            self.assertTrue(p256_verify(demo_counter_public_key(), entry["canonical"], entry["signature"]), entry)
            self.assertEqual(hashlib.sha256(entry["canonical"].encode()).hexdigest().upper(), entry["lineHash"])
            self.assertEqual(entry["canonical"].split("|")[3], previous)
            previous = entry["lineHash"]
        tampered = journal["entries"][-1]["canonical"].replace("|5000|", "|1|")
        self.assertFalse(p256_verify(demo_counter_public_key(), tampered, journal["entries"][-1]["signature"]))

        s_sales, b_sales = call(f"/api/organizations/DEMO-TRANSIT/sales?cardUid={uid}", token=ADMIN_TOKEN)
        self.assertEqual(s_sales, 200, b_sales)
        self.assertEqual(sorted({s["result"] for s in b_sales["items"]}), ["RECORDED"], b_sales)

    def test_46_nginx_access_log_masks_the_uid_on_the_loss_and_simulator_routes(self):
        """46. Risque 14 étendu au lot 7.2b-2 : déclaration, plan et image de carte simulée passent par nginx sans UID dans
        le journal d'accès (le guichet de démonstration n'a aucun UID dans ses autres routes)."""
        web_base = os.environ.get("JANUS_WEB_URL", "http://localhost:4280")
        uid = "04" + uuid.uuid4().hex[:12].upper()
        agent = f"janus-test-46/{uuid.uuid4().hex}"
        requests = [("POST", f"/api/cards/{uid}/loss-declarations", {"reason": "LOST", "requestId": str(uuid.uuid4())}),
                    ("GET", f"/api/cards/{uid}/replacement-plan", None),
                    ("GET", f"/api/simulator/cards/{uid}/image", None)]
        for method, path, body in requests:
            data = json.dumps(body).encode() if body is not None else None
            req = urllib.request.Request(web_base + path, data=data, method=method, headers={
                "Authorization": f"Bearer {ADMIN_TOKEN}", "Content-Type": "application/json", "User-Agent": agent})
            try:
                urllib.request.urlopen(req, timeout=10).close()
            except urllib.error.HTTPError as e:
                e.close()
        root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        logs, mine = "", []
        for _ in range(20):
            logs = subprocess.run(["docker", "compose", "logs", "--no-log-prefix", "--since", "5m", "web"], cwd=root,
                                  capture_output=True, text=True, timeout=30).stdout
            mine = [line for line in logs.splitlines() if agent in line]
            if len(mine) == 3:
                break
            time.sleep(0.25)
        self.assertEqual(3, len(mine), mine)
        self.assertIn('"POST /api/cards/{uid}/loss-declarations HTTP/1.1" ', mine[0])
        self.assertIn('"GET /api/cards/{uid}/replacement-plan HTTP/1.1" ', mine[1])
        self.assertIn('"GET /api/simulator/cards/{uid}/image HTTP/1.1" ', mine[2])
        self.assertNotIn(uid, logs)

    def test_47_erasure_refused_while_a_counter_sold_contract_runs(self):
        """47. Lot 7.2c (G9) : un porteur dont la carte, vendue par un guichet, a un contrat en cours ne peut pas être
        effacé (409, quel que soit le motif) ; sa fiche donne la dernière journée de conservation ; l'aperçu de la purge est
        réservé à l'administrateur et ne montre que des identifiants."""
        org = "DEMO-TRANSIT"
        base = f"/api/organizations/{org}/holders"
        signer = CounterSigner()
        code = "GUICHET-" + uuid.uuid4().hex[:8].upper()
        s_enr, b_enr = call(f"/api/organizations/{org}/terminals", "POST",
                            {"code": code, "label": "Guichet test 47", "type": "COUNTER", "journalPublicKey": signer.public_key}, token=ADMIN_TOKEN)
        self.assertEqual(s_enr, 201, b_enr)
        name = "Contrat" + "".join(chr(ord("a") + int(c, 16) % 26) for c in uuid.uuid4().hex[:8])
        s_h, b_h = call(base, "POST", {"requestId": str(uuid.uuid4()), "lastName": name, "firstName": "Sami", "birthDate": "1990-01-02"}, token=ADMIN_TOKEN)
        self.assertEqual(s_h, 201, b_h)
        holder_id = b_h["id"]

        now = datetime.now(timezone.utc).replace(microsecond=(datetime.now(timezone.utc).microsecond // 1000) * 1000)
        day = tunis_service_day(now)
        last = day + timedelta(days=29)
        uid = "04" + uuid.uuid4().hex[:12].upper()
        issue = {"saleNumber": 1, "previousHash": SALE_GENESIS, "soldAt": now.isoformat(timespec="milliseconds"), "type": "CARD_ISSUE",
                 "cardUid": uid, "holderId": holder_id, "profileCode": "CIVIL", "cardLastServiceDay": day.replace(year=day.year + 5).isoformat(),
                 "amountMillimes": 0}
        issue["signature"] = signer.sign(sale_canonical(code, issue))
        # Sceau volontairement faux : la vente est enregistrée avec son anomalie, et son contrat compte quand même (G9).
        subscription = {"saleNumber": 2, "previousHash": sale_hash(code, issue), "soldAt": issue["soldAt"], "type": "SUBSCRIPTION", "cardUid": uid,
                        "holderId": holder_id, "profileCode": "CIVIL", "productCode": "RESEAU-30", "contractIndex": 0,
                        "firstServiceDay": day.isoformat(), "lastServiceDay": last.isoformat(), "amountMillimes": 60000, "gridVersion": 1,
                        "cardCounter": 1, "cardSeal": "0" * 16, "keyVersion": 1}
        subscription["signature"] = signer.sign(sale_canonical(code, subscription))
        s_b, b_b = call("/api/counters/me/sale-batches", "POST", {"batchId": str(uuid.uuid4()), "sales": [issue, subscription]}, token=b_enr["token"])
        self.assertEqual(s_b, 200, b_b)
        self.assertTrue(all(r["result"] in ("RECORDED", "ANOMALY") for r in b_b["results"]), b_b)

        for reason in ("HOLDER_REQUEST", "DATA_ENTRY_ERROR"):
            s_er, b_er = call(f"{base}/{holder_id}/erasure", "POST", {"reasonCode": reason}, token=ADMIN_TOKEN)
            self.assertEqual((s_er, b_er.get("error"), b_er.get("runningContracts"), b_er.get("lastServiceDay")),
                             (409, "holder_has_running_contracts", 1, last.isoformat()), b_er)
            self.assertNotIn(name, json.dumps(b_er))
        s_get, b_get = call(f"{base}/{holder_id}", token=ADMIN_TOKEN)
        self.assertEqual((s_get, b_get["erased"], b_get["retentionEndsOn"]), (200, False, (last + timedelta(days=365)).isoformat()), b_get)

        self.assertEqual(call(f"{base}/purge-preview", token=TERMINAL_TOKEN)[0], 403)
        s_pre, b_pre = call(f"{base}/purge-preview", token=ADMIN_TOKEN)
        self.assertEqual((s_pre, b_pre.get("retentionDays")), (200, 365), b_pre)
        self.assertNotIn(holder_id, b_pre["holderIds"])
        self.assertNotIn(name, json.dumps(b_pre))

    def test_48_demo_terminal_checks_counter_sold_subscriptions_offline(self):
        """48. Lot 7.3a (R8) : la borne de démonstration hébergée (Development, clés de simulation) lit la carte virtuelle
        émise par le guichet de démonstration, applique la règle en 6 étapes, écrit le passage sur la carte et l'envoie par la
        vraie route des lots ; jamais de solde ; route réservée à l'administrateur, UID dans le corps."""
        url = "/api/simulator/terminal/passages"
        sim = "/api/simulator/counter"
        self.assertEqual(call(url, "POST", {"cardUid": "04A1B2C3D4E5F6", "lineId": "3", "sectionId": "S01"}, token=TERMINAL_TOKEN)[0], 403)
        s_unknown, b_unknown = call(url, "POST", {"cardUid": "04" + uuid.uuid4().hex[:12].upper(), "lineId": "3", "sectionId": "S01"}, token=ADMIN_TOKEN)
        self.assertEqual((s_unknown, b_unknown.get("error")), (404, "card_not_in_simulator"), b_unknown)

        s_issue, b_issue = call(f"{sim}/cards", "POST", {"profileCode": "CIVIL"}, token=ADMIN_TOKEN)
        self.assertEqual((s_issue, b_issue["outcome"]["succeeded"]), (200, True), b_issue)
        uid = b_issue["cardUid"]
        s_quote, quote = call(f"{sim}/quotes", "POST", {"cardUid": uid, "productCode": "RESEAU-30"}, token=ADMIN_TOKEN)
        self.assertEqual((s_quote, quote.get("isAllowed")), (200, True), quote)
        s_sale, b_sale = call(f"{sim}/sales", "POST", {"cardUid": uid, "productCode": "RESEAU-30", "expectedAmountMillimes": quote["amountMillimes"],
                                                       "expectedLastServiceDay": quote["lastServiceDay"]}, token=ADMIN_TOKEN)
        self.assertEqual((s_sale, b_sale.get("succeeded")), (200, True), b_sale)
        self.assertEqual(call(f"{sim}/sync", "POST", {}, token=ADMIN_TOKEN)[1].get("status"), "UpToDate")

        s_ok, b_ok = call(url, "POST", {"cardUid": uid, "lineId": "3", "sectionId": "S01"}, token=ADMIN_TOKEN)
        self.assertEqual(s_ok, 200, b_ok)
        self.assertEqual((b_ok["terminalCode"], b_ok["decision"], b_ok["reason"]), ("TERMINAL-DEMO-01", "ACCEPTED", "SUBSCRIPTION_VALID"), b_ok)
        self.assertEqual((b_ok["upload"]["result"], b_ok["upload"]["anomalies"], b_ok["unsent"]), ("RECORDED", [], 0), b_ok)
        self.assertEqual(b_ok["contractSale"]["counterCode"], "COUNTER-DEMO-01")
        self.assertNotIn("balanceMillimes", b_ok)
        self.assertNotIn("amountDebited", b_ok)
        self.assertEqual(call(f"/api/simulator/cards/{uid}/image", token=ADMIN_TOKEN)[1]["transactionCounter"], b_ok["cardTransactionCounter"])

        s_again, b_again = call(url, "POST", {"cardUid": uid, "lineId": "3", "sectionId": "S01"}, token=ADMIN_TOKEN)
        self.assertEqual((s_again, b_again["decision"], b_again["reason"], b_again["cardTransactionCounter"]),
                         (200, "REJECTED", "ALREADY_VALIDATED", None), b_again)
        self.assertEqual(b_again["sequence"], b_ok["sequence"] + 1)

if __name__ == "__main__":
    unittest.main(verbosity=2)
