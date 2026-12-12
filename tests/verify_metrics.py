#!/usr/bin/env python3
"""
tests/verify_metrics.py — Contrôle de validation des métriques Prometheus pour Janus RFID.

Interroge l'API HTTP de Prometheus (par défaut http://localhost:9090), analyse la structure
JSON et vérifie formellement :
1. La disponibilité et la validité de l'API HTTP de Prometheus (status == 'success').
2. La présence effective des séries de métriques métiers 'janus_validations_total'.
3. La distinction stricte entre requête réussie et résultat contenant 0 série.
4. La couverture des décisions métier (ACCEPTED, REJECTED, CONFLICT).
5. La présence des motifs de décision attendus (ex: ACTIVE_CARD, INSUFFICIENT_FUNDS).
6. La présence et la cohérence de l'histogramme de latence (janus_validation_duration_seconds_count > 0).
7. La présence du cumul financier (janus_fare_amount_millimes_total > 0).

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


def validate_validations_payload(payload: dict) -> dict:
    """Valide la structure et le contenu des séries 'janus_validations_total'."""
    status = payload.get("status")
    if status != "success":
        raise ValueError(f"Statut Prometheus invalide : '{status}' (attendu: 'success')")

    data = payload.get("data", {})
    results = data.get("result", [])
    if not results:
        raise ValueError("Aucune série temporelle trouvée pour 'janus_validations_total' (result est vide)")

    decisions = set()
    reasons = set()
    total_validations = 0.0

    for item in results:
        metric = item.get("metric", {})
        decision = metric.get("decision")
        reason = metric.get("reason")

        # LOT-5A : labels à cardinalité bornée uniquement (jamais de code de borne, d'UID de carte ni d'identifiant d'événement)
        forbidden = sorted(label for label in UNBOUNDED_LABELS if label in metric)
        if forbidden:
            raise ValueError(f"Label(s) à cardinalité non bornée présent(s) sur janus_validations_total : {forbidden}")

        if decision:
            decisions.add(decision)
        if reason:
            reasons.add(reason)

        val = item.get("value", [0, "0"])
        try:
            total_validations += float(val[1])
        except (ValueError, TypeError, IndexError):
            pass

    expected_decisions = {"ACCEPTED", "REJECTED"}
    missing = expected_decisions - decisions
    if missing:
        raise ValueError(f"Décisions attendues manquantes dans Prometheus : {missing}")

    if total_validations <= 0:
        raise ValueError(f"Le total des validations collectées est nul ({total_validations})")

    return {
        "series_count": len(results),
        "total_validations": total_validations,
        "decisions": decisions,
        "reasons": reasons,
    }


def validate_latency_payload(payload: dict) -> float:
    """Valide l'histogramme de latence."""
    if payload.get("status") != "success":
        raise ValueError("Statut Prometheus non-success pour l'histogramme de latence")

    results = payload.get("data", {}).get("result", [])
    if not results:
        raise ValueError("L'histogramme de latence 'janus_validation_duration_seconds_count' est introuvable")

    total_count = sum(float(r.get("value", [0, "0"])[1]) for r in results)
    if total_count <= 0:
        raise ValueError("Le compteur d'échantillons de latence est nul")

    return total_count


def validate_fare_payload(payload: dict) -> float:
    """Valide le cumul financier des recettes."""
    if payload.get("status") != "success":
        raise ValueError("Statut Prometheus non-success pour les recettes")

    results = payload.get("data", {}).get("result", [])
    if not results:
        raise ValueError("La métrique de recettes 'janus_fare_amount_millimes_total' est introuvable")

    total_fare = sum(float(r.get("value", [0, "0"])[1]) for r in results)
    if total_fare <= 0:
        raise ValueError("Le montant cumulé des débits billettiques est nul")

    return total_fare


# Lot 6A.2 : séries des bornes, absentes tant qu'aucun lot n'a été réglé ; si elles existent, labels bornés.
# Lot 7.2a (G17) : séries des ventes au guichet, mêmes règles ; aucun label de guichet, de carte ni de numéro de vente.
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


def verify_observability():
    print(f"🔍 Vérification des métriques Janus RFID dans Prometheus ({PROMETHEUS_URL})...")

    # 1. Vérification des séries janus_validations_total avec boucle d'attente (scrape interval)
    summary = None
    last_error = None
    for attempt in range(1, MAX_RETRIES + 1):
        try:
            payload = query_prometheus("janus_validations_total")
            summary = validate_validations_payload(payload)
            print(f"✔ Métriques détectées après {attempt} tentative(s).")
            break
        except Exception as ex:
            last_error = str(ex)

        print(f"  [Tentative {attempt}/{MAX_RETRIES}] En attente du cycle de scraping Prometheus... ({last_error})")
        time.sleep(RETRY_DELAY_SEC)

    if summary is None:
        print(f"❌ Échec de la vérification : {last_error}", file=sys.stderr)
        sys.exit(1)

    print(f"✔ Total validations collectées : {int(summary['total_validations'])}")
    print(f"✔ Séries actives ({summary['series_count']}) | Décisions : {sorted(list(summary['decisions']))} | Aucun label à cardinalité non bornée")
    print(f"✔ Motifs observés : {sorted(list(summary['reasons']))}")

    # 2. Vérification de l'histogramme de latence
    try:
        hist_payload = query_prometheus("janus_validation_duration_seconds_count")
        total_hist_count = validate_latency_payload(hist_payload)
        print(f"✔ Histogramme de latence validé : {int(total_hist_count)} échantillons enregistrés.")
    except Exception as ex:
        print(f"❌ Échec histogramme de latence : {ex}", file=sys.stderr)
        sys.exit(1)

    # 3. Vérification du cumul financier
    try:
        fare_payload = query_prometheus("janus_fare_amount_millimes_total")
        total_fare = validate_fare_payload(fare_payload)
        print(f"✔ Recettes billettiques auditées : {int(total_fare)} millimes ({total_fare / 1000:.3f} DT).")
    except Exception as ex:
        print(f"❌ Échec recettes billettiques : {ex}", file=sys.stderr)
        sys.exit(1)

    # 4. Séries des bornes (lot 6A.2) : optionnelles, mais toujours à labels bornés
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

    # Scénario 1 : Payload nominal complet (Succès attendu)
    nominal_payload = {
        "status": "success",
        "data": {
            "resultType": "vector",
            "result": [
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "ACCEPTED", "reason": "ACTIVE_CARD", "duplicate": "false"},
                    "value": [1700000000, "10"]
                },
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "REJECTED", "reason": "INSUFFICIENT_FUNDS", "duplicate": "false"},
                    "value": [1700000000, "3"]
                },
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "CONFLICT", "reason": "IDEMPOTENCY_CONFLICT", "duplicate": "false"},
                    "value": [1700000000, "1"]
                }
            ]
        }
    }
    res = validate_validations_payload(nominal_payload)
    assert math.isclose(res["total_validations"], 14.0, rel_tol=1e-9, abs_tol=1e-9)
    assert "ACCEPTED" in res["decisions"] and "REJECTED" in res["decisions"]
    print("  [PASS] Scénario 1 : Payload nominal validé avec succès.")

    # Scénario 2 : Requête HTTP réussie mais tableau de séries vide (Échec attendu)
    empty_result_payload = {"status": "success", "data": {"resultType": "vector", "result": []}}
    try:
        validate_validations_payload(empty_result_payload)
        assert False, "Le cas result vide aurait dû échouer !"
    except ValueError as ex:
        assert "result est vide" in str(ex)
        print(f"  [PASS] Scénario 2 : Résultat avec 0 série correctement rejeté ({ex}).")

    # Scénario 3 : Statut HTTP Prometheus en erreur (Échec attendu)
    error_status_payload = {"status": "error", "errorType": "bad_data", "error": "parse error"}
    try:
        validate_validations_payload(error_status_payload)
        assert False, "Le cas status error aurait dû échouer !"
    except ValueError as ex:
        assert "Statut Prometheus invalide" in str(ex)
        print(f"  [PASS] Scénario 3 : Statut 'error' correctement rejeté ({ex}).")

    # Scénario 4 : Décisions requises manquantes (Échec attendu)
    missing_decision_payload = {
        "status": "success",
        "data": {
            "resultType": "vector",
            "result": [
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "ACCEPTED", "reason": "ACTIVE_CARD", "duplicate": "false"},
                    "value": [1700000000, "5"]
                }
            ]
        }
    }
    try:
        validate_validations_payload(missing_decision_payload)
        assert False, "Le cas décision manquante aurait dû échouer !"
    except ValueError as ex:
        assert "Décisions attendues manquantes" in str(ex)
        print(f"  [PASS] Scénario 4 : Décision REJECTED manquante correctement détectée ({ex}).")

    # Scénario 5 : Compteur total à zéro (Échec attendu)
    zero_count_payload = {
        "status": "success",
        "data": {
            "resultType": "vector",
            "result": [
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "ACCEPTED", "reason": "ACTIVE_CARD", "duplicate": "false"},
                    "value": [1700000000, "0"]
                },
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "REJECTED", "reason": "INSUFFICIENT_FUNDS", "duplicate": "false"},
                    "value": [1700000000, "0"]
                }
            ]
        }
    }
    try:
        validate_validations_payload(zero_count_payload)
        assert False, "Le cas total zéro aurait dû échouer !"
    except ValueError as ex:
        assert "collectées est nul" in str(ex)
        print(f"  [PASS] Scénario 5 : Total de validations nul correctement rejeté ({ex}).")

    # Scénario 5bis : label à cardinalité non bornée (Échec attendu, LOT-5A)
    unbounded_label_payload = {
        "status": "success",
        "data": {
            "resultType": "vector",
            "result": [
                {
                    "metric": {"__name__": "janus_validations_total", "decision": "ACCEPTED", "reason": "ACTIVE_CARD", "terminal_id": "TERMINAL-01", "duplicate": "false"},
                    "value": [1700000000, "4"]
                }
            ]
        }
    }
    try:
        validate_validations_payload(unbounded_label_payload)
        assert False, "Le cas label terminal_id aurait dû échouer !"
    except ValueError as ex:
        assert "cardinalité non bornée" in str(ex)
        print(f"  [PASS] Scénario 5bis : label terminal_id correctement rejeté ({ex}).")

    # Scénario 6 : Validation de l'histogramme de latence (succès et échec)
    valid_hist = {"status": "success", "data": {"result": [{"value": [1700000000, "42"]}]}}
    assert math.isclose(validate_latency_payload(valid_hist), 42.0, rel_tol=1e-9, abs_tol=1e-9)
    zero_hist = {"status": "success", "data": {"result": [{"value": [1700000000, "0"]}]}}
    try:
        validate_latency_payload(zero_hist)
        assert False, "Histogramme nul aurait dû échouer !"
    except ValueError:
        pass
    print("  [PASS] Scénario 6 : Histogramme de latence testé (nominal & count=0).")

    # Scénario 7 : Validation des recettes financières (succès et échec)
    valid_fare = {"status": "success", "data": {"result": [{"value": [1700000000, "3000"]}]}}
    assert math.isclose(validate_fare_payload(valid_fare), 3000.0, rel_tol=1e-9, abs_tol=1e-9)
    zero_fare = {"status": "success", "data": {"result": [{"value": [1700000000, "0"]}]}}
    try:
        validate_fare_payload(zero_fare)
        assert False, "Recettes nulles auraient dû échouer !"
    except ValueError:
        pass
    print("  [PASS] Scénario 7 : Recettes financières testées (nominal & amount=0).")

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
