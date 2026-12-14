#!/usr/bin/env python3
"""
tests/verify_metrics.py — Contrôle de validation des métriques Prometheus pour Janus RFID.

Interroge l'API HTTP de Prometheus (par défaut http://localhost:9090), analyse la structure
JSON et vérifie formellement :
1. La disponibilité et la validité de l'API HTTP de Prometheus (status == 'success').
2. La présence effective des séries métier exigées après test_api.py et demo_scenario.py : ventes au guichet
   (janus_sales_total, janus_sale_amount_millimes_total) et règlements des passages (janus_edge_settlements_total).
3. La distinction stricte entre requête réussie et résultat contenant 0 série, et un total strictement positif.
4. Des labels à cardinalité bornée et des valeurs connues sur toutes les séries métier.
5. Lot 7.3b (ADR-010, R7) : l'absence des séries du porte-monnaie retiré (validation en ligne, latence, recettes du débit).

Supporte un mode d'auto-test reproductible avec simulation de scénarios de réussite et d'échec :
    python3 tests/verify_metrics.py --self-test
"""

import json
import math
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

PROMETHEUS_URL = os.environ.get("PROMETHEUS_URL", "http://localhost:9090").rstrip("/")
MAX_RETRIES = int(os.environ.get("PROMETHEUS_CHECK_RETRIES", "10"))
RETRY_DELAY_SEC = float(os.environ.get("PROMETHEUS_CHECK_DELAY", "2.0"))


# Labels interdits : leur nombre de valeurs n'est pas borné (une série par borne, carte ou événement).
UNBOUNDED_LABELS = ("terminal_id", "card_uid", "cardUid", "event_id", "eventId", "operation_id", "counter_code", "sale_number")


def query_prometheus(query: str, base_url: str = PROMETHEUS_URL) -> dict:
    """Interroge l'endpoint /api/v1/query de Prometheus et retourne le JSON décodé."""
    url = f"{base_url}/api/v1/query?{urllib.parse.urlencode({'query': query})}"
    req = urllib.request.Request(url, headers={"Accept": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=10) as resp:
            if resp.status != 200:
                raise RuntimeError(f"HTTP {resp.status} reçu lors de l'interrogation de Prometheus: {url}")
            raw = resp.read().decode("utf-8")
            return json.loads(raw)
    except urllib.error.URLError as e:
        raise RuntimeError(f"Impossible de joindre Prometheus sur {url}: {e}") from e
    except json.JSONDecodeError as e:
        raise RuntimeError(f"Réponse JSON invalide reçue de Prometheus: {e}") from e


# Lot 6A.2 : séries des bornes ; lot 7.2a (G17) : séries des ventes au guichet. Labels toujours bornés : aucun label de
# borne, de guichet, de carte ni de numéro de vente.
SALE_TYPES = {"SUBSCRIPTION", "CARD_ISSUE", "PROFILE_RENEWAL", "RECONSTITUTION", "NEW_CARD_FEE", "UNKNOWN"}
EDGE_LABEL_SETS = {
    "janus_edge_settlements_total": {"outcome": {"POSTED", "REWIND_NOT_POSTED", "GAP_CLOSED", "LATE_AFTER_GAP"}},
    "janus_edge_anomalies_total": {"type": {
        "CARD_COUNTER_GAP", "CARD_COUNTER_REWIND", "CARD_MAC_INVALID", "MIRROR_MISMATCH", "CLOCK_SKEW", "STALE_EVENT",
        "OPPOSED_AT_EVENT_TIME", "UNKNOWN_CARD_ACCEPTED", "LISTS_STALE", "TERMINAL_SEQUENCE_GAP", "ZONE_DEFAULTED", "FARE_NOT_FOUND",
        # Lot 7.0b (contrat v2) ; MIRROR_MISMATCH, ZONE_DEFAULTED et FARE_NOT_FOUND ne sont plus levés mais restent valides (historique).
        "CARD_DATA_INVALID", "SERVICE_DAY_MISMATCH", "SECTION_DEFAULTED",
        # Lot 7.2a (G12).
        "CONTRACT_WITHOUT_SALE"}},
    "janus_sales_total": {"type": SALE_TYPES, "outcome": {"RECORDED", "DUPLICATE", "CONFLICT", "ANOMALY", "INVALID"}},
    "janus_sale_amount_millimes_total": {"type": SALE_TYPES - {"UNKNOWN"}},
    # Lot 7.2b-2 (H15) : déclarations de perte ou de vol, par motif seulement (jamais d'UID de carte).
    "janus_card_oppositions_total": {"reason": {"LOST", "STOLEN"}},
    # Lot 7.2c (P8) : porteurs purgés en fin de conservation, sans aucun label métier (ni porteur ni organisation).
    "janus_holders_purged_total": {},
}
# Labels ajoutés par l'exportateur et par Prometheus (cible, ressource OpenTelemetry) : seuls admis sur une série sans label métier.
INFRA_LABELS = {"__name__", "job", "instance", "application", "environment", "otel_scope_name", "otel_scope_version", "otel_scope_schema_url"}


def validate_edge_payload(metric: str, payload: dict) -> int:
    """Valide une série des bornes (optionnelle) : aucun label non borné, valeurs du label métier connues."""
    if payload.get("status") != "success":
        raise ValueError(f"Statut Prometheus non-success pour {metric}")
    label_sets = EDGE_LABEL_SETS[metric]
    results = payload.get("data", {}).get("result", [])
    for r in results:
        labels = r.get("metric", {})
        forbidden = [name for name in UNBOUNDED_LABELS if name in labels]
        if forbidden:
            raise ValueError(f"Label(s) à cardinalité non bornée présent(s) sur {metric} : {forbidden}")
        for label, allowed in label_sets.items():
            if labels.get(label) not in allowed:
                raise ValueError(f"Valeur inconnue du label {label} sur {metric} : {labels.get(label)}")
        if not label_sets:
            extra = sorted(set(labels) - INFRA_LABELS)
            if extra:
                raise ValueError(f"Label(s) métier interdit(s) sur {metric} : {extra}")
    return len(results)


# Séries exigées non vides après test_api.py et demo_scenario.py (ventes et passages réglés).
REQUIRED_METRICS = ("janus_sales_total", "janus_sale_amount_millimes_total", "janus_edge_settlements_total")
# Lot 7.3b (R7) : séries du porte-monnaie retiré, qui ne doivent plus jamais réapparaître.
REMOVED_METRICS = ("janus_validations_total", "janus_validation_duration_seconds_count", "janus_fare_amount_millimes_total")


def validate_required_payload(metric: str, payload: dict) -> float:
    """Série exigée : au moins une série, labels bornés et connus, total strictement positif."""
    count = validate_edge_payload(metric, payload)
    if count == 0:
        raise ValueError(f"Aucune série temporelle trouvée pour '{metric}' (result est vide)")
    total = 0.0
    for r in payload["data"]["result"]:
        val = r.get("value")
        if not isinstance(val, list) or len(val) != 2:
            raise ValueError(f"Valeur mal formée sur {metric} : {val}")
        total += float(val[1])
    if total <= 0:
        raise ValueError(f"Le total de '{metric}' est nul ({total})")
    return total


def validate_removed_payload(metric: str, payload: dict) -> None:
    """Série retirée : la requête réussit et ne renvoie aucune série."""
    if payload.get("status") != "success":
        raise ValueError(f"Statut Prometheus non-success pour {metric}")
    if payload.get("data", {}).get("result", []):
        raise ValueError(f"La série retirée '{metric}' est encore exposée")


def verify_observability():
    print(f"🔍 Vérification des métriques Janus RFID dans Prometheus ({PROMETHEUS_URL})...")

    # 1. Séries exigées, avec boucle d'attente (intervalle de scraping)
    totals = None
    last_error = None
    for attempt in range(1, MAX_RETRIES + 1):
        try:
            totals = {metric: validate_required_payload(metric, query_prometheus(metric)) for metric in REQUIRED_METRICS}
            print(f"✔ Métriques détectées après {attempt} tentative(s).")
            break
        except Exception as ex:
            last_error = str(ex)

        print(f"  [Tentative {attempt}/{MAX_RETRIES}] En attente du cycle de scraping Prometheus... ({last_error})")
        time.sleep(RETRY_DELAY_SEC)

    if totals is None:
        print(f"❌ Échec de la vérification : {last_error}", file=sys.stderr)
        sys.exit(1)

    print(f"✔ Ventes reçues : {int(totals['janus_sales_total'])} ; montant encaissé : {int(totals['janus_sale_amount_millimes_total'])} millimes")
    print(f"✔ Règlements des passages : {int(totals['janus_edge_settlements_total'])}")

    # 2. Séries du porte-monnaie retiré (lot 7.3b) : absentes
    for metric in REMOVED_METRICS:
        try:
            validate_removed_payload(metric, query_prometheus(metric))
            print(f"✔ {metric} : absente (porte-monnaie retiré).")
        except Exception as ex:
            print(f"❌ Échec {metric} : {ex}", file=sys.stderr)
            sys.exit(1)

    # 3. Toutes les séries métier : labels bornés
    for metric in EDGE_LABEL_SETS:
        try:
            count = validate_edge_payload(metric, query_prometheus(metric))
            print(f"✔ {metric} : {count} série(s), labels bornés.")
        except Exception as ex:
            print(f"❌ Échec {metric} : {ex}", file=sys.stderr)
            sys.exit(1)

    print("\n✅ TOUS LES CONTRÔLES D'OBSERVABILITÉ PROMETHEUS SONT VALIDÉS AVEC SUCCÈS.")


def run_self_tests():
    """Exécute une suite de tests unitaires simulant des réponses Prometheus réelles et dégradées."""
    print("🧪 Exécution des auto-tests de 'verify_metrics.py' (scénarios de succès et d'échec)...")

    def sale_series(labels, value):
        return {"metric": {"__name__": "janus_sales_total", **labels}, "value": [1700000000, value]}

    # Scénario 1 : série exigée nominale (deux séries bornées, total 14)
    nominal = {"status": "success", "data": {"result": [sale_series({"type": "CARD_ISSUE", "outcome": "RECORDED"}, "10"),
                                                        sale_series({"type": "SUBSCRIPTION", "outcome": "ANOMALY"}, "4")]}}
    assert math.isclose(validate_required_payload("janus_sales_total", nominal), 14.0, rel_tol=1e-9, abs_tol=1e-9)
    print("  [PASS] Scénario 1 : Série exigée nominale validée (total 14).")

    # Scénarios 2 à 5 : résultat vide, statut d'erreur, total nul, valeur mal formée
    failures = {
        "vide": {"status": "success", "data": {"result": []}},
        "statut error": {"status": "error", "errorType": "bad_data", "error": "parse error"},
        "total nul": {"status": "success", "data": {"result": [sale_series({"type": "CARD_ISSUE", "outcome": "RECORDED"}, "0")]}},
        "valeur mal formée": {"status": "success", "data": {"result": [{"metric": {"type": "CARD_ISSUE", "outcome": "RECORDED"}, "value": "3"}]}},
    }
    for name, payload in failures.items():
        try:
            validate_required_payload("janus_sales_total", payload)
            assert False, f"Le cas {name} aurait dû échouer !"
        except ValueError as ex:
            print(f"  [PASS] Scénario {name} correctement rejeté ({ex}).")

    # Scénario 6 : série exigée avec un label non borné
    unbounded = {"status": "success", "data": {"result": [sale_series({"type": "CARD_ISSUE", "outcome": "RECORDED", "card_uid": "04A1B2C3D4E5F6"}, "1")]}}
    try:
        validate_required_payload("janus_sales_total", unbounded)
        assert False, "Le cas label card_uid aurait dû échouer !"
    except ValueError as ex:
        assert "cardinalité non bornée" in str(ex)
        print(f"  [PASS] Scénario 6 : label card_uid correctement rejeté ({ex}).")

    # Scénario 7 : séries retirées (lot 7.3b) : absentes acceptées, présentes ou statut d'erreur rejetés
    validate_removed_payload("janus_validations_total", {"status": "success", "data": {"result": []}})
    for payload in ({"status": "success", "data": {"result": [{"metric": {"decision": "ACCEPTED"}, "value": [1700000000, "1"]}]}},
                    {"status": "error", "error": "timeout"}):
        try:
            validate_removed_payload("janus_validations_total", payload)
            assert False, f"Série retirée {payload} aurait dû échouer !"
        except ValueError:
            pass
    print("  [PASS] Scénario 7 : Séries du porte-monnaie retiré testées (absente, présente, statut d'erreur).")

    # Scénario 8 : séries des bornes (lot 6A.2) : absentes, bornées, puis label non borné ou valeur inconnue
    assert validate_edge_payload("janus_edge_settlements_total", {"status": "success", "data": {"result": []}}) == 0
    ok_edge = {"status": "success", "data": {"result": [{"metric": {"__name__": "janus_edge_settlements_total", "outcome": "POSTED"}, "value": [1700000000, "3"]}]}}
    assert validate_edge_payload("janus_edge_settlements_total", ok_edge) == 1
    for bad_labels in ({"outcome": "POSTED", "card_uid": "04A1B2C3D4E5F6"}, {"outcome": "SOMETHING_ELSE"}):
        bad_edge = {"status": "success", "data": {"result": [{"metric": bad_labels, "value": [1700000000, "1"]}]}}
        try:
            validate_edge_payload("janus_edge_settlements_total", bad_edge)
            assert False, f"Série des bornes {bad_labels} aurait dû échouer !"
        except ValueError:
            pass
    print("  [PASS] Scénario 8 : Séries des bornes testées (absentes, bornées, label non borné, valeur inconnue).")

    # Scénario 9 : séries des ventes (lot 7.2a) : deux labels bornés ; un code de guichet ou une issue inconnue échoue
    ok_sale = {"status": "success", "data": {"result": [{"metric": {"__name__": "janus_sales_total", "type": "CARD_ISSUE", "outcome": "RECORDED"}, "value": [1700000000, "2"]}]}}
    assert validate_edge_payload("janus_sales_total", ok_sale) == 1
    for bad_labels in ({"type": "CARD_ISSUE", "outcome": "RECORDED", "terminal_id": "GUICHET-01"}, {"type": "CARD_ISSUE", "outcome": "LOST"}, {"outcome": "RECORDED"}):
        bad_sale = {"status": "success", "data": {"result": [{"metric": bad_labels, "value": [1700000000, "1"]}]}}
        try:
            validate_edge_payload("janus_sales_total", bad_sale)
            assert False, f"Série des ventes {bad_labels} aurait dû échouer !"
        except ValueError:
            pass
    print("  [PASS] Scénario 9 : Séries des ventes testées (labels bornés, label non borné, valeur inconnue).")

    # Scénario 10 : oppositions (lot 7.2b-2, H15) : motif borné ; un UID de carte ou un motif inconnu échoue
    ok_opp = {"status": "success", "data": {"result": [{"metric": {"__name__": "janus_card_oppositions_total", "reason": "STOLEN"}, "value": [1700000000, "1"]}]}}
    assert validate_edge_payload("janus_card_oppositions_total", ok_opp) == 1
    for bad_labels in ({"reason": "LOST", "card_uid": "04A1B2C3D4E5F6"}, {"reason": "BROKEN"}, {}):
        bad_opp = {"status": "success", "data": {"result": [{"metric": bad_labels, "value": [1700000000, "1"]}]}}
        try:
            validate_edge_payload("janus_card_oppositions_total", bad_opp)
            assert False, f"Série des oppositions {bad_labels} aurait dû échouer !"
        except ValueError:
            pass
    print("  [PASS] Scénario 10 : Séries des oppositions testées (motif borné, UID de carte, motif inconnu).")

    # Scénario 11 : purges de porteurs (lot 7.2c, P8) : aucun label métier ; un identifiant de porteur ou une organisation échoue
    ok_purge = {"status": "success", "data": {"result": [{"metric": {"__name__": "janus_holders_purged_total", "job": "janus-api", "instance": "api:8080",
                                                                     "otel_scope_name": "Janus.Api"}, "value": [1700000000, "3"]}]}}
    assert validate_edge_payload("janus_holders_purged_total", ok_purge) == 1
    assert validate_edge_payload("janus_holders_purged_total", {"status": "success", "data": {"result": []}}) == 0
    for bad_labels in ({"holder_id": "42"}, {"organization": "DEMO-TRANSIT"}, {"card_uid": "04A1B2C3D4E5F6"}):
        bad_purge = {"status": "success", "data": {"result": [{"metric": bad_labels, "value": [1700000000, "1"]}]}}
        try:
            validate_edge_payload("janus_holders_purged_total", bad_purge)
            assert False, f"Série des purges {bad_labels} aurait dû échouer !"
        except ValueError:
            pass
    print("  [PASS] Scénario 11 : Séries des purges de porteurs testées (sans label, identifiant de porteur, organisation).")

    print("\n✅ TOUS LES AUTO-TESTS UNITAIRES (11/11) SONT VALIDÉS AVEC SUCCÈS.")


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] in ("--self-test", "-t"):
        run_self_tests()
    else:
        verify_observability()
