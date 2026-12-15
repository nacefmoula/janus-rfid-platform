#!/usr/bin/env python3
"""
Scénario de démonstration de bout en bout — Janus RFID Platform (lot 7.3a)
=========================================================================
Parcours sans porte-monnaie (ADR-010) : la carte ne porte que des abonnements vendus au guichet.
1. Guichet de démonstration : émission d'une carte, devis et vente d'un abonnement, envoi du journal signé
2. Borne de démonstration : passage accepté, écrit sur la carte et remonté par la vraie route des lots
3. Anti-retour : second passage dans la minute refusé, carte non écrite
4. Carte sans abonnement : passage refusé
5. Perte déclarée : la carte est en opposition à la borne
6. Traçabilité et contrôle des rôles : journal des ventes réservé à l'administrateur

Prérequis : stack compose en Development avec CardSecurity__Mode=Simulation (guichet et borne de démonstration montés).
"""

import json
import os
import time
import urllib.request
import urllib.error
import uuid

BASE = os.environ.get("JANUS_BASE_URL", "http://localhost:5080")
TERMINAL_TOKEN = os.environ.get("TERMINAL_DEMO_TOKEN", "dev-terminal-token-change-me")
ADMIN_TOKEN = os.environ.get("ADMIN_DEMO_TOKEN", "dev-admin-token-change-me")
COUNTER = "/api/simulator/counter"
PASSAGES = "/api/simulator/terminal/passages"
PRODUCT = "RESEAU-30"

def http_call(path, method="GET", payload=None, token=None, retry_on_429=True):
    headers = {}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    data = None
    if payload is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(payload).encode()
    for attempt in range(12):
        req = urllib.request.Request(f"{BASE}{path}", data=data, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=5) as resp:
                return resp.status, json.loads(resp.read().decode())
        except urllib.error.HTTPError as err:
            body = err.read().decode()
            if err.code == 429 and retry_on_429 and attempt < 11:
                time.sleep(0.25)
                continue
            try:
                return err.code, json.loads(body)
            except Exception:
                return err.code, body
    return 429, {}

def step(title):
    print("\n" + "=" * 70)
    print(f"▶ {title}")
    print("=" * 70)

def issue_card(with_subscription):
    """Émet une carte civile au guichet de démonstration, vend l'abonnement si demandé, puis envoie les ventes."""
    status, body = http_call(f"{COUNTER}/cards", "POST", {"requestId": str(uuid.uuid4()), "profileCode": "CIVIL"}, token=ADMIN_TOKEN)
    assert status == 200 and body["outcome"]["succeeded"], f"Émission refusée : {body}"
    uid = body["cardUid"]
    print(f"✔ Carte {uid} émise au guichet COUNTER-DEMO-01 (vente n° {body['outcome']['sale']['saleNumber']}, type CARD_ISSUE).")
    if with_subscription:
        status, quote = http_call(f"{COUNTER}/quotes", "POST", {"cardUid": uid, "productCode": PRODUCT}, token=ADMIN_TOKEN)
        assert status == 200 and quote["isAllowed"], f"Devis refusé : {quote}"
        print(f"  Devis {PRODUCT} : du {quote['firstServiceDay']} au {quote['lastServiceDay']}, {quote['amountMillimes']} millimes encaissés au guichet.")
        order = {
            "requestId": str(uuid.uuid4()), "cardUid": uid, "productCode": PRODUCT,
            "expectedAmountMillimes": quote["amountMillimes"], "expectedLastServiceDay": quote["lastServiceDay"],
        }
        status, sale = http_call(f"{COUNTER}/sales", "POST", order, token=ADMIN_TOKEN)
        assert status == 200 and sale["succeeded"], f"Vente refusée : {sale}"
        print(f"✔ Abonnement écrit sur la carte (vente n° {sale['sale']['saleNumber']}, ligne signée ECDSA P-256).")
        status, again = http_call(f"{COUNTER}/sales", "POST", order, token=ADMIN_TOKEN)
        assert status == 200 and again["duplicate"] and again["sale"]["saleNumber"] == sale["sale"]["saleNumber"], f"Double vente : {again}"
        print("✔ Même demande renvoyée (connexion coupée) : la vente d'origine est rendue, rien n'est vendu deux fois.")
    status, sync = http_call(f"{COUNTER}/sync", "POST", {}, token=ADMIN_TOKEN)
    assert status == 200 and sync["status"] == "UpToDate", f"Envoi du journal du guichet en échec : {sync}"
    print(f"✔ Journal du guichet envoyé à la plateforme ({sync['accepted']} vente(s) acceptée(s)).")
    return uid


def tap(uid, line="3", section="S01"):
    status, body = http_call(PASSAGES, "POST", {"cardUid": uid, "lineId": line, "sectionId": section}, token=ADMIN_TOKEN)
    assert status == 200, f"Passage en échec : HTTP {status} {body}"
    assert "balanceMillimes" not in body, "Un passage ne doit jamais exposer de solde"
    upload = body["upload"]["result"] if body["upload"] else "EN ATTENTE"
    print(f"Borne {body['terminalCode']} : {body['decision']} ({body['signal']['reason']}), séquence {body['sequence']}, plateforme : {upload}")
    return body


def card_counter(uid):
    status, image = http_call(f"/api/simulator/cards/{uid}/image", token=ADMIN_TOKEN)
    assert status == 200, f"Image de carte indisponible : {image}"
    return image["transactionCounter"]


def main():
    print("╔════════════════════════════════════════════════════════════════════╗")
    print("║     PARCOURS DE DÉMONSTRATION DE BOUT EN BOUT — JANUS RFID        ║")
    print("║   Guichet, abonnements, borne hors ligne, opposition et rôles     ║")
    print("╚════════════════════════════════════════════════════════════════════╝")

    step("ÉTAPE 1 : Vente au guichet de démonstration (carte et abonnement)")
    uid = issue_card(with_subscription=True)

    step("ÉTAPE 2 : Passage sur la borne de démonstration TERMINAL-DEMO-01")
    before = card_counter(uid)
    body = tap(uid)
    assert body["decision"] == "ACCEPTED" and body["reason"] == "SUBSCRIPTION_VALID", "Le passage aurait dû être accepté"
    assert body["upload"] and body["upload"]["result"] == "RECORDED", f"Passage non reçu par la plateforme : {body['upload']}"
    assert card_counter(uid) == before + 1, "Le passage accepté doit être écrit sur la carte"
    print(f"✔ Abonnement de l'emplacement {body['contractIndex']} (vente n° {body['contractSale']['saleNumber']}) ; compteur de la carte {before} → {before + 1}.")

    step("ÉTAPE 3 : Anti-retour — second passage immédiat de la même carte")
    counter = card_counter(uid)
    body = tap(uid)
    assert body["decision"] == "REJECTED" and body["reason"] == "ALREADY_VALIDATED", "L'anti-retour aurait dû refuser le passage"
    assert card_counter(uid) == counter, "Un passage refusé n'écrit jamais la carte"
    print("✔ Passage refusé (ALREADY_VALIDATED), carte non écrite, refus remonté à la plateforme.")

    step("ÉTAPE 4 : Carte sans abonnement")
    bare = issue_card(with_subscription=False)
    body = tap(bare)
    assert body["decision"] == "REJECTED" and body["reason"] == "NO_SUBSCRIPTION", "Une carte sans abonnement doit être refusée"
    print("✔ Passage refusé (NO_SUBSCRIPTION).")

    step("ÉTAPE 5 : Perte déclarée — opposition à la borne")
    status, declared = http_call(f"/api/cards/{uid}/loss-declarations", "POST", {"reason": "LOST", "requestId": str(uuid.uuid4())}, token=ADMIN_TOKEN)
    assert status == 201, f"Déclaration de perte en échec : HTTP {status} {declared}"
    print(f"✔ Perte déclarée ; plan de reconstitution : {len(declared['plan']['contracts'])} abonnement(s) à reconstituer.")
    body = tap(uid)
    assert body["decision"] == "REJECTED" and body["reason"] == "CARD_OPPOSED", "La carte déclarée perdue doit être en opposition"
    print("✔ Passage refusé (CARD_OPPOSED).")

    step("ÉTAPE 6 : Traçabilité et contrôle des rôles")
    status, sales = http_call(f"/api/organizations/DEMO-TRANSIT/sales?cardUid={uid}", token=ADMIN_TOKEN)
    assert status == 200, f"Journal des ventes indisponible : {sales}"
    print("Journal des ventes de la carte (administrateur) :")
    for sale in sales["items"]:
        print(f" - n° {sale['saleNumber']} {sale['type']} le {sale['serviceDay']} : {sale['amountMillimes']} millimes, {sale['result']}")
    assert sorted(s["type"] for s in sales["items"]) == ["CARD_ISSUE", "SUBSCRIPTION"], "Ventes inattendues"
    status_term, _ = http_call(f"/api/organizations/DEMO-TRANSIT/sales?cardUid={uid}", token=TERMINAL_TOKEN)
    assert status_term == 403, "Une borne ne doit jamais lire le journal des ventes"
    status_sim, _ = http_call(PASSAGES, "POST", {"cardUid": uid, "lineId": "3", "sectionId": "S01"}, token=TERMINAL_TOKEN)
    assert status_sim == 403, "Le simulateur de borne est réservé à l'administrateur"
    print("✔ Journal des ventes et simulateur refusés à une borne (HTTP 403).")

    print("\n" + "=" * 70)
    print("✅ TOUTES LES VÉRIFICATIONS DU SCÉNARIO DE DÉMONSTRATION SONT VALIDÉES")
    print("=" * 70)


if __name__ == "__main__":
    main()
