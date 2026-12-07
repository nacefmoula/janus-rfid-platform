# JANUS — Analyse de l'état du projet

> **Date :** décembre 2026 — **Référence :** `main` au commit `e301a0b` (lot 5S.3c, PR #38).
> **Remplace** l'analyse de novembre 2026 (état au commit `3edefe4`, avant les lots 3 à 5A), toujours consultable dans l'historique git. Les risques qu'elle listait ont été traités ; leur sort est détaillé au §5.
> **Méthode :** lecture directe du code source, des migrations, de la configuration, de la CI, des tests et des documents du dépôt. **Aucun test n'a été relancé pour cette mise à jour** : les chiffres de tests sont ceux annoncés par le README (relevé du 27 novembre 2026, lot 5A), et les lots 5S n'ont depuis touché que le front et ses dépendances.
> **Légende :** ✅ vérifié dans le code · ⚠️ partiel · ❌ absent ou écart · 🔎 déduit, non prouvé par exécution.
> **Secrets :** `.env`, `GEMINI.md` et `monitoring/prometheus/metrics_token` n'ont pas été lus.
> **Documents liés :** [ARCHITECTURE.md](ARCHITECTURE.md) · [REGLES_METIER.md](REGLES_METIER.md) · [adr/README.md](adr/README.md).

---

## Sommaire
1. [Résumé](#1-résumé)
2. [Ce qui a changé depuis l'analyse de novembre](#2-ce-qui-a-changé-depuis-lanalyse-de-novembre)
3. [Cartographie actuelle](#3-cartographie-actuelle)
4. [Décisions prises (côté technique et côté fonctionnel)](#4-décisions-prises-côté-technique-et-côté-fonctionnel)
5. [Sort des risques de l'analyse précédente](#5-sort-des-risques-de-lanalyse-précédente)
6. [Risques et écarts actuels](#6-risques-et-écarts-actuels)
7. [Tests et qualité](#7-tests-et-qualité)
8. [Écart avec la cible produit](#8-écart-avec-la-cible-produit)
9. [Feuille de route recommandée](#9-feuille-de-route-recommandée)
10. [Dette technique et documentaire](#10-dette-technique-et-documentaire)

---

## 1. Résumé

JANUS est un **monolithe modulaire .NET 10 / PostgreSQL 18** de cartes sans contact, d'accès et de paiement, avec un premier module de **billettique de transport** et une SPA Angular 22 d'exploitation. Les cartes et les bornes sont simulées.

**Le cœur financier est solide.** Débit atomique sous verrou de ligne, idempotence par clé unique, réconciliation après commit ambigu, journal comptable append-only, recharge par crédit delta, droits PostgreSQL au strict minimum : ces garanties reposent sur la base, pas seulement sur le code.

**Le produit n'est pas qualifié pour la production.** Ce qui manque n'est plus la logique métier mais l'environnement de confiance :

1. TLS et gestion des secrets ;
2. identités d'opérateurs nominatives et isolation par organisation garantie par la base (RLS, lot 5B suspendu) ;
3. rôle de migration non superutilisateur et export de l'audit vers un stockage non modifiable ;
4. sauvegardes, tests de charge et tests de chaos réseau ;
5. authentification cryptographique des cartes (matériel DESFire EV3).

**Direction en cours :** la validation autonome des bornes. L'[ADR-009](adr/ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md) aligne l'[ADR-006](adr/ADR-006-validation-autonome.md) sur le cahier des charges (porte-monnaie hybride) et tranche les décisions 4a à 4e ; la décision 4d reste à valider par le propriétaire. Le lot 5B est suspendu à son profit.

## 2. Ce qui a changé depuis l'analyse de novembre

| Lot | PR | Apport |
|---|---|---|
| 3A | #26 | Tarif obligatoire au démarrage (fail-fast), entrées bornées (400 au lieu de 500 PostgreSQL 22001), horloge injectée (`TimeProvider`). |
| 3B | #27 | **Journal comptable `WalletLedgerEntries`**, crédit idempotent, consultation du ledger avec contrôle de réconciliation, garde optimiste `expectedBalanceMillimes`. |
| 3C | #28 | Synthèse financière réservée aux administrateurs : **les bornes ne voient plus d'agrégats**. |
| 3D | #29 | Garde de solde obligatoire sur les corrections absolues (428), l'interface ne réécrit plus jamais un solde (recharge par crédit avec `operationId` réutilisé). |
| 4 | #30 | **Architecture modulaire** : `Janus.Domain` pur, `Features/*`, `Program.cs` de 1 638 à 44 lignes, `FinancialTransactionRunner` unique, droits PostgreSQL par règle, `TreatWarningsAsErrors`, tests unitaires du domaine. |
| 5A | #32 | **Organisations et bornes en base** : jetons opaques hachés, expirants, révocables sans cache, `OrganizationId` partout, clés étrangères composites, droits par colonne, audit des bornes. |
| 5S.1 à 5S.3c | #34 à #38 | Dépendances : correctifs de sécurité du tooling, bascule vers `@angular/build`, montée **Angular 19 → 20 → 21 → 22.3 et TypeScript 6**. |

## 3. Cartographie actuelle

### 3.1 Arborescence utile

```text
janus-rfid-platform/
├── JanusRfid.slnx, Directory.Build.props   # Solution ; TreatWarningsAsErrors
├── compose.yaml, .env.example               # 6 services, 2 réseaux
├── .github/workflows/ci.yml                 # 5 jobs
├── scripts/init-postgres-least-privilege.sh # Rôle runtime + droits à l'initialisation
├── monitoring/                              # Prometheus, Grafana
├── simulator/                               # Simulateur de borne, scénario de bout en bout
├── src/Janus.Domain/                        # Règles pures
├── src/Janus.Api/                           # Features, Infrastructure, Security, Configuration, Observability, 8 migrations
├── src/Janus.Web/                           # SPA Angular 22
├── tests/                                   # Domain.Tests, Api.Tests, test_api.py, verify_metrics.py
└── docs/                                    # Ce dossier
```

### 3.2 Stack (✅ `package.json`, `.csproj`, `compose.yaml`)

.NET 10 / ASP.NET Core Minimal APIs · EF Core 10 + Npgsql · PostgreSQL 18 · Angular 22.3 / TypeScript 6 / RxJS 7.8 / Karma-Jasmine · Nginx 1.27 · OpenTelemetry 1.20 · Prometheus v2.54.1 · Grafana 11.2.0 · Docker Compose · GitHub Actions · Trivy · SonarCloud.

### 3.3 Surface d'API (✅ code actuel)

| Domaine | Routes | Accès |
|---|---|---|
| Validation | `POST /api/validations` | Borne |
| Portefeuille | `POST /api/cards/{uid}/credits`, `GET /api/cards/{uid}/ledger` | Admin |
| Cartes | `GET/PUT /api/cards/{uid}`, `GET /api/cards`, `GET /api/cards/{uid}/audit`, `GET /api/demo/cards` | Admin (audit : `audit:read`) |
| Organisations et bornes | `POST/GET /api/organizations`, `POST/GET /api/organizations/{code}/terminals`, `POST /api/terminals/{code}/revocation` | Admin |
| Simulateur | `GET /api/simulator/cards`, `GET /api/simulator/cards/{uid}/presence` | Borne ou Admin (sans solde ; une borne ne voit que son organisation) |
| Tableau de bord | `GET /api/dashboard/summary` | **Admin seulement** |
| Exploitation | `GET /metrics` (jeton dédié), `/health`, `/health/live`, `/health/ready` | Scraper/Admin ; anonyme |

## 4. Décisions prises (côté technique et côté fonctionnel)

Chaque décision est développée, avec ses alternatives écartées, dans l'ADR indiqué.

### 4.1 Décisions techniques

| Décision | Raison principale | ADR |
|---|---|---|
| Monolithe modulaire, domaine pur sans infrastructure | Tester les règles sans base ; les réutiliser côté borne ; éviter les microservices pour une transaction financière unique | [001](adr/ADR-001-monolithe-modulaire-et-domaine-pur.md) |
| Verrou pessimiste par carte (`FOR UPDATE`) en `READ COMMITTED` | Sérialiser exactement la ressource en conflit, sans échecs de sérialisation | [002](adr/ADR-002-ecritures-financieres-transactionnelles.md) |
| Idempotence par contrainte unique `(TerminalId, EventId)` et empreinte du payload | Distinguer rejeu et conflit ; garantie qui survit au redémarrage et au multi-instance | [002](adr/ADR-002-ecritures-financieres-transactionnelles.md) |
| Réconciliation dans un scope DI neuf après un commit ambigu ; pas de retry sur timeout de verrou | Ne jamais rejouer une écriture à l'aveugle ; ne pas amplifier une saturation | [002](adr/ADR-002-ecritures-financieres-transactionnelles.md) |
| Un seul `FinancialTransactionRunner` | Une boucle de résilience à auditer au lieu de trois | [002](adr/ADR-002-ecritures-financieres-transactionnelles.md), [001](adr/ADR-001-monolithe-modulaire-et-domaine-pur.md) |
| Montants entiers en millimes | Aucune erreur d'arrondi | [003](adr/ADR-003-journal-comptable-append-only.md) |
| Journal comptable unique, append-only, invariant `SUM = solde` | Preuve et réconciliation de chaque mouvement | [003](adr/ADR-003-journal-comptable-append-only.md) |
| Deux rôles PostgreSQL, migrateur isolé, droits par règle et par colonne, triggers d'immuabilité | Une API compromise ne peut ni changer le schéma ni réécrire l'audit | [004](adr/ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md) |
| Garde-fous de démarrage hors Development (jetons, mots de passe, tarif) | Aucun secret de démonstration ni tarif implicite en production | [004](adr/ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md) |
| Jetons de borne opaques, hachés, expirants, sans cache | Révocation immédiate ; aucun secret exploitable en base | [005](adr/ADR-005-organisations-et-bornes-enrolees.md) |
| `OrganizationId` partout, FK composites, aucun `DEFAULT` en base | La base garantit l'appartenance ; un oubli échoue au lieu de se rattacher en silence | [005](adr/ADR-005-organisations-et-bornes-enrolees.md) |
| Métriques à cardinalité bornée | Éviter l'explosion de séries (plus d'UID ni de code de borne en label) | [ARCHITECTURE §9](ARCHITECTURE.md) |
| Base partagée + RLS fermée par défaut (prévue) | Isolation garantie par la base, pas par un `Where` | [007](adr/ADR-007-isolation-multi-organisation-rls.md) |
| Bornes autonomes avec règle partagée, listes signées et file locale (proposée) | Service sans réseau, une seule implémentation de la règle | [006](adr/ADR-006-validation-autonome.md) |

### 4.2 Décisions fonctionnelles

| Décision | Raison principale | Détail |
|---|---|---|
| La recharge **ajoute** un montant, elle n'affecte pas un solde | Ne jamais effacer un passage concurrent | [REGLES_METIER §4.2](REGLES_METIER.md) |
| Correction d'un solde = exception, avec solde attendu déclaré | Refuser plutôt qu'écraser | [REGLES_METIER §4.3](REGLES_METIER.md) |
| Aucune recharge sur une carte révoquée | Ne pas créditer une carte volée | [REGLES_METIER §4.2](REGLES_METIER.md) |
| Ordre de décision : inconnue, révoquée, anti-passback, fonds | Du plus définitif au plus conjoncturel | [REGLES_METIER §3.2](REGLES_METIER.md) |
| Anti-passback par borne, sur l'horloge serveur, sur validations acceptées | Autoriser la correspondance, empêcher l'antidatage | [REGLES_METIER §3.4](REGLES_METIER.md) |
| Rejeu = décision d'origine, jamais recalculée | Réponse déterministe | [REGLES_METIER §3.5](REGLES_METIER.md) |
| Les bornes ne voient jamais de soldes | Équipement exposé physiquement | [REGLES_METIER §1](REGLES_METIER.md) |
| Une carte ne change jamais d'organisation | Responsabilité comptable | [REGLES_METIER §2](REGLES_METIER.md) |
| Révocation d'une borne immédiate et définitive | Réponse à incident sans exception | [REGLES_METIER §5.2](REGLES_METIER.md) |
| Tarif sans valeur par défaut | Un prix implicite est une décision cachée | [REGLES_METIER §3.3](REGLES_METIER.md) |

## 5. Sort des risques de l'analyse précédente

| # | Risque de novembre | Statut | Remarque |
|---|---|---|---|
| 1 | Perte de mise à jour financière (PUT absolu périmé) | ✅ **Corrigé** (3B, 3D) | Crédit delta idempotent ; PUT protégé (428 / 409). |
| 2 | Journal comptable incomplet | ✅ **Corrigé** (3B) | `WalletLedgerEntries`, invariant testé. |
| 3 | Identités et périmètre codés en dur | ⚠️ **Partiel** (5A) | Bornes et organisations en base ; administrateur et collecteur restent statiques ; `eventType` reste unique (`TRANSPORT_VALIDATION`). |
| 4 | Jetons statiques en HTTP clair | ⚠️ **Partiel** | Jetons de borne hachés et expirants ✅ ; **pas de TLS** ❌ ; jeton admin statique ❌. |
| 5 | Rôle de migration superutilisateur | ❌ **Ouvert** | Propre à l'image locale ; à traiter en production. |
| 6 | Tarif manquant → 500 silencieux | ✅ **Corrigé** (3A) | Refus de démarrage. |
| 7 | Validation d'entrée incomplète | ✅ **Corrigé** (3A) | `JanusSchemaLimits`, 400 explicites. |
| 8 | Agrégats financiers exposés aux bornes | ✅ **Corrigé** (3C) | `DashboardRead` réservé aux administrateurs. |
| 9 | `Program.cs` monolithique, GRANT en trois copies | ✅ **Corrigé** (4) | Modulaire ; droits par règle ; deux copies de la liste de colonnes subsistent (SQL + script), liées par test. |
| 10 | État en mémoire, tests non isolés | ⚠️ **Partiel** | Compteur de conflits toujours statique ; tests d'intégration désormais sur une **base jetable** (procédure dans `CLAUDE.md`). |

**Autres écarts de l'ancienne analyse :** `ANALYSE_PROJET` indiquait « horloge `DateTimeOffset.UtcNow` dans le PUT et le dashboard » (corrigé au 3A) ; « seed dupliquée » (corrigé au lot 4) ; « `GET /api/cards/{uid}` ne vérifie pas la longueur » (corrigé).

## 6. Risques et écarts actuels

Classés par gravité pour une mise en production. La priorité reprend celle du README §16.

| # | Gravité | Risque | Preuve | Remédiation |
|---|---|---|---|---|
| 1 | 🔴 Critique | **Pas de TLS ni de HSTS** : les jetons Bearer circulent en clair | `nginx.conf` écoute en HTTP (8080) ; compose en `Development` par défaut | Terminaison TLS 1.2/1.3 en amont (Nginx ou ingress), HSTS, certificats gérés hors dépôt |
| 2 | 🟠 Élevé | **Isolation entre organisations uniquement applicative** : un `Where` oublié suffit à fuiter ; les routes d'administration voient toutes les organisations | `CardsEndpoints`, `WalletEndpoints`, `DashboardEndpoints` sans filtre d'organisation (cohérent avec un admin de plateforme unique) | Lot 5B (RLS, [ADR-007](adr/ADR-007-isolation-multi-organisation-rls.md)) **avant d'héberger plusieurs clients réels** |
| 3 | 🟠 Élevé | **Administrateur unique et statique** : pas de nominativité (acteur toujours `ADMIN`), pas de rotation ni d'expiration | `JanusTokenAuthHandler` : `CreatePrincipal("ADMIN", …)` | Opérateurs en base (5B.2), puis OIDC |
| 4 | 🟠 Élevé | **`janus_app` superutilisateur** dans l'image `postgres:18` : il peut désactiver les triggers | README §9.2, §16 risque 3 | Rôle propriétaire `NOSUPERUSER` en production ; documenter l'interaction avec la RLS (ADR-007 §3) |
| 5 | 🟠 Élevé | **Audit modifiable par un superutilisateur** : les triggers couvrent l'erreur, pas la malveillance | README §16 risque 4 | Export continu vers un stockage non modifiable (WORM) ou un SIEM |
| 6 | 🟡 Moyen | **Unicité globale de l'UID de carte** (`IX_Cards_Uid`) : deux organisations ne peuvent pas émettre le même UID ; `organization_mismatch` révèle l'existence d'une carte ailleurs | `TransitCardConfiguration`, `CardsEndpoints` (note « Note 5B » dans le code) | Trancher avant 5B.1 ; décision déjà prise : `409 card_uid_unavailable` générique |
| 7 | 🟡 Moyen | **Un aller-retour serveur et un verrou par passage** : la borne est inutilisable sans réseau | Architecture de `POST /api/validations` | [ADR-006](adr/ADR-006-validation-autonome.md) (décisions 4a à 4e en attente) |
| 8 | 🟡 Moyen | **Réconciliation du commit ambigu non testée sous coupure TCP réelle** | Test par injection d'exception (`Test09`) | `toxiproxy` ou `tc netem` |
| 9 | 🟡 Moyen | **Aucune sauvegarde ni plan de reprise**, aucun test de charge | README §16 risque 7, §15.2 | Sauvegardes chiffrées, archivage WAL, restauration testée, tests k6 ou Locust |
| 10 | 🟡 Moyen | **UID seul = identité clonable** | Cartes simulées | DESFire EV3 avec authentification AES et SAM (ADR-006 option A) |
| 11 | 🟢 Faible | Compteur de conflits statique (faux en multi-instance) | `JanusMetrics` | Calculer depuis Prometheus ou la base |
| 12 | 🟢 Faible | Fenêtre entre authentification d'une borne et sa transaction : une requête peut encore aboutir juste avant une révocation | Test `CON01` | Relire la borne sous verrou si nécessaire (coût sur le chemin critique) |
| 13 | 🟢 Faible | Séries Prometheus historiques avec `terminal_id` jusqu'à expiration | README §16 risque 11 | Aucune |

## 7. Tests et qualité

### 7.1 Suites (chiffres annoncés par le README, relevé du 27 novembre 2026, non relancés pour cette mise à jour)

| Suite | Nature | Annoncé |
|---|---|---|
| `tests/Janus.Domain.Tests` | Unitaires, sans base | 85 |
| `tests/Janus.Api.Tests` | Intégration sur PostgreSQL réel, concurrence, privilèges, RBAC | 127 |
| `src/Janus.Web` | Unitaires Angular (Karma, Chrome sans interface) | 126 |
| `tests/test_api.py` | Boîte noire HTTP sur la pile compose | 41 |
| `simulator/demo_scenario.py`, `tests/verify_metrics.py` | Scénario de bout en bout ; vérification Prometheus (dont cardinalité) | — |

Les suites .NET d'intégration doivent tourner sur une **base jetable**, jamais sur la base de développement (procédure dans `CLAUDE.md`).

### 7.2 Couverture des flux critiques

| Flux | État |
|---|---|
| Débit nominal, solde insuffisant, révoquée, inconnue | ✅ |
| Double débit concurrent, solde jamais négatif | ✅ |
| Rejeu exact, conflit d'idempotence (dont en concurrence) | ✅ |
| Commit ambigu | ⚠️ injection applicative seulement |
| Crédit idempotent, invariant `SUM = solde`, immuabilité du ledger | ✅ |
| Garde `expectedBalance`, `stale_balance` | ✅ |
| Moindre privilège, triggers, gardes de production, migrateur | ✅ |
| Isolation entre organisations, révocation, expiration, suspension | ✅ |
| Perte de paquets réelle, charge soutenue, restauration de sauvegarde | ❌ |
| Matériel RFID | ❌ simulé |

### 7.3 Qualité statique

`TreatWarningsAsErrors` bloque tout avertissement du build. L'audit Roslyn complet (`AnalysisMode=All`) reste non bloquant, avec plusieurs centaines d'avertissements de convention connus. Les points SonarCloud de la PR #32 sont traités par le lot qualité : migrations déclarées code généré et exclues de l'analyse (la migration n'est pas modifiée), journalisation de `DemoTerminalEnrollment` passée en `[LoggerMessage]` (`CA1873`, `S6667`), `ValidationMetrics.RecordDebit` statique (`CA1822`), boucles simplifiées (`S3267`), ternaire imbriqué extrait (`S3358`), blocs vides et variables inutilisées des tests (`S108`, `S1481`). Reste volontairement `CA1862` sur la recherche de `GET /api/cards` : `ToUpper().Contains` est traduit en SQL par EF Core, la surcharge avec `StringComparison` ne l'est pas.

## 8. Écart avec la cible produit

| Élément | ✅ Existe | ⚠️ Partiel | ❌ Manque |
|---|---|---|---|
| **Multi-organisation** | Organisations, `OrganizationId` partout, bornes en base, isolation applicative, FK composites | Administrateur unique | RLS, opérateurs par organisation, suspension et réactivation, rotation de jeton, unicité d'UID à arbitrer |
| **Porte-monnaie** | Solde en millimes, ledger, crédit idempotent, correction protégée | Une seule monnaie, un seul tarif | Créance hors ligne (ADR-006 §4a), remboursement, plafonds par organisation |
| **Titres et produits** | — | — | Catalogue, carnets de trajets, validité temporelle, tarifs par ligne ou zone |
| **Modules par secteur** | Transport | `eventType` figé | Accès (hôtel, campus), événementiel, paiement ; stratégie de décision enfichable |
| **Administration web** | Cartes, audit, tableau de bord, simulateur | Jetons collés manuellement dans l'interface | Authentification réelle, gestion des organisations, des bornes et des opérateurs depuis l'interface |
| **Cartes et lecteurs réels** | — | `cardUid` de 64 caractères | DESFire EV3, SAM, diversification des clés, preuve cryptographique |
| **Hors ligne** | Fondations (`eventId` côté borne, idempotence, rafale de 60) | ADR-006 proposé | Endpoint de lot, listes signées, `Janus.Edge`, quarantaine ou créance |
| **Production** | Gardes de démarrage, migrateur isolé, images non-root, Trivy, sondes | Compose en `Development` par défaut | TLS, gestionnaire de secrets, rôle `NOSUPERUSER`, sauvegardes, journaux et traces centralisés, manifeste de déploiement |

## 9. Feuille de route recommandée

L'ordre ci-dessous est **ma recommandation d'architecte**, à valider par le propriétaire ; l'ordre en vigueur aujourd'hui (ADR-006 en tête, 5B et lot qualité suspendus) est une décision de direction.

1. **Valider l'ADR-009** (porte-monnaie hybride, réponses aux décisions 4a à 4e de l'ADR-006 ; 4d à confirmer), puis **simuler la carte DESFire et le SAM** derrière les ports matériels, avec le kit de conformité.
2. **TLS et gestion des secrets** : prérequis de toute exposition hors machine locale, y compris pour les lots de bornes autonomes (les jetons circuleraient en clair sur le réseau des bornes).
3. **Lot 5B (RLS, opérateurs)** avant d'accueillir un second client réel, et de préférence **avant** `Janus.Edge`, car les nouvelles tables (listes, anomalies) doivent naître sous RLS (ADR-007 §5). Trancher d'abord l'unicité de l'UID.
4. **Lot 6A puis 6B** (serveur : lots d'événements, listes signées), puis **6C** (`Janus.Edge`) et **6D** (bout en bout, tableaux Grafana de fenêtre de risque).
5. **Lot qualité** : points Sonar, exclusion des migrations, suppression des endpoints hérités et centralisation de la pagination faits ([ADR-008](adr/ADR-008-contrats-de-pagination-uniques.md)) ; reste le compteur de conflits.
6. **Exploitation** : sauvegardes et restauration testée, tests de charge et de chaos réseau, export WORM de l'audit, rôle de migration `NOSUPERUSER`.
7. **Matériel (6E)** : DESFire EV3 avec SAM, vérification des compteurs et MAC côté serveur.

## 10. Dette technique et documentaire

**Technique**
- Forme de la réponse de rejeu variable (solde et montant présents seulement dans le cas réconcilié).
- La permission `demo:read` est attribuée à l'administrateur mais aucune politique ne l'utilise 🔎.
- Raison `ACTIVE_CARD` pour un passage accepté : sémantique ambiguë, mais figée par contrat.
- `SecurityPathHelper` n'énumère pas les routes d'organisations et de bornes (elles tombent dans `other`, ce qui garde la cardinalité bornée mais réduit la lisibilité).
- Les listes `v_column_updates` (SQL du provisionneur et script shell) doivent rester identiques à la main.

**Documentaire**
- Le **README** reste la référence détaillée (plus de 800 lignes). Son statut des lots (5A fusionné, 5S) a été aligné par la PR #33 ; cette analyse n'ajoute que des liens vers les documents de `docs/`. Seul l'historique des lots P1 à P5 (§14.1) cite légitimement Angular 19.
- Les ADR 001 à 005 et 007 sont **rétrospectifs** : ils reflètent le code et les décisions connus, mais certaines dates précises de décision n'ont pas été conservées.
- Toute évolution de contrat d'API ou de règle métier doit être annoncée avant le code, puis consignée dans un ADR et dans le README (§17.2).
