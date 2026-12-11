# JANUS — Plateforme de cartes, d'accès et de paiements

*Premier module livré : la billettique de transport (validation des passages et débit du porte-monnaie). Les modules accès et paiement par organisation sont planifiés (voir §15.2).*

**Documentation officielle de référence du projet d'ingénierie — État vérifié au 27 novembre 2026**

- **Branche de référence :** `main` (Lots 1 à 5A et 5S intégrés ; PR #26 à #32 et #34 à #38, CI GitHub Actions verte sur `main`). Prochain lot : 6 (validation autonome des bornes, conception en cours) ; le lot 5B (Row-Level Security, opérateurs par organisation) est en pause.
- **Documentation complémentaire :** [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) (architecture et raisons des choix), [`docs/REGLES_METIER.md`](docs/REGLES_METIER.md) (règles fonctionnelles), [`docs/ANALYSE_PROJET.md`](docs/ANALYSE_PROJET.md) (état, risques, feuille de route) et [`docs/adr/`](docs/adr/README.md) (décisions d'architecture 001 à 007).
- **Jalons précédents :** Lot 2C.1 `849650e` (fin de la chaîne sécurité / résilience) ; `main` avant Lot 1 : `0bd75e6` (PR #25)
- **Technologies principales :** ASP.NET Core 10 Minimal APIs (C# / `.NET 10.0`), Entity Framework Core 10.0.0, PostgreSQL 18, Angular 22.3 (TypeScript 6.0), Nginx 1.27 Alpine, OpenTelemetry 1.20, Prometheus v2.54.1, Grafana 11.2.0, Docker Compose, GitHub Actions, SonarCloud, Trivy v0.36.0.

> [!WARNING]
> **Statut de qualification et avertissement d'exploitation :**
> **JANUS RFID** est un prototype d'ingénierie logicielle et DevSecOps (Projet de Fin d'Études — ESPRIT) conçu pour démontrer la rigueur transactionnelle, le cloisonnement des privilèges et l'observabilité d'un système central de billettique de transport.
> - **Couche matérielle RFID simulée :** Le système ne pilote pas de lecteur NFC/RFID physique ni de module matériel cryptographique SAM (*Secure Access Module*) / puce MIFARE DESFire EV3. Les passages de titres sont émulés par des identifiants UID transmis via API REST par le simulateur Angular ou les scripts Python.
> - **Non qualifié pour la production en l'état :** Le déploiement local fonctionne en HTTP (sans terminaison TLS/HTTPS active) et les journaux d'audit ne sont pas encore répliqués vers un puits externe immuable (WORM/SIEM).

---

## Sommaire

1. [Vue d'ensemble et objectifs](#1-vue-densemble-et-objectifs)
2. [Stack technique vérifiée](#2-stack-technique-vérifiée)
3. [Architecture technique](#3-architecture-technique)
4. [Arborescence complète du dépôt](#4-arborescence-complète-du-dépôt)
5. [Catalogue exhaustif des fonctionnalités](#5-catalogue-exhaustif-des-fonctionnalités)
6. [Documentation détaillée des API REST](#6-documentation-détaillée-des-api-rest)
7. [Modèle de données et migrations EF Core](#7-modèle-de-données-et-migrations-ef-core)
8. [Garanties transactionnelles et financières](#8-garanties-transactionnelles-et-financières)
9. [Sécurité et modèle de confiance](#9-sécurité-et-modèle-de-confiance)
10. [Configuration et variables d'environnement](#10-configuration-et-variables-denvironnement)
11. [Installation, démarrage local et exploitation](#11-installation-démarrage-local-et-exploitation)
12. [Tests automatisés et validation](#12-tests-automatisés-et-validation)
13. [CI/CD et chaîne DevSecOps](#13-cicd-et-chaîne-devsecops)
14. [Historique des lots d'ingénierie (Lots P1 à 4)](#14-historique-des-lots-dingénierie-lots-p1-à-4)
15. [État du projet au 27 novembre 2026 — documentation de référence](#15-état-du-projet-au-27-novembre-2026--documentation-de-référence)
16. [Limites et risques connus](#16-limites-et-risques-connus)
17. [Contribution, qualité et maintenance documentaire](#17-contribution-qualité-et-maintenance-documentaire)
18. [Glossaire et références internes](#18-glossaire-et-références-internes)

---

## 1. Vue d'ensemble et objectifs

### 1.1 Problème métier visé
Dans un réseau de transport public, les bornes de validation soumettent des événements de passage soumis à de fortes contraintes de concurrence, de latence et d'instabilité réseau (retransmissions après perte d'acquittement, tentatives de double passage, erreurs d'opérateur). Sans garanties transactionnelles strictes au niveau de la base de données et de l'API, un système billettique s'expose à :
- des **doubles débits** lors de la retransmission d'un même événement de passage après une micro-coupure ;
- des **soldes négatifs** (*race conditions* de type *check-then-act* lorsque deux validations concurrentes ciblent la même carte) ;
- des **fraudes par repassage immédiat** (*passback*) d'une même carte sur un même valideur ;
- une **compromission latérale** si une borne de validation ou le compte applicatif de l'API dispose de privilèges administratifs ou DDL sur la base de données.

### 1.2 Acteurs et rôles implémentés
L'authentification et le contrôle d'accès reposent sur trois rôles serveur résolus par [`src/Janus.Api/Security/JanusTokenAuthHandler.cs`](src/Janus.Api/Security/JanusTokenAuthHandler.cs) (administrateur et collecteur : jetons de configuration ; **bornes : jetons enrôlés en base depuis le Lot 5A**) et six politiques d'autorisation définies dans [`src/Janus.Api/Security/SecurityServiceCollectionExtensions.cs`](src/Janus.Api/Security/SecurityServiceCollectionExtensions.cs) (noms dans [`JanusPolicies.cs`](src/Janus.Api/Security/JanusPolicies.cs)) :

| Acteur / Rôle (`ClaimTypes.Role`) | Identités serveur configurées | Permissions attribuées (`Claim "permission"`) | Capacités effectives |
| :--- | :--- | :--- | :--- |
| **`Terminal`** | Bornes enrôlées dans `Terminals` (code unique sur la plateforme, rattaché à une organisation). En Development : `TERMINAL-DEMO-01`, `TERMINAL-DEMO-02` (organisation `DEMO-TRANSIT`) | `validations:create`, `cards:read` | Soumettre des validations (`POST /api/validations`) et vérifier la présence/statut d'une carte sans voir son solde (`GET /api/simulator/cards`, `GET /api/simulator/cards/{uid}/presence`). **Depuis le Lot 3C, aucun accès aux agrégats financiers** (`GET /api/dashboard/summary` → `403`). **Depuis le Lot 5A, une borne ne voit que les cartes de son organisation** ; jeton révoqué, expiré ou organisation suspendue → `401` avec raison explicite. |
| **`Admin`** | `ADMIN` | `cards:admin`, `cards:read`, `audit:read`, `metrics:scrape`, `demo:read`, `dashboard:read` | Créer, activer ou révoquer des cartes et corriger un solde (`PUT /api/cards/{uid}`, correction protégée par `expectedBalanceMillimes`), recharger une carte par crédit idempotent (`POST /api/cards/{uid}/credits` avec `operationId`), consulter le journal comptable (`GET /api/cards/{uid}/ledger`), gérer les organisations et enrôler ou révoquer les bornes (`/api/organizations`, `/api/organizations/{code}/terminals`, `/api/terminals/{code}/revocation`, Lot 5A), consulter l'inventaire et les soldes (`GET /api/cards`, `GET /api/cards/{uid}`), auditer l'historique administratif (`GET /api/cards/{uid}/audit`), lire `/metrics`. Interdit sur `POST /api/validations` (`403 Forbidden`). |
| **`Scraper`** | `PROMETHEUS-SCRAPER` | `metrics:scrape` | Accéder exclusivement à `GET /metrics` pour la collecte Prometheus (`403 Forbidden` sur toute autre route). |

### 1.3 Parcours fonctionnel d'une validation billettique
1. La borne authentifiée transmet un événement `POST /api/validations` contenant `eventId` (UUID généré par le terminal), `cardUid`, `occurredAt` (optionnel) et `eventType` (`"TRANSPORT_VALIDATION"`).
2. L'API détermine l'identité du terminal (`terminalId`) **exclusivement à partir du jeton Bearer authentifié côté serveur** (jamais depuis le corps JSON) : l'empreinte SHA-256 du jeton est recherchée dans `Terminals` (Lot 5A), puis la borne est refusée si elle est révoquée, si son jeton a expiré ou si son organisation est suspendue. Le principal porte l'organisation de la borne. Cette authentification a lieu **avant** la transaction financière (voir §8.5).
3. L'API normalise `cardUid` (`Trim().ToUpperInvariant()`) et calcule l'empreinte SHA-256 canonique (`PayloadHash`) du triplet `(eventId, cardUid, occurredAt, eventType)`.
4. **Pré-vérification d'idempotence :** si `(terminalId, eventId)` existe déjà dans `Validations` :
   - si `PayloadHash` est identique, l'API renvoie `200 OK` avec `duplicate = true` et la décision initiale, sans toucher au solde ;
   - si `PayloadHash` diffère, l'API renvoie `409 Conflict` (`idempotency_conflict`).
5. **Transaction atomique sous verrou pessimiste :** l'API ouvre une transaction `ReadCommitted`, applique `SET LOCAL lock_timeout` et `SET LOCAL statement_timeout`, puis verrouille la ligne de la carte via `SELECT * FROM "Cards" WHERE "Uid" = @p0 AND "OrganizationId" = @p1 FOR UPDATE` : seule une carte de l'organisation de la borne est visible et verrouillée ; la carte d'une autre organisation est traitée comme inconnue (`UNKNOWN_CARD`, sans débit ni fuite d'existence).
6. L'API évalue successivement : l'existence de la carte (`UNKNOWN_CARD`), son statut (`CARD_REVOKED`), la fenêtre Anti-Passback sur la même borne (`PASSBACK_VIOLATION`), puis la suffisance du solde (`INSUFFICIENT_FUNDS`).
7. Si toutes les conditions sont satisfaites (`ACTIVE_CARD`), le tarif (`Fare:AmountMillimes`, **obligatoire** : l'API refuse de démarrer s'il est absent ou invalide ; `1500` millimes dans `compose.yaml`) est déduit en entier (`int`), une ligne `FareTransaction`, une écriture `FARE_DEBIT` dans `WalletLedgerEntries` (montant négatif, clé d'idempotence `fare:{terminalId}:{eventId}`) et une ligne `ValidationEvent` (`Decision = Accepted`) sont insérées dans la même transaction SQL. En cas de rejet métier, seule la trace `ValidationEvent` (`Decision = Rejected`) est enregistrée avec un débit de `0`.

### 1.4 Distinction entre périmètre actuel et cible future
- **Implémenté aujourd'hui :** validation centralisée en ligne via API REST, persistance transactionnelle PostgreSQL 18, isolation du migrateur `db-migrator`, moindre privilège SQL (`janus_runtime`), audit administratif protégé par triggers SQL, supervision OpenTelemetry/Prometheus/Grafana et interface Angular 19.
- **Non couvert / évolutions futures :** lecture matérielle NFC/RFID (ISO 14443 / MIFARE DESFire), authentification cryptographique mutuelle carte-lecteur par SAM matériel, mode hors-ligne embarqué sur valideur (*Edge-to-Cloud* avec listes blanches/noires locales et synchronisation différée), terminaison TLS/HTTPS de production et puits d'audit externe WORM/SIEM.

---

## 2. Stack technique vérifiée

Toutes les versions ci-dessous sont extraites des fichiers de projet et manifestes du dépôt ([`src/Janus.Api/Janus.Api.csproj`](src/Janus.Api/Janus.Api.csproj), [`tests/Janus.Api.Tests/Janus.Api.Tests.csproj`](tests/Janus.Api.Tests/Janus.Api.Tests.csproj), [`src/Janus.Web/package.json`](src/Janus.Web/package.json), [`compose.yaml`](compose.yaml), [`.github/workflows/ci.yml`](.github/workflows/ci.yml)).

| Composant | Technologie | Version vérifiée | Rôle dans le projet | Emplacement | Statut |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Backend API** | ASP.NET Core Minimal APIs (.NET) | `.NET 10.0` (`net10.0`, image `mcr.microsoft.com/dotnet/aspnet:10.0`) | API REST billettique, authentification, RBAC, rate limiting, résilience transactionnelle | [`src/Janus.Api/`](src/Janus.Api/) | `IMPLÉMENTÉ ET TESTÉ` |
| **ORM & Accès SQL** | Entity Framework Core + Npgsql | `10.0.0` (`Npgsql.EntityFrameworkCore.PostgreSQL` `10.0.0`) | Mapping relationnel (un `IEntityTypeConfiguration` par entité), requêtes `FOR UPDATE`, migrations versionnées | [`src/Janus.Api/Infrastructure/Persistence/`](src/Janus.Api/Infrastructure/Persistence/), [`src/Janus.Api/Migrations/`](src/Janus.Api/Migrations/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Sécurité Crypto PKCS** | `System.Security.Cryptography.Pkcs` | `10.0.13` | Correctif explicite de dépendance transitive (GHSA-846f-f764-76mx) | [`src/Janus.Api/Janus.Api.csproj`](src/Janus.Api/Janus.Api.csproj) | `IMPLÉMENTÉ ET TESTÉ` |
| **Base de données** | PostgreSQL | `18` (`postgres:18` en Compose, `postgres:18-alpine` en job CI SonarCloud) | Persistance relationnelle ACID, verrous de lignes, triggers d'immuabilité d'audit | [`compose.yaml`](compose.yaml), [`scripts/init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh) | `IMPLÉMENTÉ ET TESTÉ` |
| **Migrateur DB** | Conteneur one-shot `db-migrator` | `.NET 10.0` (`Database__MigrateOnly="true"`) | Application isolée des migrations EF Core et provisionnement SQL au démarrage | [`compose.yaml`](compose.yaml), [`DatabaseMigrationRunner.cs`](src/Janus.Api/Infrastructure/Persistence/DatabaseMigrationRunner.cs) | `IMPLÉMENTÉ ET TESTÉ` |
| **Frontend SPA** | Angular + TypeScript + RxJS | Angular `^22.3.0` (`@angular/cli` et `@angular/build` `^22.3.0`, builders esbuild/vite, Karma conservé), TypeScript `~6.0.3`, RxJS `~7.8.0` | Interface de supervision, gestion des cartes, audit et simulateur de bornes | [`src/Janus.Web/`](src/Janus.Web/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Serveur Web & Proxy** | Nginx Alpine (non-root) | `nginx:1.27-alpine` (build `node:22-alpine`) | Serveur d'actifs statiques Angular, reverse proxy `/api/` et `/health`, en-têtes HTTP de sécurité | [`src/Janus.Web/Dockerfile`](src/Janus.Web/Dockerfile), [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf) | `IMPLÉMENTÉ ET TESTÉ` |
| **Instrumentation** | OpenTelemetry .NET | `1.20.0` (Exporter Prometheus `1.20.0-beta.1`) | Compteurs et histogrammes métier/sécurité exposés sur `/metrics` | [`src/Janus.Api/Observability/JanusMetrics.cs`](src/Janus.Api/Observability/JanusMetrics.cs) | `IMPLÉMENTÉ ET TESTÉ` |
| **Collecte Métriques** | Prometheus | `prom/prometheus:v2.54.1` | Scraping authentifié toutes les `2s` sur `api:8080/metrics` via Docker secret | [`monitoring/prometheus/prometheus.yml`](monitoring/prometheus/prometheus.yml) | `IMPLÉMENTÉ ET TESTÉ` |
| **Visualisation** | Grafana | `grafana/grafana:11.2.0` | Tableau de bord provisionné `janus-overview.json` | [`monitoring/grafana/`](monitoring/grafana/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Tests Backend** | xUnit + `Mvc.Testing` + Coverlet | `xunit` `2.9.3`, `Microsoft.AspNetCore.Mvc.Testing` `10.0.13`, `coverlet.collector` `6.0.4` | 248 tests d'intégration, de concurrence et de sécurité PostgreSQL + 483 tests unitaires du domaine (`tests/Janus.Domain.Tests`) + 93 tests de la borne (`tests/Janus.Edge.Tests`) | [`tests/Janus.Api.Tests/`](tests/Janus.Api.Tests/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Tests Frontend** | Karma + Jasmine + Puppeteer | `karma` `~6.4.0`, `jasmine-core` `~5.6.0`, `puppeteer` `^25.14.0` | 125 tests unitaires de composants, services, pipes et intercepteurs Angular | [`src/Janus.Web/src/`](src/Janus.Web/src/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Tests E2E & Démo** | Python 3 (`unittest`, `urllib`) | Python `3.12` en CI (`3.10+` en local) | 50 tests d'intégration HTTP, scénario E2E en 7 étapes, vérificateur Prometheus | [`tests/test_api.py`](tests/test_api.py), [`simulator/`](simulator/) | `IMPLÉMENTÉ ET TESTÉ` |
| **Pipeline CI / SAST** | GitHub Actions, SonarCloud, Trivy | `trivy-action` `v0.36.0`, `dotnet-sonarscanner`, Java `21` (`temurin`) | Build (0 warning, `TreatWarningsAsErrors`), tests unitaires du domaine, tests d'intégration, couverture OpenCover/LCOV, Quality Gate SonarCloud et scan d'images Trivy | [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | `IMPLÉMENTÉ ET TESTÉ` *(CI verte sur `main`)* |

---

## 3. Architecture technique

### 3.1 Architecture conteneurisée actuelle (Docker Compose)
La plateforme s'articule autour de **6 services** répartis sur **2 réseaux Docker bridge isolés** (`frontend_net` en `172.28.0.0/24` et `backend_net`) définis dans [`compose.yaml`](compose.yaml) :

```mermaid
flowchart TB
    subgraph Host["Machine Hôte (Interfaces exposées)"]
        Browser["Navigateur / Client HTTP\n:4280 (0.0.0.0)"]
        LocalBurst["Accès local de diagnostic/test\n127.0.0.1:5080 (API)\n127.0.0.1:5433 (PostgreSQL)\n127.0.0.1:9090 (Prometheus)\n127.0.0.1:3000 (Grafana)"]
    end

    subgraph FrontendNet["Réseau Docker : frontend_net (172.28.0.0/24)"]
        Web["web (janus-web)\nNginx 1.27 Alpine non-root\nIP statique : 172.28.0.10:8080"]
        Prom["prometheus (janus-prometheus)\nPrometheus v2.54.1 (:9090)\nSecret : /run/secrets/metrics_token"]
        Graf["grafana (janus-grafana)\nGrafana 11.2.0 (:3000)"]
    end

    subgraph DualHomed["Passerelle Applicative (frontend_net + backend_net)"]
        Api["api\nASP.NET Core 10 Minimal APIs (:8080)\ninit: true | Database__SkipMigration=true\nCompte SQL : janus_runtime uniquement"]
    end

    subgraph BackendNet["Réseau Docker : backend_net (isolé du frontend)"]
        Migrator["db-migrator (one-shot, restart: no)\ninit: true | Database__MigrateOnly=true\nCompte SQL : janus_app (MigrationDb)"]
        Db[("db (postgres:18)\nPort interne : 5432\nVolume : janus_postgres_data\nInit : 01-init-postgres-least-privilege.sh")]
    end

    Browser -->|HTTP :4280| Web
    Web -->|Proxy /api/* et /health\nX-Forwarded-For = $remote_addr| Api
    Prom -->|GET /metrics toutes les 2s\nBearer metrics_token| Api
    Graf -->|Requêtes PromQL| Prom
    Migrator -->|1. MigrateAsync + EnsureProvisionedAsync\nPuis arrêt ExitCode 0| Db
    Api -.->|depends_on: db-migrator\nservice_completed_successfully| Migrator
    Api -->|2. Requêtes DML (SELECT FOR UPDATE / INSERT / UPDATE)\nvia janus_runtime| Db
    LocalBurst -.->|Boucle locale 127.0.0.1| Api
    LocalBurst -.->|Boucle locale 127.0.0.1| Db
```

### 3.2 Topologie des services, ports et limites de ressources
Source de vérité : [`compose.yaml`](compose.yaml).

| Service Compose | Conteneur / Image | Réseau(x) Docker | Port Hôte $\rightarrow$ Conteneur | Processus `init` | Limites CPU / RAM (`deploy.resources.limits`) | Rôle opérationnel |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- |
| **`db`** | `postgres:18` | `backend_net` | `127.0.0.1:5433->5432` | Non (entrypoint Postgres) | `1.5` CPU / `512M` | SGBD relationnel PostgreSQL 18 et script `/docker-entrypoint-initdb.d/01-init-postgres-least-privilege.sh`. |
| **`db-migrator`** | Build `./src/Janus.Api` | `backend_net` | *Aucun port exposé* | `init: true` | `1.0` CPU / `256M` | Conteneur ponctuel (`restart: "no"`) exécutant les migrations EF Core et le provisionnement des privilèges SQL avec `janus_app`, puis s'arrêtant avec le code `0`. |
| **`api`** | Build `./src/Janus.Api` | `frontend_net`, `backend_net` | `127.0.0.1:5080->8080` | `init: true` | `1.5` CPU / `512M` | API Kestrel ASP.NET Core 10 démarrant uniquement après le succès de `db-migrator`, connectée sous `janus_runtime` (`Database__SkipMigration=true`). |
| **`web`** | Build `./src/Janus.Web` (`janus-web`) | `frontend_net` (`172.28.0.10`) | `0.0.0.0:4280->8080` | Non | `0.5` CPU / `128M` | Serveur Nginx 1.27 Alpine non-root (`USER nginx`) servant la SPA Angular 19 et relayant `/api/` et `/health` vers `http://api:8080`. |
| **`prometheus`** | `prom/prometheus:v2.54.1` (`janus-prometheus`) | `frontend_net` | `127.0.0.1:9090->9090` | Non | `1.0` CPU / `512M` | Collecte de `http://api:8080/metrics` toutes les `2s` avec `bearer_token_file: /run/secrets/metrics_token`. |
| **`grafana`** | `grafana/grafana:11.2.0` (`janus-grafana`) | `frontend_net` | `127.0.0.1:3000->3000` | Non | `0.75` CPU / `256M` | Interface de visualisation connectée à Prometheus avec accès anonyme désactivé par défaut (`GF_AUTH_ANONYMOUS_ENABLED=false`). |

### 3.3 Architecture logicielle du backend (Lot 4)

Le backend est un **monolithe modulaire** en couches, découpé en tranches verticales par fonctionnalité :

```mermaid
flowchart LR
    Api["Janus.Api\nFeatures/* (endpoints)\nInfrastructure/* (EF Core, PostgreSQL)\nSecurity, Observability"] --> Domain["Janus.Domain\nEntités + règles métier pures\n(aucune dépendance d'infrastructure)"]
    UnitTests["Janus.Domain.Tests\n483 tests unitaires"] --> Domain
    IntegrationTests["Janus.Api.Tests\n248 tests d'intégration"] --> Api
```

- **Multi-organisation (Lot 5A)** : `Organization`, `Terminal` (jeton opaque `jt_…`, seule l'empreinte SHA-256 est stockée), règle d'accès `TerminalAccessPolicy` (révocation, expiration, suspension), rattachement des cartes `CardOrganizationPolicy`. Chaque ligne métier porte son `OrganizationId` ; la cohérence carte ↔ mouvement est garantie par des clés étrangères composites. La Row-Level Security viendra au Lot 5B.
- **Règles métier pures** (`Janus.Domain`) : décision de validation (`ValidationPolicy`), règles de crédit (`CreditPolicy`), invariants de solde (`TransitCard.Debit` / `Credit`), formats contractuels d'idempotence (`ValidationPayloadFingerprint`, `LedgerIdempotencyKeys`, valeur de référence figée par test).
- **Écritures financières unifiées** : `FinancialTransactionRunner` porte une seule implémentation de la résilience (scope DI par tentative, `READ COMMITTED` + `lock_timeout` / `statement_timeout`, nouvelle tentative uniquement sur `40001`/`40P01`, `503` sans nouvelle tentative sur `55P03`/`57014`, réconciliation par clé d'idempotence après un commit ambigu) pour la validation, la mise à jour et le crédit de carte.
- **Droits PostgreSQL par règle** : toute table métier est *append-only* pour `janus_runtime` (`SELECT, INSERT`), seule `Cards` reçoit `UPDATE`, l'historique EF est inaccessible ; une nouvelle table n'exige plus de modifier les scripts de privilèges.

### 3.4 Cheminement d'une requête et séparation de l'architecture cible
1. **Depuis le navigateur (`:4280`) :** Nginx sert les bundles Angular compilés. Lorsqu'un appel `/api/...` est émis, l'intercepteur Angular ([`auth.interceptor.ts`](src/Janus.Web/src/app/core/interceptors/auth.interceptor.ts)) injecte l'en-tête `Authorization: Bearer <token>` correspondant au rôle actif sélectionné dans [`SessionService`](src/Janus.Web/src/app/core/services/session.service.ts).
2. **Traversée du reverse proxy Nginx :** [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf) écrase `X-Forwarded-For` avec `$remote_addr` et transmet la requête à `http://api:8080`. Note : `/metrics` n'est **pas** routé par Nginx, empêchant tout accès externe via le port `4280`.
3. **Pipeline de middlewares ASP.NET Core ([`Program.cs`](src/Janus.Api/Program.cs)) :** la requête traverse successivement `UseExceptionHandler` $\rightarrow$ `UseRouting` $\rightarrow$ `UseForwardedHeaders` (uniquement si l'IP source figure dans `ReverseProxy:TrustedProxies`, par défaut `172.28.0.10`) $\rightarrow$ `UseAuthentication` (`JanusTokenAuthHandler`) $\rightarrow$ `UseRateLimiter` $\rightarrow$ `UseAuthorization` (`JanusAuthorizationMiddlewareResultHandler`) $\rightarrow$ Endpoint Minimal API.
4. **Architecture actuelle vs Edge-to-Cloud envisagée :** dans l'état actuel du dépôt, chaque validation effectue un appel HTTP synchrone vers l'API centrale. L'architecture *Edge-to-Cloud* (cache local sur valideur embarqué, validation hors-ligne et synchronisation différée par lots) constitue une cible d'évolution future et n'est pas implémentée dans le code actuel.

---

## 4. Arborescence complète du dépôt

L'arborescence ci-dessous reflète les fichiers suivis dans Git (`git ls-files`), à l'exclusion des répertoires de build générés (`bin/`, `obj/`, `node_modules/`, `dist/`, `coverage/`) et des fichiers locaux ignorés (`.env`, `GEMINI.md`) :

```text
janus-rfid-platform/
├── .dockerignore                                     # Exclusions Docker racine (bin/, obj/, node_modules/, .git/, .env, coverage/)
├── .env.example                                      # Modèle des variables d'environnement de développement local (sans secrets réels)
├── .gitignore                                        # Exclusions Git (.env, GEMINI.md, bin/, obj/, dist/, coverage/, .sonarqube/)
├── Directory.Build.props                             # Paramètres .NET communs (net10.0, Nullable, TreatWarningsAsErrors)
├── JanusRfid.slnx                                    # Fichier de solution .NET 10 (format XML .slnx)
├── README.md                                         # Documentation officielle de référence du projet
├── compose.yaml                                      # Orchestration des 6 services Docker, 2 réseaux, secrets et volumes
├── .github/
│   └── workflows/
│       └── ci.yml                                    # Pipeline DevSecOps GitHub Actions (5 jobs : Build, Frontend, E2E, Trivy, SonarCloud)
├── monitoring/
│   ├── grafana/
│   │   ├── dashboards/
│   │   │   └── janus-overview.json                   # Tableau de bord Grafana préconfiguré (validations, latences, débits)
│   │   └── provisioning/
│   │       ├── dashboards/dashboards.yml             # Provisionnement automatique du dossier de dashboards
│   │       └── datasources/datasource.yml            # Connexion automatique à http://prometheus:9090
│   └── prometheus/
│       ├── metrics_token.example                     # Exemple de fichier jeton pour le scraping Prometheus
│       └── prometheus.yml                            # Configuration Prometheus (scrape_interval: 2s sur api:8080/metrics)
├── scripts/
│   └── init-postgres-least-privilege.sh              # Script Bash/SQL idempotent d'initialisation des rôles janus_app et janus_runtime
├── simulator/
│   ├── demo_scenario.py                              # Scénario E2E automatisé en 7 étapes (création, débit, rejeu, anti-passback, audit)
│   └── janus_simulator.py                            # Simulateur CLI de passages RFID (modes : normal, replay, conflict, revoked, unknown, bad-token)
├── src/
│   ├── Janus.Domain/                                 # Couche Domaine (Lot 4) : entités et règles métier pures, sans dépendance d'infrastructure
│   │   ├── Cards/                                    # TransitCard (Debit/Credit avec invariants), CardStatus, CardAuditLog
│   │   ├── Validations/                              # ValidationEvent, ValidationPolicy (décision), ValidationPayloadFingerprint (idempotence)
│   │   ├── Wallet/                                   # WalletLedgerEntry, FareTransaction, CreditPolicy, LedgerIdempotencyKeys
│   │   ├── Organizations/                            # Organization, OrganizationCodes, OrganizationDefaults (DEMO-TRANSIT, Id 1 figé) — Lot 5A
│   │   ├── Terminals/                                # Terminal, TerminalToken (jt_ + SHA-256), TerminalAccessPolicy, TerminalAuditLog — Lot 5A
│   │   ├── Offline/                                  # Disposition de la carte et politique du compteur de transactions (lots 6.0a-6.0c ; règle porte-monnaie retirée au lot 7.0b)
│   │   ├── Subscriptions/                            # Modèle sans porte-monnaie (lot 7.0a, ADR-010) : journée de service, fériés, profils, abonnements, durée vendue, règle en 6 étapes (branchée sur la borne au lot 7.0b)
│   │   ├── Network/                                  # Référentiel du réseau (lot 7.1a) : codes de ligne et de section, versions datées, section par défaut, journal des jours fériés
│   │   ├── Catalog/                                  # Catalogue (lot 7.1b) : profils et fin de profil, produits et périmètre, grilles de prix
│   │   ├── Holders/                                  # Porteurs et justificatifs (lot 7.1c) : identité minimale, référence de justificatif, durée justifiée, codes motifs fermés
│   │   ├── Sales/                                    # Vente au guichet (lot 7.2a) : journal signé et chaîné (format figé), continuité, règles de vente, inspection, lien carte-porteur
│   │   ├── EdgeSync/                                 # Passages remontés par les bornes : forme, contrôles a posteriori, empreinte de décision, codes figés (lot 6A.1) ; règlement sur le compte miroir, EdgeSettlementPlanner (lot 6A.2)
│   │   └── JanusSchemaLimits.cs                      # Bornes métier partagées avec le schéma
│   ├── Janus.Api/                                    # Backend ASP.NET Core 10 Minimal APIs (monolithe modulaire)
│   │   ├── Dockerfile                                # Build multi-stage (contexte = racine du dépôt) -> ASP.NET Runtime non-root (USER $APP_UID)
│   │   ├── Program.cs                                # Racine de composition (~40 lignes) : services, pipeline, migrations, routes
│   │   ├── Features/                                 # Une tranche verticale par fonctionnalité (endpoints + contrats)
│   │   │   ├── Cards/                                # Inventaire, détail, audit, PUT /api/cards/{uid}
│   │   │   ├── Wallet/                               # POST /api/cards/{uid}/credits, GET /api/cards/{uid}/ledger
│   │   │   ├── Validations/                          # POST /api/validations
│   │   │   ├── EdgeSync/                             # POST /api/terminals/me/validation-batches, SAM central, limiteur par événement (lot 6A.1) ; règlement, tâche périodique, GET /api/edge-anomalies (lot 6A.2)
│   │   │   ├── Organizations/, Terminals/            # Organisations, enrôlement et révocation des bornes (Lot 5A)
│   │   │   ├── Network/                              # Lignes, sections et jours fériés d'une organisation (lot 7.1a), administrateur seul
│   │   │   ├── Catalog/                              # Profils, produits et grilles de prix d'une organisation (lot 7.1b), administrateur seul
│   │   │   ├── Holders/                              # Porteurs et justificatifs d'une organisation (lot 7.1c) : recherche, rectification, retrait, effacement, administrateur seul
│   │   │   ├── Sales/                                # Lots de ventes du guichet, catalogue du guichet, journal des ventes, recette et liens carte-porteur (lot 7.2a)
│   │   │   ├── Simulator/, Dashboard/, Health/       # Lecture minimale terminaux, synthèse admin, sondes
│   │   │   └── EndpointRouteBuilderExtensions.cs     # MapJanusEndpoints()
│   │   ├── Infrastructure/
│   │   │   ├── Persistence/                          # JanusDbContext + IEntityTypeConfiguration, FinancialTransactionRunner, DatabaseMigrationRunner
│   │   │   └── ErrorHandling/                        # Gestionnaire global d'exceptions (JSON + traceId, JANUS-SEC-009)
│   │   ├── Configuration/                            # StartupConfigurationValidator (fail-fast), ConfigurationReader
│   │   ├── Observability/                            # JanusMetrics (OpenTelemetry) et exposition /metrics
│   │   ├── Migrations/                               # 14 migrations EF Core séquentielles + JanusDbContextModelSnapshot.cs
│   │   └── Security/                                 # Auth Bearer, politiques (JanusPolicies), rate limiting, provisionnement PostgreSQL
│   ├── Janus.CardSecurity/                           # Sécurité carte partagée borne / plateforme (lot 6A.1) : AES-CMAC, diversification AN10922, sceau de transaction, clés de simulation
│   ├── Janus.Edge.Core/                              # Borne (lots 6.0b-6.0c, ADR-009) : ports matériels, traitement d'un passage, dernier compteur connu, carte DESFire virtuelle et SAM logiciel
│   └── Janus.Web/                                    # Frontend Single Page Application Angular 22
│       ├── .dockerignore                             # Exclusions Docker frontend
│       ├── Dockerfile                                # Build multi-stage Node 22 Alpine (npm ci --ignore-scripts) -> Nginx 1.27 Alpine (USER nginx)
│       ├── angular.json                              # Configuration du build et des budgets Angular
│       ├── karma.conf.js                             # Configuration Karma (ChromeHeadless, couverture LCOV + HTML)
│       ├── nginx.conf                                # Serveur port 8080, en-têtes CSP/XFO/nosniff, proxy /api/ et /health
│       ├── package.json                              # Dépendances Angular 22.3 et overrides de sécurité npm
│       └── src/app/
│           ├── core/                                 # Intercepteurs (auth, error), modèles TypeScript et services (api, session, notification, validation-session)
│           ├── features/                             # Pages métier : dashboard/, simulator/, cards/, audit/
│           └── shared/                               # Composants réutilisables (header, sidebar, badge, toast) et pipe millimes.pipe.ts
└── tests/
    ├── test_api.py                                   # 50 tests d'intégration API boîte noire en Python (concurrence, RBAC, pagination, en-têtes) ; une carte propre par test qui valide, donc relançable sans attendre la fenêtre anti-passback
    ├── verify_metrics.py                             # Vérificateur de collecte et de cardinalité des métriques dans Prometheus
    ├── Janus.Domain.Tests/                           # 483 tests unitaires du domaine (sans base de données, ~0,2 s)
    ├── Janus.Edge.Conformance/                       # Kit de conformité de la borne (lot 6.0c) : cas K01-K14 contre un banc abstrait, rejouables sur le matériel (lot 6E)
    ├── Janus.Edge.Tests/                             # 93 tests de la borne : vecteurs RFC 4493 et AN10922, sceaux v2 de l'ADR-010, carte et SAM simulés, passages, kit de conformité sur le banc simulé
    └── Janus.Api.Tests/                              # Projet de tests xUnit .NET 10 (248 tests d'intégration sur PostgreSQL réel)
        ├── AntiPassbackTests.cs                      # Tests de la fenêtre Anti-Passback avec horloge simulée déterministe
        ├── FinancialConcurrencyTests.cs              # Tests de concurrence financière, réconciliation post-COMMIT (Test09), course 23505 (Test10) et lock_timeout (Test11)
        ├── JanusApiFactory.cs                        # WebApplicationFactory<Program> connectée à PostgreSQL avec séparation janus_app / janus_runtime
        ├── PaginationTests.cs                        # Tests de pagination et de filtrage sur /api/cards et /api/cards/{uid}/audit
        ├── PostgresSecurityTests.cs                  # 16 tests de sécurité PostgreSQL (moindre privilège, triggers, verrou du provisionnement, mode Production, MigrateOnly)
        ├── SecurityHardeningTests.cs                 # Tests RBAC, rate limiting, ForwardedHeaders, exception handler et santé
        └── SimulatedTimeProvider.cs                  # Implémentation déterministe de TimeProvider pour les tests temporels
```

---

## 5. Catalogue exhaustif des fonctionnalités

| # | Domaine / Fonctionnalité | Description technique | Fichiers d'implémentation | Tests associés | Statut |
| :---: | :--- | :--- | :--- | :--- | :--- |
| **1** | **Authentification Bearer à temps constant** | Vérification des jetons `Authorization: Bearer <token>` via `CryptographicOperations.FixedTimeEquals` ; rejet normalisé des en-têtes vides, malformés ou non-Bearer. | [`JanusTokenAuthHandler.cs`](src/Janus.Api/Security/JanusTokenAuthHandler.cs) | [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs), `test_api.py` (`test_30`, `test_bad_token`) | `IMPLÉMENTÉ ET TESTÉ` |
| **2** | **Contrôle d'accès RBAC par politiques** | 6 politiques serveur (`TerminalOnly`, `AdminOnly`, `CardsRead`, `DashboardRead`, `AuditRead`, `MetricsScrape`) combinant rôles et claims `permission`. | [`JanusPolicies.cs`](src/Janus.Api/Security/JanusPolicies.cs), [`SecurityServiceCollectionExtensions.cs`](src/Janus.Api/Security/SecurityServiceCollectionExtensions.cs), [`JanusAuthorizationMiddlewareResultHandler.cs`](src/Janus.Api/Security/JanusAuthorizationMiddlewareResultHandler.cs) | [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs), `test_api.py` (`test_10`, `test_24` à `test_29`) | `IMPLÉMENTÉ ET TESTÉ` |
| **3** | **Gestion administrative des cartes (Upsert)** | Création, dotation en millimes, changement de statut (`Active` / `Revoked`) et mise à jour de libellé sous verrou `SELECT ... FOR UPDATE`. | [`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs) (`PUT /api/cards/{uid}`), [`Janus.Domain/Cards`](src/Janus.Domain/Cards/) | `test_api.py` (`test_13` à `test_18`), [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) (`Test10`) | `IMPLÉMENTÉ ET TESTÉ` |
| **4** | **Inventaire paginé et filtré des cartes** | Recherche insensible à la casse par UID/libellé (`q`), filtre par statut (`Active`, `Revoked`, `ALL`) et pagination bornée (`page`, `pageSize` $\le 100$). | [`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs) (`GET /api/cards`) | [`PaginationTests.cs`](tests/Janus.Api.Tests/PaginationTests.cs) | `IMPLÉMENTÉ ET TESTÉ` |
| **5** | **Validation billettique et débit atomique** | Débit en millimes entiers sous verrou pessimiste SQL (`SELECT ... FOR UPDATE`), contrôle du statut de la carte et de la contrainte `BalanceMillimes >= 0`. | [`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs) (`POST /api/validations`), [`ValidationPolicy.cs`](src/Janus.Domain/Validations/ValidationPolicy.cs) | [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs), `test_api.py` (`test_1` à `test_9`) | `IMPLÉMENTÉ ET TESTÉ` |
| **6** | **Registre financier (`FareTransactions`)** | Enregistrement systématique de chaque débit accepté avec `CardId`, `CardUid`, `TerminalId`, `EventId`, `AmountMillimes` et `BalanceAfterMillimes`. | [`FareTransaction.cs`](src/Janus.Domain/Wallet/FareTransaction.cs), [`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs) | `test_api.py` (`test_1`, `test_12`), `demo_scenario.py` | `IMPLÉMENTÉ ET TESTÉ` |
| **6b** | **Journal comptable unifié (`WalletLedgerEntries`, Lot 3B)** | Tout mouvement de solde est inscrit dans un journal *append-only* (triggers `BEFORE UPDATE/DELETE/TRUNCATE`, runtime limité à `SELECT, INSERT`) : `OPENING_BALANCE`, `FARE_DEBIT`, `ADMIN_CREDIT`, `ADMIN_ADJUSTMENT`. Invariant vérifié par les tests : `SUM(AmountMillimes) == Cards.BalanceMillimes`. Les soldes existants sont repris en écritures d'ouverture lors de la migration. | [`WalletLedgerEntry.cs`](src/Janus.Domain/Wallet/WalletLedgerEntry.cs), [`WalletEndpoints.cs`](src/Janus.Api/Features/Wallet/WalletEndpoints.cs), migration `AddWalletLedger` | [`WalletLedgerTests.cs`](tests/Janus.Api.Tests/WalletLedgerTests.cs) (`LED01` à `LED15`) | `IMPLÉMENTÉ ET TESTÉ` |
| **6c** | **Crédit idempotent et garde de concurrence optimiste (Lot 3B)** | `POST /api/cards/{uid}/credits` applique un delta sous verrou (`operationId` client, rejeu `200 duplicate`, payload différent `409`, carte révoquée `409 card_revoked`, plafond `Wallet:MaxCreditMillimes`). Depuis le Lot 3D, toute correction absolue du solde d'une carte existante via `PUT /api/cards/{uid}` **exige** `expectedBalanceMillimes` (`428 expected_balance_required` sinon, `409 stale_balance` si le solde a changé) ; `balanceMillimes` est facultatif pour une simple mise à jour de libellé/statut. L'interface Angular ne réécrit plus jamais le solde : la recharge passe par `POST /credits` avec un `operationId` réutilisé lors d'un nouvel essai. | [`WalletEndpoints.cs`](src/Janus.Api/Features/Wallet/WalletEndpoints.cs), [`CreditPolicy.cs`](src/Janus.Domain/Wallet/CreditPolicy.cs), [`cards.component.ts`](src/Janus.Web/src/app/features/cards/cards.component.ts) | [`WalletLedgerTests.cs`](tests/Janus.Api.Tests/WalletLedgerTests.cs), `cards.component.spec.ts` | `IMPLÉMENTÉ ET TESTÉ` |
| **6d** | **Organisations et bornes enrôlées (Lot 5A)** | Organisations clientes ; bornes enrôlées par l'administrateur avec un jeton opaque `jt_…` renvoyé une seule fois (`Cache-Control: no-store`), stocké uniquement par empreinte SHA-256, expirant (`Terminals:TokenLifetimeDays`, 365 j par défaut) et révocable de façon définitive (sans cache : effet dès le COMMIT). Organisation suspendue → toutes ses bornes refusées. Audit *append-only* `TerminalAuditLogs`. | [`TerminalEndpoints.cs`](src/Janus.Api/Features/Terminals/TerminalEndpoints.cs), [`OrganizationEndpoints.cs`](src/Janus.Api/Features/Organizations/OrganizationEndpoints.cs), [`JanusTokenAuthHandler.cs`](src/Janus.Api/Security/JanusTokenAuthHandler.cs), [`Janus.Domain/Terminals`](src/Janus.Domain/Terminals/) | [`OrganizationsAndTerminalsTests.cs`](tests/Janus.Api.Tests/OrganizationsAndTerminalsTests.cs) (`TRM01` à `TRM12`, `AUD01`, `AUD02`, `CON01`) | `IMPLÉMENTÉ ET TESTÉ` |
| **6e** | **Isolation des données par organisation (Lot 5A)** | `OrganizationId` sur toutes les tables métier ; une borne ne voit et ne débite que les cartes de son organisation ; une carte ne change jamais d'organisation (droits par colonne + trigger) ; `organizationCode` obligatoire à la création d'une carte hors Development ; clés étrangères composites `(CardId, OrganizationId)` sur les mouvements financiers. | [`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs), [`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs), [`CardOrganizationPolicy.cs`](src/Janus.Domain/Cards/CardOrganizationPolicy.cs), migration `AddOrganizationsAndTerminals` | [`OrganizationsAndTerminalsTests.cs`](tests/Janus.Api.Tests/OrganizationsAndTerminalsTests.cs) (`ISO01` à `ISO04`, `CRD01` à `CRD04`, `PRV01` à `PRV03`, `MIG01` à `MIG03`) | `IMPLÉMENTÉ ET TESTÉ` *(RLS PostgreSQL : Lot 5B)* |
| **7** | **Idempotence et détection de conflit (`409`)** | Calcul du hash SHA-256 canonique du payload ; renvoi de la décision initiale (`duplicate=true`) en cas de rejeu exact, ou `409 Conflict` si le payload diffère. | [`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs), [`ValidationPayloadFingerprint.cs`](src/Janus.Domain/Validations/ValidationPayloadFingerprint.cs), index unique `IX_Validations_TerminalId_EventId` | [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) (`Test05` à `Test08`), `test_api.py` (`test_5` à `test_7`, `test_11`) | `IMPLÉMENTÉ ET TESTÉ` |
| **8** | **Règle Anti-Passback multi-terminaux** | Rejet `PASSBACK_VIOLATION` sans débit si la même carte a déjà été acceptée sur la **même borne** durant la fenêtre glissante (`AntiPassback:WindowSeconds`, 30s par défaut), évaluée sur l'horloge serveur `ReceivedAt`. | [`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs), [`ValidationPolicy.cs`](src/Janus.Domain/Validations/ValidationPolicy.cs), migration `20261016151210` | [`AntiPassbackTests.cs`](tests/Janus.Api.Tests/AntiPassbackTests.cs), `test_api.py` (`test_20` à `test_23`) | `IMPLÉMENTÉ ET TESTÉ` |
| **9** | **Timeouts SQL et gestion de la concurrence** | Application de `SET LOCAL lock_timeout` (`5000ms`) et `SET LOCAL statement_timeout` (`10000ms`) par transaction ; reprise bornée sur `40001`/`40P01` et réponse `503 Service Unavailable` sans retry sur `55P03`/`57014`. | [`FinancialTransactionRunner.cs`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs), [`PostgresTransactions.cs`](src/Janus.Api/Infrastructure/Persistence/PostgresTransactions.cs) | [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) (`Test11`) | `IMPLÉMENTÉ ET TESTÉ` |
| **10** | **Réconciliation des commits ambigus** | En cas d'exception pendant/après `CommitAsync()`, ouverture d'un **nouveau scope DI** (`CreateAsyncScope()`) pour vérifier si `(TerminalId, EventId)` a été engagé et restituer la réponse sans double débit. | [`FinancialTransactionRunner.cs`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs), [`JanusTransactionCommitHook.cs`](src/Janus.Api/Infrastructure/Persistence/JanusTransactionCommitHook.cs) | [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) (`Test09`) | `IMPLÉMENTÉ — VALIDATION PARTIELLE` *(testé par injection post-COMMIT ; non testé par coupure TCP noyau)* |
| **11** | **Journal d'audit administratif protégé** | Enregistrement de chaque création, modification ou recharge dans `CardAuditLogs` (`ADMIN_CARD_CREATED`, `ADMIN_CARD_UPDATED`, `ADMIN_CARD_CREDITED`) avec acteur serveur ; protection par droits SQL (`SELECT, INSERT` uniquement pour `janus_runtime`) et triggers `BEFORE UPDATE/DELETE/TRUNCATE`. | [`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs), [`WalletEndpoints.cs`](src/Janus.Api/Features/Wallet/WalletEndpoints.cs), [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), migration `20261019215017` | [`PostgresSecurityTests.cs`](tests/Janus.Api.Tests/PostgresSecurityTests.cs), `test_api.py` (`test_13` à `test_19`, `test_27`) | `IMPLÉMENTÉ ET TESTÉ` *(contournable par superutilisateur DB)* |
| **12** | **Limitation de débit (*Rate Limiting*) et `ForwardedHeaders`** | Limiteurs par partition d'identité authentifiée (`ValidationsPolicy`, `AdminPolicy`, `CardsReadPolicy`) et par IP anonyme (`GlobalLimiter`), avec validation stricte du proxy `TrustedProxies`. | [`JanusPolicies.cs`](src/Janus.Api/Security/JanusPolicies.cs) (`JanusRateLimitPolicies`), [`SecurityServiceCollectionExtensions.cs`](src/Janus.Api/Security/SecurityServiceCollectionExtensions.cs) | [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs), `SecurityHardeningTests.cs` (`SEC07`, `REV03`, `FIN01`) | `IMPLÉMENTÉ ET TESTÉ` |
| **13** | **Sondes de santé et de readiness** | `/health` et `/health/live` (vivacité du processus) et `/health/ready` (vérification `db.Database.CanConnectAsync()` avec timeout de 2s, renvoyant `200` ou `503`). | [`HealthEndpoints.cs`](src/Janus.Api/Features/Health/HealthEndpoints.cs) | [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs), `test_api.py` (`test_health*`) | `IMPLÉMENTÉ ET TESTÉ` |
| **14** | **Observabilité OpenTelemetry, Prometheus & Grafana** | 6 instruments OpenTelemetry à cardinalité bornée exposés sur `/metrics`, collectés toutes les `2s` par Prometheus via secret Docker et affichés dans Grafana. | [`JanusMetrics.cs`](src/Janus.Api/Observability/JanusMetrics.cs), [`prometheus.yml`](monitoring/prometheus/prometheus.yml), [`janus-overview.json`](monitoring/grafana/dashboards/janus-overview.json) | [`verify_metrics.py`](tests/verify_metrics.py), `test_api.py` (`test_26`, `test_28`, `test_30`) | `IMPLÉMENTÉ ET TESTÉ` |
| **15** | **Isolation du migrateur (`db-migrator`) et moindre privilège SQL** | Conteneur one-shot `db-migrator` détenant seul `ConnectionStrings__MigrationDb` (`janus_app`) ; conteneur `api` exécuté avec `Database__SkipMigration=true` et uniquement `janus_runtime`. | [`compose.yaml`](compose.yaml), [`DatabaseMigrationRunner.cs`](src/Janus.Api/Infrastructure/Persistence/DatabaseMigrationRunner.cs), [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), [`init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh) | [`PostgresSecurityTests.cs`](tests/Janus.Api.Tests/PostgresSecurityTests.cs) (`SEC_LOT2B*`, `SEC_LOT2C_13` à `15`) | `IMPLÉMENTÉ ET TESTÉ` |
| **16** | **Durcissement Nginx et conteneurs** | Images non-root (`USER $APP_UID`, `USER nginx`), `init: true`, limites CPU/RAM, `server_tokens off`, en-têtes CSP, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `Permissions-Policy` ; journal d'accès `janus_access` sans UID de carte, chaîne de requête ni `Referer` (§16, risque 14). | [`compose.yaml`](compose.yaml), [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf), Dockerfiles | `test_api.py` (`test_31`, `test_43`), [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs) | `IMPLÉMENTÉ ET TESTÉ` |
| **17** | **Application Web Angular 22 & Simulateur UI** | SPA avec sélection de rôle (`Terminal 1`, `Terminal 2`, `Admin`), tableau de bord temps réel, simulateur de passage RFID, gestion paginée des cartes et visionneuse d'audit. | [`src/Janus.Web/src/app/`](src/Janus.Web/src/app/) | 125 tests unitaires Karma (`*.spec.ts`) | `IMPLÉMENTÉ ET TESTÉ` *(lecteur RFID simulé)* |
| **18** | **Couplage matériel lecteur NFC / puce DESFire & Mode Hors-Ligne** | Lecture radio ISO 14443, authentification cryptographique matérielle SAM/AES et validation déconnectée (*Edge-to-Cloud*). | — | — | `SIMULÉ` (UID logiciel) / `PLANIFIÉ` (architecture cible) |
| **19** | **Référentiel du réseau et jours fériés (lot 7.1a)** | Lignes et sections d'une organisation en versions datées (prise d'effet au plus tôt le lendemain, version de base contre les publications concurrentes, première section = section par défaut), calendrier des jours fériés tenu en journal (ajout, déplacement et retrait jusqu'à la veille pour les fêtes lunaires), tables en ajout seul. En `Development`, `DEMO-TRANSIT` reçoit 5 lignes réelles de la SORETRAK (voir §7.1). | [`Features/Network/`](src/Janus.Api/Features/Network/), [`Janus.Domain/Network`](src/Janus.Domain/Network/), [`DemoNetworkSeeder.cs`](src/Janus.Api/Infrastructure/Persistence/DemoNetworkSeeder.cs) | [`NetworkReferentialTests.cs`](tests/Janus.Domain.Tests/NetworkReferentialTests.cs), [`NetworkReferentialApiTests.cs`](tests/Janus.Api.Tests/NetworkReferentialApiTests.cs), `test_api.py` (`test_35`, `test_36`) | `IMPLÉMENTÉ ET TESTÉ` |
| **20** | **Catalogue : profils, produits et grilles de prix (lot 7.1b)** | Profils (code et nature `CIVIL`, `SCHOOL`, `UNIVERSITY`, `FREE` immuables ; nom, statut et fin d'année en versions datées), produits immuables (durée 7, 30, 182 ou 365 jours, variante tous les jours ou dimanches et fériés, tout le réseau ou des sections vérifiées contre la dernière version publiée des lignes), grilles de prix versionnées (prix de chaque couple produit et profil et frais de nouvelle carte, de 0 à 1 000 TND, gratuité à 0, jamais rétroactives). Fin d'un profil : première fin d'année strictement après l'attribution (scolaire et universitaire), fin du justificatif plafonnée à un an moins un jour (gratuité). En `Development`, `DEMO-TRANSIT` reçoit un catalogue fictif et les jours fériés fixes officiels (voir §7.1). | [`Features/Catalog/`](src/Janus.Api/Features/Catalog/), [`Janus.Domain/Catalog`](src/Janus.Domain/Catalog/), [`DemoCatalogSeeder.cs`](src/Janus.Api/Infrastructure/Persistence/DemoCatalogSeeder.cs) | [`CatalogRulesTests.cs`](tests/Janus.Domain.Tests/CatalogRulesTests.cs), [`CatalogApiTests.cs`](tests/Janus.Api.Tests/CatalogApiTests.cs), `test_api.py` (`test_37`, `test_38`) | `IMPLÉMENTÉ ET TESTÉ` |
| **21** | **Porteurs et justificatifs (lot 7.1c)** | Porteurs d'une organisation avec une identité minimale (nom, prénom, date de naissance ; ni CIN, ni adresse, ni photo), recherche par préfixe du nom dans le corps de la requête (jamais dans l'URL), rectification avec révision attendue, effacement irréversible. Justificatif = **référence** d'un document contrôlé au guichet, jamais une copie : profil justifié, référence, émetteur facultatif, journée de contrôle et dernière journée justifiée (fin du document pour une gratuité, première fin d'année strictement après le contrôle pour le scolaire et l'universitaire). Retrait d'un justificatif, motifs en codes fermés, audit sans aucune valeur personnelle. Le lien entre une carte et son porteur est posé par la vente (lot 7.2a, fonctionnalité 22). Données personnelles : voir §16, risque 14. | [`Features/Holders/`](src/Janus.Api/Features/Holders/), [`Janus.Domain/Holders`](src/Janus.Domain/Holders/) | [`HolderRulesTests.cs`](tests/Janus.Domain.Tests/HolderRulesTests.cs), [`HolderApiTests.cs`](tests/Janus.Api.Tests/HolderApiTests.cs), `test_api.py` (`test_39`, `test_40`) | `IMPLÉMENTÉ ET TESTÉ` |
| **22** | **Vente au guichet (lot 7.2a)** | Le guichet est un équipement enrôlé (`Terminals.EquipmentType` = `COUNTER`, immuable) avec la clé publique ECDSA P-256 de son journal, enregistrée à l'enrôlement. Il envoie ses ventes par lots (`POST /api/counters/me/sale-batches`) : chaque vente est une ligne canonique `JANUS-SALE/1` chaînée par le SHA-256 de la précédente et signée par le guichet ; la plateforme peut vérifier une vente, jamais la fabriquer. Numéros continus par guichet ; un trou lève `SALE_SEQUENCE_GAP`, une ligne réécrite est refusée. Une vente mal signée, mal formée ou d'une autre organisation est refusée (`INVALID`) ; une vente bien signée qui enfreint une règle (prix, justificatif, début au-delà de J+30, emplacement occupé…) est **enregistrée avec une anomalie**, car l'argent est encaissé. Types : abonnement, émission (carte créée à solde 0, sans écriture de porte-monnaie), renouvellement de profil, reconstitution à 0, frais de nouvelle carte (seulement après perte ou vol). Lien carte-porteur posé une fois, jamais changé. Les écritures carte des ventes entrent dans la suite des compteurs de la carte ; `CONTRACT_WITHOUT_SALE` 7 jours après le premier passage qui cite une vente non reçue. Le guichet ne lit que le catalogue en vigueur ; journal des ventes, recette et anomalies : administrateur seul. | [`Features/Sales/`](src/Janus.Api/Features/Sales/), [`Janus.Domain/Sales`](src/Janus.Domain/Sales/) | [`SaleRulesTests.cs`](tests/Janus.Domain.Tests/SaleRulesTests.cs), [`CounterSaleTests.cs`](tests/Janus.Api.Tests/CounterSaleTests.cs), `test_api.py` (`test_41`, `test_42`) | `IMPLÉMENTÉ ET TESTÉ` |

---

## 6. Documentation détaillée des API REST

En développement local via Docker Compose :
- **Accès direct à l'API Kestrel :** `http://127.0.0.1:5080`
- **Accès via le reverse proxy Nginx (SPA) :** `http://localhost:4280` (relaie `/api/*` et `/health`, mais bloque `/metrics`).

### 6.1 Tableau de référence des routes

Les routes sont déclarées par fonctionnalité dans [`src/Janus.Api/Features/`](src/Janus.Api/Features/) (`Validations`, `Cards`, `Wallet`, `Simulator`, `Dashboard`, `Health`) et enregistrées par [`EndpointRouteBuilderExtensions.MapJanusEndpoints`](src/Janus.Api/Features/EndpointRouteBuilderExtensions.cs). Les routes d'organisations et de bornes (Lot 5A) sont dans `Features/Organizations` et `Features/Terminals` ; la réception des lots de passages remontés par les bornes (lot 6A.1), leur règlement sur le compte miroir et la consultation des anomalies (lot 6A.2) dans `Features/EdgeSync`. Les écritures financières passent toutes par [`FinancialTransactionRunner`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs) ; les décisions métier sont dans [`src/Janus.Domain/`](src/Janus.Domain/).

| Méthode | Route exacte | Politique d'autorisation (Rôle) | Politique Rate-Limit | Paramètres / Corps d'entrée | Codes HTTP & Réponses principales | Effets sur les données |
| :---: | :--- | :--- | :--- | :--- | :--- | :--- |
| `POST` | `/api/validations` | `TerminalOnly` (`Terminal` + `validations:create`) | `ValidationsPolicy` (30 req/s/borne, burst 60) | JSON [`ValidationRequest`](src/Janus.Api/Features/Validations/ValidationContracts.cs) : `{"eventId": "uuid", "cardUid": "string(<=64)", "occurredAt": "ISO-8601?", "eventType": "TRANSPORT_VALIDATION"}` | • `200 OK` : `decision` (`ACCEPTED`\|`REJECTED`), `reason`, `balanceMillimes`, `amountDebited`, `duplicate` (`true`\|`false`), `receivedAt`<br>• `400 Bad Request` (`invalid_request`)<br>• `401` (`unauthorized` ; jeton de borne connu mais refusé : `revoked_token`, `expired_token`, `organization_suspended`) / `403`<br>• `409 Conflict` (`idempotency_conflict`)<br>• `429 Too Many Requests`<br>• `503 Service Unavailable` (`database_busy` / `database_unavailable`) | Carte recherchée **dans l'organisation de la borne uniquement**. Sous verrou `FOR UPDATE` : débite `Cards.BalanceMillimes`, insère `FareTransactions` et une écriture `FARE_DEBIT` dans `WalletLedgerEntries` (si `ACCEPTED`), et insère `Validations` (sauf si `duplicate=true` ou `409`). |
| `POST` | `/api/terminals/me/validation-batches` | `TerminalOnly` (`Terminal` + `validations:create`) | Limiteur **par événement** et par borne (`RateLimiting:EdgeEventsPerSecond` 200/s, rafale `RateLimiting:EdgeEventBurst` 5 000) | JSON [`EdgeBatchRequest`](src/Janus.Api/Features/EdgeSync/EdgeBatchContracts.cs), **contrat v2** depuis le lot 7.0b ([ADR-010 §7.1](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : `{"batchId": "uuid", "edgeSoftwareVersion"?, "listVersion"?, "clockOffsetMs"?, "events": [1..500]}` ; chaque événement porte l'identité du passage (`eventId`, `cardUid` hexadécimal de 4 à 10 octets, `occurredAt`, `eventType` = `TRANSPORT_VALIDATION`), `decisionSource` = `CARD`, `sequence`, `kind` (`VALIDATION`\|`CARD_WRITE_ABORTED`), `status` (`FINAL`\|`CONFIRMED`\|`ABORTED`), la décision de la borne (`decision`, `reason`, `usage` `CONTRACT`\|`NONE`, `markers`), le contrat utilisé (`contractIndex`, `contractSaleEquipmentId`, `contractSaleNumber` : présents si et seulement si le passage est accepté), `serviceDay` (`yyyy-MM-dd`), `lineId`, `sectionId`, `sectionSource` (`GPS`\|`DRIVER`\|`LINE_DEFAULT`) et la preuve de la carte (`cardTransactionCounter`, `cardTransactionMac`, `keyVersion`). Aucun montant. Un événement v1 (champs porte-monnaie, zone ou action) est `INVALID` (`legacy_format`) ; un lot v1 enregistré avant le lot 7.0b se rejoue toujours à l'identique. Au plus 256 Kio. | • `200 OK` : `{"batchId", "replayed", "serverTime", "results": [{"eventId", "sequence", "result", "anomalies", "reason"?}]}` ; `result` : `RECORDED`, `ANOMALY` (enregistré et marqué), `DUPLICATE`, `CONFLICT` (`decision_mismatch`, `payload_mismatch`, `event_id_used_online`), `INVALID` (non enregistré ; `event_in_progress`, `legacy_format`, `unknown_code`, `invalid_card_uid`, `invalid_service_day`, `inconsistent_event`, `invalid_proof`…)<br>• `400` (`invalid_json`, `invalid_batch`, `empty_batch`) / `401` / `403`<br>• `409` (`batch_conflict` : même `batchId`, autre contenu)<br>• `413` (`batch_too_large`)<br>• `429` + `Retry-After` (rejouer le **même** lot)<br>• `503` (`card_security_unavailable` sans clés de sceau ; `database_busy`/`database_unavailable` : les événements déjà enregistrés le restent, rejouer le même lot) | Un passage n'est jamais refusé : par événement, sous `FinancialTransactionRunner`, insère `Validations` (même idempotence `(TerminalId, EventId)` que l'endpoint en ligne), `EdgePassages` (preuve, empreinte de décision, résultat du sceau vérifié **avec le code de la borne authentifiée**) et `EdgeAnomalies` ; puis `EdgeBatches` (résultats rendus, rejeu à l'identique). La journée de service est recalculée par la plateforme (`ServiceDay__*`) ; un écart avec celle de la borne lève `SERVICE_DAY_MISMATCH` et la plateforme garde la sienne. **Lots 6A.2 et 7.0b :** les cartes touchées sont ensuite réglées dans l'ordre de leur compteur, sans aucun mouvement d'argent (voir §8.6) ; la réponse ne change pas, et un règlement interrompu ne fait pas échouer le lot (tâche périodique). |
| `GET` | `/api/edge-anomalies` | `AdminOnly` | Politique `Admin` | Paramètres facultatifs : `type` (un type de l'[ADR-009 §5](docs/adr/ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md)), `cardUid`, `terminal`, `from`, `to` (ISO 8601), `limit` (1 à 200, 50 par défaut), `afterId` (lot 6A.2, décision S10) | • `200 OK` : `{"items": [{"id", "organizationId", "type", "terminalId", "cardUid", "eventId", "edgePassageId", "detail", "detectedAt"}], "limit", "nextAfterId"}`, du plus récent au plus ancien ; page suivante avec `afterId` = `nextAfterId` (`null` en fin de liste)<br>• `400` (`invalid_type`, `invalid_card_uid`, `invalid_terminal`, `invalid_limit`, `invalid_after_id`, `invalid_period`) / `401` / `403` | Lecture seule. Réservé à l'administrateur : le détail des anomalies historiques du lot 6A.2 porte des soldes (`MIRROR_MISMATCH`, `CARD_COUNTER_GAP`). Depuis le lot 7.0b, `CARD_DATA_INVALID`, `SERVICE_DAY_MISMATCH` et `SECTION_DEFAULTED` s'ajoutent ; `MIRROR_MISMATCH`, `ZONE_DEFAULTED` et `FARE_NOT_FOUND` ne sont plus levés mais restent lisibles et filtrables. |
| `PUT` | `/api/cards/{uid}` | `AdminOnly` (`Admin` + `cards:admin`) | `AdminPolicy` (15 req/s/admin) | Path `uid` ($\le 64$ car.). JSON [`CardUpsertRequest`](src/Janus.Api/Features/Cards/CardContracts.cs) : `{"balanceMillimes": "int>=0? (création : défaut 0 ; carte existante : absent = inchangé)", "status": "Active\|Revoked?", "label": "string(<=120)?", "reason": "string(<=256)?", "expectedBalanceMillimes": "int? (obligatoire si le solde d'une carte existante change)", "organizationCode": "string? (Lot 5A : obligatoire à la création hors Development ; en Development, défaut DEMO-TRANSIT)"}` | • `200 OK` : `{"uid", "status", "label", "balanceMillimes"}`<br>• `400 Bad Request` (`invalid_uid`, `invalid_balance`, `invalid_status`, `invalid_label`, `invalid_reason`)<br>• `401` / `403`<br>• `409 Conflict` (`stale_balance`, avec `currentBalanceMillimes`)<br>• `428 Precondition Required` (`expected_balance_required`, Lot 3D)<br>• `400` (`organization_required`, `invalid_organization_code`) / `404` (`organization_not_found`) / `409` (`organization_mismatch` : une carte ne change jamais d'organisation), Lot 5A<br>• `503 Service Unavailable` (`database_busy`) | Sous verrou `FOR UPDATE` : insère ou met à jour `Cards`, ajoute une entrée `CardAuditLogs` (`ADMIN_CARD_CREATED` ou `ADMIN_CARD_UPDATED`) et, si le solde change, une écriture `OPENING_BALANCE` / `ADMIN_ADJUSTMENT` dans `WalletLedgerEntries`. |
| `POST` | `/api/cards/{uid}/credits` | `AdminOnly` | `AdminPolicy` | JSON [`CardCreditRequest`](src/Janus.Api/Features/Wallet/WalletContracts.cs) : `{"operationId": "uuid", "amountMillimes": "1..Wallet:MaxCreditMillimes (1 000 000)", "reason": "string(1..256)"}` | • `200 OK` : `{"uid", "operationId", "amountMillimes", "balanceAfterMillimes", "duplicate", "createdAt"}`<br>• `400` (`invalid_uid`, `invalid_operation_id`, `invalid_amount`, `invalid_reason`)<br>• `404` (`card_not_found`)<br>• `409` (`idempotency_conflict`, `card_revoked`)<br>• `422` (`balance_limit_exceeded`)<br>• `503` (`database_busy`, `database_unavailable`) | Sous verrou `FOR UPDATE` : `Balance += amount`, écriture `ADMIN_CREDIT` (clé `credit:{operationId}`) et audit `ADMIN_CARD_CREDITED`. Réconciliation en scope neuf en cas de commit ambigu. |
| `GET` | `/api/cards/{uid}/ledger` | `AdminOnly` | `AdminPolicy` | Query : `page` (≥ 1), `pageSize` (1..100, défaut 25) | • `200 OK` : `{"cardUid", "balanceMillimes", "ledgerSumMillimes", "isBalanced", "items", "page", "pageSize", "totalCount", "totalPages"}`<br>• `400` / `404` / `401` / `403` | Lecture seule ; `isBalanced` signale tout écart entre le solde et la somme des mouvements. |
| `POST` | `/api/organizations` | `AdminOnly` | `AdminPolicy` | JSON [`OrganizationCreateRequest`](src/Janus.Api/Features/Organizations/OrganizationContracts.cs) : `{"code": "A-Z0-9- (2..32)", "name": "string(1..120)"}` | • `201 Created` : `{"code", "name", "status", "createdAt"}`<br>• `400` (`invalid_organization_code`, `invalid_name`)<br>• `409` (`organization_code_taken`) | Insère `Organizations` (Lot 5A). Pas de suspension par l'API en 5A (Lot 5B). |
| `GET` | `/api/organizations` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : liste `{"code", "name", "status", "createdAt"}` | Lecture seule. |
| `POST` | `/api/organizations/{code}/terminals` | `AdminOnly` | `AdminPolicy` | JSON [`TerminalEnrollRequest`](src/Janus.Api/Features/Terminals/TerminalContracts.cs) : `{"code": "A-Z0-9- (3..80), unique sur la plateforme", "label": "string(1..120)"}` | • `201 Created` (`Cache-Control: no-store`) : `{"code", "organizationCode", "label", "status", "expiresAt", "createdAt", "token"}` — **seule et unique fois où le jeton est renvoyé**<br>• `400` (`invalid_terminal_code`, `invalid_label`)<br>• `404` (`organization_not_found`)<br>• `409` (`terminal_code_taken`, `organization_suspended`)<br>• `503` (`database_busy`) | Insère `Terminals` (empreinte SHA-256 du jeton, `ExpiresAt` = maintenant + `Terminals:TokenLifetimeDays`) et `TerminalAuditLogs` (`TERMINAL_ENROLLED`) dans la même transaction. |
| `GET` | `/api/organizations/{code}/terminals` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : liste des bornes (`code`, `status`, `expiresAt`, révocation…) **sans jeton ni empreinte**<br>• `404` (`organization_not_found`) | Lecture seule. |
| `POST` | `/api/terminals/{code}/revocation` | `AdminOnly` | `AdminPolicy` | JSON [`TerminalRevokeRequest`](src/Janus.Api/Features/Terminals/TerminalContracts.cs) : `{"reason": "string(1..256)"}` | • `200 OK` : `{"code", "status", "revokedAt", "revokedBy", "reason"}`<br>• `400` (`invalid_reason`) / `404` (`terminal_not_found`)<br>• `409` (`terminal_already_revoked`) | Sous verrou `FOR UPDATE` : révocation **définitive** (trigger) et audit `TERMINAL_REVOKED`. Effet immédiat dès le COMMIT (aucun cache d'authentification). |
| `POST` | `/api/organizations/{code}/lines` | `AdminOnly` | `AdminPolicy` | JSON [`LineCreateRequest`](src/Janus.Api/Features/Network/NetworkContracts.cs) : `{"code", "name", "effectiveFrom": "yyyy-MM-dd", "sections": [{"code", "name"}], "reason"}` (lot 7.1a). Codes de ligne et de section : 1 à 16 caractères `A-Z`, `0-9`, `-` ; 1 à 64 sections ; la première est la section par défaut. | • `201 Created` : la version 1 (`lineCode`, `version`, `effectiveFrom`, `status`, `name`, `defaultSectionCode`, `sections`, `reason`, `createdBy`, `createdAt`)<br>• `400` (`invalid_line_code`, `invalid_name`, `invalid_sections`, `invalid_section_code`, `invalid_section_name`, `duplicate_section_code`, `invalid_effective_from`, `effective_from_too_early`, `invalid_reason`) / `401` / `403` / `404` (`organization_not_found`)<br>• `409` (`line_code_taken`, `organization_suspended`)<br>• `503` (`database_busy`) | Écrit `NetworkLines`, `NetworkLineVersions` et `NetworkSections` (ajout seul). Prise d'effet au plus tôt à la journée de service suivante (`ServiceDay__*`). Les publications d'une organisation sont sérialisées (verrou consultatif transactionnel). |
| `POST` | `/api/organizations/{code}/lines/{lineCode}/versions` | `AdminOnly` | `AdminPolicy` | JSON [`LineVersionRequest`](src/Janus.Api/Features/Network/NetworkContracts.cs) : `{"baseVersion", "name", "status": "ACTIVE"\|"INACTIVE", "effectiveFrom", "sections", "reason"}` ; la liste des sections est complète ; une ligne inactive n'a aucune section. | • `201 Created` : la nouvelle version<br>• `400` (mêmes codes, plus `invalid_base_version`, `invalid_status`) / `401` / `403` / `404` (`line_not_found`)<br>• `409` (`stale_version` avec `currentVersion` : une autre version a été publiée depuis `baseVersion`) | Version suivante, jamais une modification. Une publication décrit la ligne à partir de sa journée d'effet et remplace toute version publiée avant elle, y compris une version future pas encore en vigueur. Retirer une section n'invalide aucun abonnement vendu. |
| `GET` | `/api/organizations/{code}/lines` | `AdminOnly` | `AdminPolicy` | Query facultatif `day` (`yyyy-MM-dd`, journée en cours par défaut) | • `200 OK` : `{"organizationCode", "serviceDay", "lines": [...]}` (version en vigueur de chaque ligne)<br>• `400` (`invalid_day`) / `401` / `403` / `404` | Lecture seule. Les bornes ne lisent pas ce référentiel avant le paquet signé du lot 7.4. |
| `GET` | `/api/organizations/{code}/lines/{lineCode}/versions` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : toutes les versions, futures comprises, par numéro croissant<br>• `404` (`line_not_found`) | Lecture seule. |
| `POST` | `/api/organizations/{code}/holidays` | `AdminOnly` | `AdminPolicy` | JSON [`HolidayAddRequest`](src/Janus.Api/Features/Network/NetworkContracts.cs) : `{"day", "name", "reason"}` (lot 7.1a) | • `201 Created` : l'événement `ADDED`<br>• `400` (`invalid_day`, `invalid_name`, `invalid_reason`, `holiday_change_too_late`) / `401` / `403` / `404`<br>• `409` (`holiday_exists`, `organization_suspended`) | Écrit `PublicHolidayEvents` (ajout seul). Les fêtes religieuses tunisiennes suivent le calendrier lunaire : un jour férié futur peut être ajouté, déplacé ou retiré **jusqu'à la veille** ; la journée en cours ne change plus. |
| `POST` | `/api/organizations/{code}/holidays/{day}/move` | `AdminOnly` | `AdminPolicy` | JSON [`HolidayMoveRequest`](src/Janus.Api/Features/Network/NetworkContracts.cs) : `{"to", "reason"}` | • `200 OK` : l'événement `ADDED` de la nouvelle date (`movedFrom` = date annoncée)<br>• `400` (`invalid_day`, `invalid_move`, `holiday_change_too_late`) / `404` (`holiday_not_found`) / `409` (`holiday_exists`) | Un retrait et un ajout dans la même transaction ; le journal garde la date annoncée et la date confirmée. |
| `POST` | `/api/organizations/{code}/holidays/{day}/removal` | `AdminOnly` | `AdminPolicy` | JSON [`HolidayRemoveRequest`](src/Janus.Api/Features/Network/NetworkContracts.cs) : `{"reason"}` | • `200 OK` : l'événement `REMOVED`<br>• `400` (`invalid_day`, `holiday_change_too_late`) / `404` (`holiday_not_found`) | Événement `REMOVED`, jamais une suppression. |
| `GET` | `/api/organizations/{code}/holidays` | `AdminOnly` | `AdminPolicy` | Query facultatifs `from`, `to` (`yyyy-MM-dd`) | • `200 OK` : `{"organizationCode", "from", "to", "holidays": [{"day", "name"}]}` | Lecture seule : calendrier résultant du journal (dernier événement de chaque journée). |
| `GET` | `/api/organizations/{code}/holidays/events` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : journal complet (`id`, `day`, `action`, `name`, `movedFrom`, `reason`, `createdBy`, `createdAt`) | Lecture seule. |
| `POST` | `/api/organizations/{code}/profiles` | `AdminOnly` | `AdminPolicy` | JSON [`ProfileCreateRequest`](src/Janus.Api/Features/Catalog/CatalogContracts.cs) : `{"code", "nature": "CIVIL"\|"SCHOOL"\|"UNIVERSITY"\|"FREE", "name", "endOfYear"?: "MM-dd", "effectiveFrom", "reason"}` (lot 7.1b). `endOfYear` obligatoire pour `SCHOOL` et `UNIVERSITY`, absent sinon ; jamais `02-29`. | • `201 Created` : la version 1 (`profileCode`, `nature`, `version`, `effectiveFrom`, `status`, `name`, `endOfYear`, `reason`, `createdBy`, `createdAt`)<br>• `400` (`invalid_profile_code`, `invalid_nature`, `invalid_name`, `invalid_end_of_year`, `invalid_effective_from`, `effective_from_too_early`, `invalid_reason`) / `401` / `403` / `404`<br>• `409` (`profile_code_taken`, `organization_suspended`)<br>• `503` (`database_busy`) | Écrit `Profiles` et `ProfileVersions` (ajout seul). Code et nature ne changent jamais. Prise d'effet au plus tôt le lendemain ; publications sérialisées par organisation (même verrou que le référentiel du réseau). |
| `POST` | `/api/organizations/{code}/profiles/{profileCode}/versions` | `AdminOnly` | `AdminPolicy` | JSON [`ProfileVersionRequest`](src/Janus.Api/Features/Catalog/CatalogContracts.cs) : `{"baseVersion", "name", "status": "ACTIVE"\|"INACTIVE", "endOfYear"?, "effectiveFrom", "reason"}` | • `201 Created` : la nouvelle version<br>• `400` (mêmes codes, plus `invalid_base_version`, `invalid_status`) / `404` (`profile_not_found`)<br>• `409` (`stale_version` avec `currentVersion`) | Version suivante, jamais une modification. La fin d'un profil déjà attribué n'est pas recalculée (elle est inscrite sur la carte, lot 7.2). |
| `GET` | `/api/organizations/{code}/profiles` | `AdminOnly` | `AdminPolicy` | Query facultatif `day` (`yyyy-MM-dd`, journée en cours par défaut) | • `200 OK` : `{"organizationCode", "serviceDay", "profiles": [...]}` (version en vigueur de chaque profil)<br>• `400` (`invalid_day`) / `404` | Lecture seule. |
| `GET` | `/api/organizations/{code}/profiles/{profileCode}/versions` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : toutes les versions, futures comprises<br>• `404` (`profile_not_found`) | Lecture seule. |
| `POST` | `/api/organizations/{code}/products` | `AdminOnly` | `AdminPolicy` | JSON [`ProductCreateRequest`](src/Janus.Api/Features/Catalog/CatalogContracts.cs) : `{"code", "name", "durationDays": 7\|30\|182\|365, "variant"?: "ALL_DAYS"\|"SUNDAYS_AND_HOLIDAYS", "wholeNetwork", "lines"?: [{"lineCode", "sectionCodes"?}], "reason"}` (lot 7.1b). Une ligne sans `sectionCodes` couvre toutes ses sections. | • `201 Created` : le produit (`code`, `name`, `durationDays`, `variant`, `wholeNetwork`, `lines`, `reason`, `createdBy`, `createdAt`)<br>• `400` (`invalid_product_code`, `invalid_name`, `invalid_duration`, `invalid_variant`, `invalid_perimeter`, `invalid_line_code`, `invalid_section_code`, `perimeter_line_not_found`, `perimeter_line_inactive`, `perimeter_section_not_found`, `invalid_reason`) / `401` / `403` / `404`<br>• `409` (`product_code_taken`, `organization_suspended`) | Écrit `Products` et `ProductSections` (ajout seul). Le périmètre est vérifié contre la **dernière version publiée** de chaque ligne (active, sections existantes). Un produit ne change jamais et n'a pas de statut : absent de la grille en vigueur, il n'est pas vendu. Un code n'est jamais réutilisé. |
| `GET` | `/api/organizations/{code}/products` et `/api/organizations/{code}/products/{productCode}` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : liste par code, ou le produit<br>• `404` (`product_not_found`) | Lecture seule. |
| `POST` | `/api/organizations/{code}/price-grids` | `AdminOnly` | `AdminPolicy` | JSON [`PriceGridRequest`](src/Janus.Api/Features/Catalog/CatalogContracts.cs) : `{"baseVersion", "effectiveFrom", "newCardFeeMillimes", "prices": [{"productCode", "profileCode", "priceMillimes"}], "reason"}` (lot 7.1b) ; `baseVersion` = 0 pour la première grille ; 1 à 2 000 prix. | • `201 Created` : la grille (`version`, `effectiveFrom`, `newCardFeeMillimes`, `prices`, `reason`, `createdBy`, `createdAt`)<br>• `400` (`invalid_base_version`, `invalid_effective_from`, `effective_from_too_early`, `invalid_card_fee`, `invalid_prices`, `invalid_price`, `free_profile_price`, `duplicate_price`, `product_not_found`, `profile_not_found`, `profile_not_active`, `invalid_reason`) / `401` / `403` / `404`<br>• `409` (`stale_version` avec `currentVersion`, `organization_suspended`) | Écrit `PriceGrids` et `PriceGridEntries` (ajout seul). Grille complète publiée en une fois, prise d'effet au plus tôt le lendemain : un prix ne change jamais sur une journée commencée. Montants en millimes de 0 à 1 000 000 (plafond de contrôle de 1 000 TND) ; un profil `FREE` est à 0 ; chaque profil doit être actif à la date d'effet. Un couple absent n'est pas vendu. Les bornes ne voient jamais de prix. |
| `GET` | `/api/organizations/{code}/price-grids` | `AdminOnly` | `AdminPolicy` | Query facultatif `day` (`yyyy-MM-dd`) | • `200 OK` : la grille en vigueur ce jour-là<br>• `400` (`invalid_day`) / `404` (`price_grid_not_found` : aucune grille en vigueur) | Lecture seule : dernière grille publiée parmi celles déjà entrées en vigueur. |
| `GET` | `/api/organizations/{code}/price-grids/{version}` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : la grille<br>• `404` (`price_grid_not_found`) | Lecture seule. |
| `POST` | `/api/organizations/{code}/holders` | `AdminOnly` | `AdminPolicy` | JSON [`HolderCreateRequest`](src/Janus.Api/Features/Holders/HolderContracts.cs) : `{"requestId", "lastName", "firstName", "birthDate"}` (lot 7.1c). `requestId` : UUID choisi par le client. | • `201 Created` : le porteur (`id`, `erased`, `lastName`, `firstName`, `birthDate`, `revision`, `proofs`…)<br>• `200 OK` : rejeu identique du même `requestId`<br>• `400` (`invalid_request_id`, `invalid_name`, `invalid_birth_date`) / `401` / `403` / `404`<br>• `409` (`request_id_conflict`, `request_in_progress`, `holder_erased`, `organization_suspended`) | Écrit `Holders` et `HolderAuditLogs`. Aucun message d'erreur ne reprend une valeur saisie. |
| `POST` | `/api/organizations/{code}/holders/search` | `AdminOnly` | `AdminPolicy` | JSON [`HolderSearchRequest`](src/Janus.Api/Features/Holders/HolderContracts.cs) : `{"lastName", "birthDate"?}` ; query `page`, `pageSize` (ADR-008) | • `200 OK` : `{items, page, pageSize, totalCount, totalPages}`<br>• `400` (`invalid_search`, `invalid_birth_date`) | Lecture seule, en `POST` pour que le nom ne figure jamais dans une URL (journaux d'accès). Préfixe d'au moins 2 caractères, sans distinction de casse ; les porteurs effacés sont exclus. |
| `GET` | `/api/organizations/{code}/holders/{id}` | `AdminOnly` | `AdminPolicy` | Aucun | • `200 OK` : le porteur et ses justificatifs avec leur état du jour (`VALID`, `EXPIRED`, `WITHDRAWN`)<br>• `404` (`holder_not_found`) | Lecture seule : tout ce que la plateforme détient sur le porteur (droit d'accès). Un porteur effacé répond `erased: true`, sans identité ; ses justificatifs gardent leur profil, sans référence ni émetteur. |
| `PUT` | `/api/organizations/{code}/holders/{id}/identity` | `AdminOnly` | `AdminPolicy` | JSON [`HolderIdentityRequest`](src/Janus.Api/Features/Holders/HolderContracts.cs) : `{"expectedRevision", "lastName", "firstName", "birthDate", "reasonCode"}` | • `200 OK` : le porteur, révision + 1<br>• `400` (`invalid_expected_revision`, `invalid_reason_code`, `invalid_name`, `invalid_birth_date`, `no_change`) / `404`<br>• `409` (`stale_holder` avec `currentRevision`, `holder_erased`) | Rectification. L'audit garde le nom des champs modifiés, jamais leurs valeurs. |
| `POST` | `/api/organizations/{code}/holders/{id}/proofs` | `AdminOnly` | `AdminPolicy` | JSON [`HolderProofRequest`](src/Janus.Api/Features/Holders/HolderContracts.cs) : `{"requestId", "profileCode", "documentReference", "issuer"?, "validUntil"?}` | • `201 Created` : le justificatif (`profileCode`, `documentReference`, `verifiedOn`, `lastValidDay`, `status`…)<br>• `200 OK` : rejeu identique<br>• `400` (`invalid_request_id`, `invalid_profile_code`, `profile_not_found`, `profile_inactive`, `proof_not_required`, `invalid_document_reference`, `invalid_issuer`, `invalid_valid_until`, `proof_expired`) / `404`<br>• `409` (`request_id_conflict`, `request_in_progress`, `holder_erased`) | Écrit `HolderProofs` : une référence, jamais une copie du document. `validUntil` obligatoire pour une gratuité, interdit pour le scolaire et l'universitaire. |
| `POST` | `/api/organizations/{code}/holders/{id}/proofs/{proofId}/withdrawal` | `AdminOnly` | `AdminPolicy` | JSON `{"reasonCode"}` | • `201 Created` : le justificatif, `WITHDRAWN`<br>• `400` (`invalid_reason_code`) / `404` (`holder_not_found`, `proof_not_found`)<br>• `409` (`already_withdrawn`, `holder_erased`) | Écrit `HolderProofWithdrawals` (ajout seul) : à partir de ce jour, le justificatif ne justifie plus rien. |
| `POST` | `/api/organizations/{code}/holders/{id}/erasure` | `AdminOnly` | `AdminPolicy` | JSON `{"reasonCode"}` | • `200 OK` : le porteur effacé<br>• `400` (`invalid_reason_code`) / `404`<br>• `409` (`holder_erased`) | Effacement irréversible : nom, prénom, date de naissance, références et émetteurs passent à `NULL` ; l'identifiant et le profil de chaque justificatif restent. |
| `GET` | `/api/organizations/{code}/holders/{id}/audit` | `AdminOnly` | `AdminPolicy` | Query `page`, `pageSize` | • `200 OK` : `{items: [{action, reasonCode, changedFields, proofId, createdBy, createdAt}], …}`<br>• `404` | Lecture seule ; aucune valeur personnelle. |
| `POST` | `/api/organizations/{code}/terminals` (ajout du lot 7.2a) | `AdminOnly` | `AdminPolicy` | JSON `{"code", "label", "type", "journalPublicKey"}` : `type` `TERMINAL` (défaut) ou `COUNTER` ; `journalPublicKey` (clé publique ECDSA P-256, SubjectPublicKeyInfo en Base64) obligatoire pour un guichet, interdite pour une borne | • `201 Created` : `{code, organizationCode, type, …, token}`<br>• `400` (`invalid_equipment_type`, `invalid_journal_public_key`) | Le type et la clé du journal sont immuables (trigger d'identité). |
| `POST` | `/api/counters/me/sale-batches` | `CounterOnly` | Limiteur par événement des lots | JSON [`SaleBatchRequest`](src/Janus.Api/Features/Sales/SaleContracts.cs) : `{"batchId", "sales": [{saleNumber, previousHash, soldAt, type, cardUid, …, amountMillimes, signature}]}`, 200 ventes et 256 Kio au plus. Le code du guichet vient du jeton et entre dans la ligne signée. | • `200 OK` : `{batchId, replayed, processedAt, results: [{saleNumber, result, anomalies, reason}]}` avec `RECORDED`, `DUPLICATE`, `CONFLICT`, `ANOMALY` ou `INVALID`<br>• `400` / `401` / `403` (borne) / `409` (`batch_conflict`) / `413` / `429` / `503` | Ventes traitées par numéro croissant ; lot rejoué à l'identique. Écrit `Sales`, `SaleAnomalies`, `CardHolders`, `SaleBatches`, et `Cards` (solde 0) pour une émission. |
| `GET` | `/api/counters/me/catalog` | `CounterOnly` | `CardsReadPolicy` | Query `day` (facultatif) | • `200 OK` : profils, produits avec périmètre, grille en vigueur et frais<br>• `403` (borne) | Aucune donnée de porteur. |
| `GET` | `/api/organizations/{code}/sales` | `AdminOnly` | `AdminPolicy` | Query `day`, `counter`, `cardUid`, `type`, `limit`, `afterId` | • `200 OK` : `{items, limit, nextAfterId}` (du plus récent au plus ancien)<br>• `400` (`invalid_day`, `invalid_type`, `invalid_limit`, `invalid_after_id`) / `404` | Journal des ventes. |
| `GET` | `/api/organizations/{code}/sales/summary` | `AdminOnly` | `AdminPolicy` | Query `from`, `to` (366 journées au plus) | • `200 OK` : `{types: [{type, count, amountMillimes}], totalCount, totalAmountMillimes}`<br>• `400` (`invalid_period`) | Recette par type ; une vente avec anomalie compte (l'argent est encaissé). |
| `GET` | `/api/organizations/{code}/sale-anomalies` | `AdminOnly` | `AdminPolicy` | Query `type`, `limit`, `afterId` | • `200 OK` : `{items: [{id, counterCode, type, saleId, saleNumber, cardUid, detail, detectedAt}], …}` | Refus et anomalies des ventes. |
| `GET` | `/api/organizations/{code}/holders/{id}/cards` | `AdminOnly` | `AdminPolicy` | — | • `200 OK` : `[{cardUid, organizationCode, holderId, saleId, linkedAt}]`<br>• `404` (`holder_not_found`) | Cartes liées à un porteur. |
| `GET` | `/api/cards/{uid}/holder` | `AdminOnly` | `AdminPolicy` | — | • `200 OK` : le lien<br>• `404` (`card_not_found`, `card_holder_not_found` pour une carte anonyme) | Porteur lié à une carte, par son seul identifiant. |
| `GET` | `/api/cards` | `AdminOnly` (`Admin` + `cards:admin`) | `AdminPolicy` (15 req/s/admin) | Query optionnels : `page` ($\ge 1$, défaut `1`), `pageSize` ($1..100$, défaut `25`), `status` (`Active`, `Revoked`, `ALL`), `q` (filtre UID/libellé) | • `200 OK` : [`PagedResult<AdminTransitCardDto>`](src/Janus.Api/Common/PagedResult.cs) (`items`, `page`, `pageSize`, `totalCount`, `totalPages`)<br>• `400 Bad Request` (`invalid_status`)<br>• `401` / `403` | Lecture seule (`AsNoTracking()`). |
| `GET` | `/api/cards/{uid}` | `AdminOnly` (`Admin` + `cards:admin`) | `AdminPolicy` (15 req/s/admin) | Path `uid`. Query optionnels : `limit` ($1..100$, défaut `50`), `offset` ($\ge 0$, défaut `0`) | • `200 OK` : détail de la carte (`uid`, `status`, `label`, `balanceMillimes`, `transactionsCount`, `limit`, `offset`, `transactions`)<br>• `404 Not Found` (`card_not_found`)<br>• `401` / `403` | Lecture seule (`AsNoTracking()`). Restreint à `AdminOnly` (`JANUS-SEC-002`). |
| `GET` | `/api/cards/{uid}/audit` | `AuditRead` (`Admin` + `audit:read`) | `AdminPolicy` (15 req/s/admin) | Path `uid`. Query optionnels : `page` ($\ge 1$, défaut `1`), `pageSize` ($1..100$, défaut `25`) | • `200 OK` : `cardUid`, `items`, `page`, `pageSize`, `totalCount`, `totalPages` (contrat unique depuis le lot qualité, [ADR-008](docs/adr/ADR-008-contrats-de-pagination-uniques.md))<br>• `400` (`invalid_uid`) / `404` (`card_not_found`)<br>• `401` / `403` (`Terminal credentials cannot view administrative audit logs.`) | Lecture seule (`AsNoTracking()`). |
| `GET` | `/api/simulator/cards` | `CardsRead` (`cards:read` : `Terminal` ou `Admin`) | `CardsReadPolicy` (60 req/s/identité) | Query optionnels : `limit` ($1..50$, défaut `20`), `offset` ($\ge 0$, défaut `0`) | • `200 OK` : tableau minimal `[{"uid", "status", "label"}]` (**sans solde**)<br>• `401` / `403` | Lecture seule (`AsNoTracking()`). Une borne ne voit que les cartes de son organisation (Lot 5A). |
| `GET` | `/api/simulator/cards/{uid}/presence` | `CardsRead` (`cards:read` : `Terminal` ou `Admin`) | `CardsReadPolicy` (60 req/s/identité) | Path `uid` ($\le 64$ car.) | • `200 OK` : `{"uid", "status"}` (**sans solde ni transactions**)<br>• `400` (`invalid_uid`) / `404` (`card_not_found`)<br>• `401` / `403` | Lecture seule (`AsNoTracking()`). Carte d'une autre organisation → `404` pour une borne (Lot 5A). |
| `GET` | `/api/dashboard/summary` | `DashboardRead` (rôle `Admin` + `dashboard:read`, Lot 3C) | `CardsReadPolicy` (60 req/s/identité) | Aucun | • `200 OK` : `totalValidations`, `acceptedValidations`, `rejectedValidations`, `conflictValidations`, `totalDebitedMillimes`, `activeCardsCount`, `revokedCardsCount`, `totalCardsCount`, `totalCirculatingBalanceMillimes`, `scrapedAt` | Lecture seule agrégée (`AsNoTracking()`) + compteur mémoire des conflits `409`. |
| `GET` | `/metrics` | `MetricsScrape` (`metrics:scrape` ou rôle `Admin`) | `CardsReadPolicy` (60 req/s/identité) | Aucun | • `200 OK` (`text/plain; version=0.0.4`) : métriques OpenTelemetry/Prometheus<br>• `401` / `403` | Lecture seule. Non exposé via Nginx. |
| `GET` | `/health` | Anonyme (`AllowAnonymous`) | `GlobalLimiter` (30 req/s/IP) | Aucun | • `200 OK` : `{"status": "healthy", "service": "janus-api"}` | Aucun. |
| `GET` | `/health/live` | Anonyme (`AllowAnonymous`) | `GlobalLimiter` (30 req/s/IP) | Aucun | • `200 OK` : `{"status": "live", "service": "janus-api"}` | Aucun (sonde de vivacité Kestrel). |
| `GET` | `/health/ready` | Anonyme (`AllowAnonymous`) | `GlobalLimiter` (30 req/s/IP) | Aucun | • `200 OK` : `{"status": "ready", "service": "janus-api", "database": "connected"}`<br>• `503 Service Unavailable` (`database: "disconnected"`) | Exécute `db.Database.CanConnectAsync()` avec un timeout de `2s`. |
| `GET` | `/test-fault/unhandled-exception` | Anonyme *(uniquement si `Development` ou `Testing:EnableFaultEndpoint=true`)* | `GlobalLimiter` | Aucun | • `500 Internal Server Error` : `{"error": "internal_error", "message": "An unexpected error occurred.", "traceId": "..."}` | Route de test permettant de vérifier que le gestionnaire global d'exceptions masque les piles d'appels et les secrets (`JANUS-SEC-009`). Non enregistrée en `Production` par défaut. |

---

## 7. Modèle de données et migrations EF Core

### 7.1 Schéma relationnel et entités ([`src/Janus.Domain/`](src/Janus.Domain/), configuration EF dans [`Infrastructure/Persistence/Configurations/`](src/Janus.Api/Infrastructure/Persistence/Configurations/))

```mermaid
erDiagram
    Cards ||--o{ FareTransactions : "CardId (Restrict)"
    Cards ||--o{ WalletLedgerEntries : "CardId (Restrict)"
    Organizations ||--o{ Cards : "OrganizationId (Restrict)"
    Organizations ||--o{ Terminals : "OrganizationId (Restrict)"
    Terminals ||--o{ TerminalAuditLogs : "TerminalId (Restrict)"
    Validations ||--o| EdgePassages : "ValidationId (Restrict, unique)"
    Cards |o--o{ EdgePassages : "(CardId, OrganizationId) (Restrict, carte inconnue = NULL)"
    EdgePassages |o--o{ EdgeAnomalies : "EdgePassageId (Restrict)"
    Organizations ||--o{ NetworkLines : "OrganizationId (Restrict)"
    NetworkLines ||--o{ NetworkLineVersions : "(LineId, OrganizationId) (Restrict)"
    NetworkLineVersions ||--o{ NetworkSections : "(LineVersionId, OrganizationId) (Restrict)"
    Organizations ||--o{ PublicHolidayEvents : "OrganizationId (Restrict)"
    Organizations {
        int Id PK "DEMO-TRANSIT = 1 (fixe)"
        varchar(32) Code UK "CHECK ^[A-Z0-9][A-Z0-9-]{1,31}$"
        varchar(120) Name
        int Status "0=Active, 1=Suspended"
        timestamptz CreatedAt
    }
    Terminals {
        int Id PK
        int OrganizationId FK "immuable"
        varchar(80) Code UK "unique sur la plateforme = Validations.TerminalId"
        varchar(120) Label
        int Status "0=Active, 1=Revoked (définitif)"
        varchar(64) TokenHash UK "SHA-256 hex, immuable"
        timestamptz ExpiresAt "obligatoire, > CreatedAt"
        timestamptz CreatedAt
        varchar(80) CreatedBy
        timestamptz RevokedAt "Nullable"
        varchar(80) RevokedBy "Nullable"
        varchar(256) RevocationReason "Nullable"
    }
    TerminalAuditLogs {
        bigint Id PK
        int OrganizationId FK
        int TerminalId FK
        varchar(80) TerminalCode
        varchar(32) Action "TERMINAL_ENROLLED | TERMINAL_REVOKED"
        varchar(256) Reason "obligatoire si révocation"
        timestamptz TokenExpiresAt "Nullable"
        varchar(80) Actor
        timestamptz CreatedAt
    }
    Cards {
        int Id PK
        varchar(64) Uid UK "IX_Cards_Uid (Unique)"
        int Status "0=Active, 1=Revoked"
        varchar(120) Label
        int BalanceMillimes "DEFAULT 0, CHECK (BalanceMillimes >= 0)"
    }
    Validations {
        bigint Id PK
        varchar(80) TerminalId "IX_Validations_TerminalId_EventId (Unique)"
        uuid EventId "IX_Validations_TerminalId_EventId (Unique)"
        varchar(64) CardUid "IX_Validations_TerminalId_CardUid_Decision_ReceivedAt"
        varchar(64) PayloadHash "SHA-256 hex canonique"
        varchar(80) EventType
        int Decision "0=Accepted, 1=Rejected"
        varchar(80) Reason
        timestamptz OccurredAt "Nullable"
        timestamptz ReceivedAt
    }
    FareTransactions {
        bigint Id PK
        int CardId FK "IX_FareTransactions_CardId"
        varchar(64) CardUid
        varchar(80) TerminalId "IX_FareTransactions_TerminalId_EventId (Unique)"
        uuid EventId "IX_FareTransactions_TerminalId_EventId (Unique)"
        int AmountMillimes
        int BalanceAfterMillimes
        timestamptz CreatedAt
    }
    WalletLedgerEntries {
        bigint Id PK
        int CardId FK "IX_WalletLedgerEntries_CardId_Id"
        varchar(64) CardUid
        varchar(32) EntryType "CHECK IN (OPENING_BALANCE, FARE_DEBIT, ADMIN_CREDIT, ADMIN_ADJUSTMENT)"
        int AmountMillimes "signé, CHECK <> 0"
        int BalanceAfterMillimes "CHECK >= 0"
        varchar(160) IdempotencyKey UK "fare:/credit:/admin-set:/opening:"
        varchar(80) Actor
        varchar(256) Reason "Nullable"
        timestamptz CreatedAt
    }
    CardAuditLogs {
        bigint Id PK
        varchar(64) CardUid "IX_CardAuditLogs_CardUid"
        varchar(32) Action "ADMIN_CARD_CREATED | ADMIN_CARD_UPDATED | ADMIN_CARD_CREDITED"
        int PreviousBalanceMillimes "Nullable"
        int NewBalanceMillimes
        varchar(32) PreviousStatus "Nullable"
        varchar(32) NewStatus
        varchar(256) Reason "Nullable"
        varchar(64) Actor
        timestamptz CreatedAt
    }
    EdgePassages {
        bigint Id PK
        bigint ValidationId FK "UNIQUE"
        varchar TerminalId "IX (TerminalId, Sequence)"
        uuid EventId
        uuid BatchId
        bigint Sequence
        smallint FormatVersion "1 (lot 6A, porte-monnaie) | 2 (lot 7.0b, abonnements) ; CK_EdgePassages_V1 / _V2"
        varchar(32) Kind "VALIDATION | CARD_WRITE_ABORTED (v1 : aussi ACTION_APPLIED)"
        varchar(16) Status "FINAL | CONFIRMED | ABORTED"
        int CardId FK "Nullable (carte inconnue)"
        varchar(64) CardUid "IX (OrganizationId, CardUid, CardTransactionCounter)"
        char(64) DecisionHash "EdgeDecisionFingerprint"
        varchar(16) EdgeDecision
        int DebitMillimes "0 en v2"
        varchar(80) SectionId "v2 ; v1 : ZoneId"
        date ServiceDay "v2 : journée recalculée par la plateforme (ReportedServiceDay : celle de la borne)"
        bigint CardTransactionCounter "Nullable, CK_EdgePassages_Proof"
        char(16) TransactionMac "Nullable"
        varchar(16) MacStatus "ABSENT | VALID | INVALID"
        timestamptz OccurredAt
        timestamptz CorrectedOccurredAt "Nullable"
        varchar(16) Result "RECORDED | ANOMALY"
    }
    EdgeAnomalies {
        bigint Id PK
        varchar(80) Type "CK_EdgeAnomalies_Type (15 types, dont 3 historiques)"
        varchar TerminalId
        bigint EdgePassageId FK "Nullable"
        varchar(256) Detail "Nullable"
        timestamptz DetectedAt
    }
    EdgeBatches {
        bigint Id PK
        varchar TerminalId "UNIQUE (TerminalId, BatchId)"
        uuid BatchId
        char(64) ContentHash "SHA-256 des événements"
        int EventCount
        jsonb ResultsJson "Résultats rejoués à l'identique"
        timestamptz ReceivedAt
    }
```

> Depuis le Lot 5A, `Cards`, `Validations`, `FareTransactions`, `WalletLedgerEntries` et `CardAuditLogs` (ainsi que, depuis le Lot 6A.1, `EdgePassages`, `EdgeAnomalies` et `EdgeBatches`, et depuis le Lot 6A.2, `EdgeSettlements`) portent aussi une colonne `OrganizationId` (`integer NOT NULL`, clé étrangère `Restrict` vers `Organizations`, indexée), non représentée dans chaque bloc du diagramme pour la lisibilité.

> **Réseau de démonstration (lot 7.1a, `Development` uniquement).** Au démarrage en `Development`, l'organisation `DEMO-TRANSIT` reçoit, si elle n'a encore aucune ligne, les lignes du fichier [`docs/data/lignes-demo-soretrak.json`](docs/data/lignes-demo-soretrak.json) ([`DemoNetworkSeeder.cs`](src/Janus.Api/Infrastructure/Persistence/DemoNetworkSeeder.cs)). **Réel :** les lignes 3, 264, 316, 320 et 360 du réseau de bus de Kairouan exploité par la SORETRAK, leur nom, leurs arrêts et l'ordre des arrêts, relevés sur les pages publiques Moovit des lignes (consultées le 9 décembre 2026, liens dans le fichier). **Fictif :** le découpage en sections (une section par arrêt, codes `S01`, `S02`…) et les tarifs du fichier, valeurs de démonstration à remplacer par la grille officielle. Source à intégrer plus tard : le GTFS officiel de la SORETRAK publié sur le portail national de données ouvertes [catalog.data.gov.tn](https://catalog.data.gov.tn). Aucune organisation n'est présentée comme étant la SORETRAK ; rien n'est chargé hors `Development`.
>
> **Catalogue et jours fériés de démonstration (lot 7.1b, `Development` uniquement).** Dans la même transaction, `DEMO-TRANSIT` reçoit, si elle n'en a pas encore, un catalogue **entièrement fictif** ([`DemoCatalogSeeder.cs`](src/Janus.Api/Infrastructure/Persistence/DemoCatalogSeeder.cs)) : profils `CIVIL`, `SCOLAIRE` (fin d'année 30/06), `UNIVERSITAIRE` (31/07), `GRAT-MILITAIRE` et `GRAT-HANDICAP` ; produits `RESEAU-30`, `RESEAU-365`, `L264-7`, `L264-30` et `L3-DIM-30` (dimanches et fériés) ; une grille de prix et des frais de carte de démonstration, qui ne décrivent aucune offre réelle. Elle reçoit aussi les **jours fériés fixes officiels** de l'année en cours et de la suivante, à partir du jour du chargement : 1er janvier, 20 mars, 9 avril, 1er mai, 25 juillet, 13 août, 15 octobre et 17 décembre (source : décret présidentiel n° 2021-223 du 7 décembre 2021, qui a fixé la fête de la Révolution au 17 décembre ; le 14 janvier n'est plus férié). Les fêtes religieuses, à date lunaire, s'ajoutent chaque année par l'API.

### 7.2 Contraintes d'intégrité en base de données
1. **`CK_Cards_BalanceMillimes_NonNegative` (`CHECK ("BalanceMillimes" >= 0)`) :** interdit au niveau du moteur PostgreSQL tout solde négatif sur `Cards`.
2. **`IX_Cards_Uid` (`UNIQUE`) :** garantit l'unicité de chaque UID de carte normalisé.
3. **`IX_Validations_TerminalId_EventId` (`UNIQUE`) :** garantit au niveau SGBD qu'un couple `(TerminalId, EventId)` ne peut jamais être inséré deux fois dans `Validations`.
4. **`IX_FareTransactions_TerminalId_EventId` (`UNIQUE`) :** garantit au niveau SGBD qu'un même événement `(TerminalId, EventId)` ne peut jamais produire deux lignes de débit financier dans `FareTransactions`.
5. **`FK_FareTransactions_Cards_CardId` (`ON DELETE RESTRICT`) :** interdit la suppression d'une carte référencée par des transactions financières.
6. **Triggers sur `CardAuditLogs` (`trg_protect_card_audit_logs` et `trg_protect_card_audit_logs_truncate`) :** lèvent une exception PL/pgSQL (`ERRCODE = 'integrity_constraint_violation'`) sur toute tentative d'`UPDATE`, `DELETE` ou `TRUNCATE` sur `CardAuditLogs`.
7. **Contraintes `CHECK` de `WalletLedgerEntries` :** `CK_WalletLedgerEntries_AmountNonZero` (`"AmountMillimes" <> 0`), `CK_WalletLedgerEntries_BalanceAfterNonNegative` (`"BalanceAfterMillimes" >= 0`) et `CK_WalletLedgerEntries_EntryType` (`"EntryType" IN ('OPENING_BALANCE', 'FARE_DEBIT', 'ADMIN_CREDIT', 'ADMIN_ADJUSTMENT')`). Un nouveau type d'écriture impose une migration de cette contrainte.
8. **`IX_WalletLedgerEntries_IdempotencyKey` (`UNIQUE`) :** une même opération (`fare:{terminal}:{eventId}`, `credit:{operationId}`, `admin-set:{id}`, `opening:...`) ne peut produire qu'une seule écriture comptable. L'index `IX_WalletLedgerEntries_CardId_Id` sert la lecture paginée du journal d'une carte.
9. **`FK_WalletLedgerEntries_Cards_CardId` (`ON DELETE RESTRICT`) :** interdit la suppression d'une carte qui possède des écritures comptables.
10. **Triggers sur `WalletLedgerEntries` (`trg_protect_wallet_ledger` en `BEFORE UPDATE OR DELETE` et `trg_protect_wallet_ledger_truncate` en `BEFORE TRUNCATE`) :** la fonction `prevent_wallet_ledger_tampering()` lève `integrity_constraint_violation` ; le journal est *append-only*, une erreur se corrige par une nouvelle écriture.
11. **Cohérence d'organisation garantie par la base (Lot 5A) :** clé alternative `AK_Cards_Id_OrganizationId` et clés étrangères composites `FK_FareTransactions_Cards_CardId_OrganizationId` et `FK_WalletLedgerEntries_Cards_CardId_OrganizationId` : un mouvement financier ne peut pas appartenir à une autre organisation que sa carte (`23503`).
12. **Identité des cartes immuable (`trg_protect_card_identity`) :** `Id`, `Uid` et `OrganizationId` d'une carte ne peuvent pas être modifiés (`23000`), y compris pour une carte sans aucun mouvement.
13. **Contraintes de `Terminals` :** `IX_Terminals_Code` et `IX_Terminals_TokenHash` (`UNIQUE`), `CK_Terminals_Code`, `CK_Terminals_TokenHash` (`^[0-9A-F]{64}$`), `CK_Terminals_ExpiresAfterCreation`, `CK_Terminals_RevocationConsistency` (statut et champs de révocation cohérents). Trigger `trg_protect_terminal_identity` : révocation irréversible et colonnes d'identité (`OrganizationId`, `Code`, `TokenHash`, `ExpiresAt`, `CreatedAt`, `CreatedBy`) immuables ; `trg_prevent_terminal_delete` / `trg_prevent_terminal_truncate` : une borne se révoque, elle ne se supprime pas.
14. **`TerminalAuditLogs` append-only :** `CK_TerminalAuditLogs_Action`, `CK_TerminalAuditLogs_RevocationReason` et triggers `trg_protect_terminal_audit_logs` / `trg_protect_terminal_audit_logs_truncate` (même modèle que `CardAuditLogs`).
15. **Tables de réception des lots hors ligne (Lot 6A.1) :** `EdgePassages`, `EdgeAnomalies` et `EdgeBatches` sont *append-only* (`prevent_edge_sync_tampering()`, triggers `trg_protect_edge_passages[_truncate]`, `trg_protect_edge_anomalies[_truncate]`, `trg_protect_edge_batches[_truncate]`). `IX_EdgeBatches_TerminalId_BatchId` (`UNIQUE`) rend un lot rejouable ; `IX_EdgePassages_ValidationId` (`UNIQUE`) lie chaque passage à une seule ligne `Validations` ; `CK_EdgePassages_Proof` impose la preuve carte (compteur, MAC, version de clé) exactement sur les écritures confirmées ; `FK_EdgePassages_Cards_CardId_OrganizationId` interdit un passage rattaché à une carte d'une autre organisation ; `CK_EdgeAnomalies_Type` borne les types d'anomalie.
16. **Règlement des passages remontés (Lot 6A.2) :** `EdgeSettlements` est *append-only* (triggers `trg_protect_edge_settlements[_truncate]`, même fonction `prevent_edge_sync_tampering()`). `IX_EdgeSettlements_EdgePassageId` (`UNIQUE`) : un passage n'est réglé qu'une fois ; `IX_EdgeSettlements_CardId_Counter_Passage` (`UNIQUE` filtré sur `POSTED` et `LATE_AFTER_GAP`) : un compteur de carte n'est porté que par un passage ; `IX_EdgeSettlements_CardId_Counter_Gap` (`UNIQUE` filtré sur `GAP_CLOSED`) : un trou n'est comblé qu'une fois ; `CK_EdgeSettlements_Shape` : un trou comblé porte sa plage et aucun passage ; `FK_EdgeSettlements_Cards_CardId_OrganizationId` : même organisation que la carte. `CK_WalletLedgerEntries_EntryType` accepte `ACTION_CREDIT` et `RECONCILIATION_ADJUSTMENT`.
17. **Référentiel du réseau (lot 7.1a) :** `NetworkLines`, `NetworkLineVersions`, `NetworkSections` et `PublicHolidayEvents` sont en ajout seul (fonction `prevent_referential_tampering()`, triggers `trg_protect_network_lines[_truncate]`, `trg_protect_network_line_versions[_truncate]`, `trg_protect_network_sections[_truncate]`, `trg_protect_public_holiday_events[_truncate]`) : une correction est une nouvelle version, jamais une réécriture, et aucune colonne n'entre dans `v_column_updates`. `IX_NetworkLines_OrganizationId_Code` (`UNIQUE`) : un code de ligne par organisation ; `IX_NetworkLineVersions_LineId_Version` (`UNIQUE`) : numéros de version continus, deux publications sur la même version de base ne passent pas toutes les deux ; `IX_NetworkSections_LineVersionId_Code` et `IX_NetworkSections_LineVersionId_Position` (`UNIQUE`) ; `CK_NetworkLines_Code` et `CK_NetworkSections_Code` (`^[A-Z0-9][A-Z0-9-]{0,15}$`), `CK_NetworkLineVersions_Status` (`ACTIVE`, `INACTIVE`), `CK_PublicHolidayEvents_Action` (`ADDED`, `REMOVED`), `CK_PublicHolidayEvents_MovedFrom` ; clés étrangères composites `(Id, OrganizationId)` : une version ou une section reste dans l'organisation de sa ligne.
18. **Catalogue (lot 7.1b) :** `Profiles`, `ProfileVersions`, `Products`, `ProductSections`, `PriceGrids` et `PriceGridEntries` sont en ajout seul (même fonction `prevent_referential_tampering()`, triggers `trg_protect_profiles[_truncate]`, `trg_protect_profile_versions[_truncate]`, `trg_protect_products[_truncate]`, `trg_protect_product_sections[_truncate]`, `trg_protect_price_grids[_truncate]`, `trg_protect_price_grid_entries[_truncate]`) : un prix n'est jamais modifié, une nouvelle grille le remplace à partir de sa date d'effet ; aucune colonne n'entre dans `v_column_updates`. `IX_Profiles_OrganizationId_Code`, `IX_Products_OrganizationId_Code`, `IX_ProfileVersions_ProfileId_Version`, `IX_PriceGrids_OrganizationId_Version`, `IX_ProductSections_ProductId_LineCode_SectionCode` et `IX_PriceGridEntries_PriceGridId_ProductId_ProfileId` (`UNIQUE`) ; `CK_Profiles_Nature`, `CK_ProfileVersions_Status`, `CK_ProfileVersions_EndOfYear` (les deux champs ou aucun, jour existant chaque année, jamais le 29 février), `CK_Products_Duration` (7, 30, 182, 365), `CK_Products_Variant`, `CK_PriceGrids_NewCardFee` et `CK_PriceGridEntries_Price` (0 à 1 000 000 millimes) ; clés étrangères composites `(Id, OrganizationId)` : une version, une section de produit ou un prix reste dans l'organisation de son profil, de son produit et de sa grille.
19. **Porteurs et justificatifs (lot 7.1c) :** `HolderProofWithdrawals` et `HolderAuditLogs` sont en ajout seul (fonction `prevent_holder_journal_tampering()`). `Holders` et `HolderProofs` sont les seules tables où le runtime modifie des colonnes en dehors des cartes et des bornes, pour la rectification et l'effacement que la loi impose (§16, risque 14) : `Holders.LastName`, `FirstName`, `BirthDate`, `IdentityRevision`, `ErasedAt`, `ErasedBy` et `HolderProofs.DocumentReference`, `Issuer` (listées dans `v_column_updates`). Les triggers `protect_holder_identity()` et `protect_holder_proofs()` encadrent ces modifications : colonnes d'identité immuables, révision augmentée de 1 exactement, plus aucun changement après l'effacement, référence et émetteur d'un justificatif seulement effacés et seulement pour un porteur effacé, aucun justificatif ajouté à un porteur effacé, aucun `DELETE` ni `TRUNCATE`. `CK_Holders_Erasure` (effacé si et seulement si l'identité est vide), `CK_HolderAuditLogs_ReasonCode` (codes fermés), `CK_HolderAuditLogs_ChangedFields` (noms de champs, jamais de valeurs) ; `IX_Holders_OrganizationId_RequestId` et `IX_HolderProofs_OrganizationId_RequestId` (`UNIQUE`, idempotence) ; clés étrangères composites `(Id, OrganizationId)`.
20. **Vente au guichet (lot 7.2a) :** `Sales`, `SaleBatches`, `SaleAnomalies` et `CardHolders` sont en ajout seul (fonction `prevent_sales_tampering()`, triggers ligne et `TRUNCATE`), droits `SELECT, INSERT` seulement, aucune colonne dans `v_column_updates`. `protect_terminal_identity()` protège aussi `Terminals.EquipmentType` et `JournalPublicKey` (remplacée par `CREATE OR REPLACE`, jamais désactivée). Index uniques `(CounterId, SaleNumber)`, `(CounterId, BatchId)`, `CardHolders.CardId` (un porteur par carte), `EdgeSettlements.SaleId` (une vente réglée une fois) et `IX_EdgeAnomalies_ContractWithoutSale` (une anomalie par vente citée). Contraintes `CHECK` sur le type, le résultat, le montant (0 à 1 000 000 millimes), les empreintes et la signature en hexadécimal majuscule, la forme d'une écriture carte, d'un contrat et d'une reconstitution ; clés étrangères composites `(Id, OrganizationId)` vers le guichet, la carte, le porteur, le justificatif et la vente d'origine.
21. **Portée réelle des triggers :** ils bloquent l'erreur applicative et l'accident, y compris via le rôle de migration ; ils **ne protègent pas** contre un superutilisateur ou le propriétaire de la table, qui peut `ALTER TABLE ... DISABLE TRIGGER`. Contre un administrateur malveillant, seule une copie externe immuable (WORM / SIEM) fait foi (§9.2, §16).

### 7.3 Historique des 14 migrations EF Core ([`src/Janus.Api/Migrations/`](src/Janus.Api/Migrations/))

| # | Migration | Rôle |
| :---: | :--- | :--- |
| **1** | `20261015151954_InitialCreate` | Création des tables `Cards` et `Validations` et des index uniques `IX_Cards_Uid` et `IX_Validations_TerminalId_EventId`. |
| **2** | `20261015155513_AddFareTransactionsAndBalance` | Ajout de `Cards.BalanceMillimes` et création de la table `FareTransactions` avec clé étrangère `Restrict` et index unique `(TerminalId, EventId)`. |
| **3** | `20261015165352_AddCardAuditLogs` | Création de la table `CardAuditLogs` et de l'index `IX_CardAuditLogs_CardUid`. |
| **4** | `20261016151210_AddAntiPassbackIndexOnValidations` | Création de l'index composite `IX_Validations_TerminalId_CardUid_Decision_ReceivedAt` pour les requêtes de fenêtre Anti-Passback. |
| **5** | `20261016182125_AddCheckConstraintBalanceNonNegative` | Ajout de la contrainte `CK_Cards_BalanceMillimes_NonNegative` (`"BalanceMillimes" >= 0`). |
| **6** | `20261019215017_AddCardAuditLogsProtectionTrigger` | Création de la fonction PL/pgSQL `prevent_card_audit_logs_tampering()` et des deux triggers `BEFORE UPDATE OR DELETE` et `BEFORE TRUNCATE` sur `CardAuditLogs` (sans mot de passe ni création de rôle codés en dur). |
| **7** | `20261127110313_AddWalletLedger` | Création du journal comptable `WalletLedgerEntries` (contraintes `CHECK`, index unique `IdempotencyKey`), reprise des soldes existants en écritures `OPENING_BALANCE`, triggers *append-only* `prevent_wallet_ledger_tampering()` et droits `SELECT, INSERT` du rôle runtime. |
| **8** | `20261127150344_AddOrganizationsAndTerminals` | Lot 5A : `Organizations` (insertion de `DEMO-TRANSIT` à Id fixe 1, séquence repositionnée), `Terminals`, `TerminalAuditLogs`. Rattachement des données existantes **sans aucun `UPDATE`** : `ADD COLUMN "OrganizationId" integer NOT NULL DEFAULT 1` (valeur stockée au catalogue par PostgreSQL ≥ 11 : pas de réécriture de table, aucun trigger de ligne déclenché, les triggers *append-only* ne sont jamais désactivés) puis `DROP DEFAULT`. Clés étrangères composites, triggers d'identité, droits par colonne du rôle runtime. |
| **9** | `20261208114038_AddEdgeBatchReception` | Lot 6A.1 : `EdgePassages` (une ligne par passage remonté, liée à sa ligne `Validations`, clé étrangère composite vers la carte de la même organisation, contraintes `CHECK` sur les codes du contrat et sur la preuve d'une écriture confirmée), `EdgeAnomalies` (`CHECK` sur les types de l'ADR-009 §5) et `EdgeBatches` (index unique `(TerminalId, BatchId)`). Les trois tables sont *append-only* : droits `SELECT, INSERT` du rôle runtime et triggers `prevent_edge_sync_tampering()` contre `UPDATE`, `DELETE` et `TRUNCATE`. |
| **10** | `20261208124055_AddEdgeSettlement` | Lot 6A.2 : `EdgeSettlements` (un règlement par écriture carte, trou comblé ou passage en retard ; index uniques filtrés sur le compteur, clé étrangère composite vers la carte de la même organisation), *append-only* (droits `SELECT, INSERT` du rôle runtime et triggers) ; nouveaux types de journal `ACTION_CREDIT` et `RECONCILIATION_ADJUSTMENT` (`CK_WalletLedgerEntries_EntryType`) ; index `(Type, Id)` et `(CardUid, Id)` de `EdgeAnomalies` pour `GET /api/edge-anomalies`. |
| **11** | `20261209165156_EdgePassagesContractV2` | Lot 7.0b ([ADR-010 §7.1 et §10.1](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : contrat v2 des passages remontés. `EdgePassages.FormatVersion` ajoutée avec `DEFAULT 1` (les lignes existantes sont marquées v1 sans réécriture, aucun `UPDATE`, aucun trigger désactivé) puis `DROP DEFAULT` ; colonnes v2 nullables (`ContractSaleEquipmentId`, `ContractSaleNumber`, `SectionId`, `SectionSource`, `ServiceDay`, `ReportedServiceDay`), zone devenue nullable ; une contrainte par version (`CK_EdgePassages_V1`, `CK_EdgePassages_V2` : pas de zone, ni montant, ni action en v2, contrat présent si et seulement si le passage est accepté) ; `CK_EdgeAnomalies_Type` étendue à `CARD_DATA_INVALID`, `SERVICE_DAY_MISMATCH`, `SECTION_DEFAULTED` (types historiques conservés). |
| **12** | `20261209183243_AddNetworkReferential` | Lot 7.1a ([ADR-010 §2.2, §2.4 et §10.1](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : référentiel du réseau. `NetworkLines` (identité d'une ligne), `NetworkLineVersions` (nom, statut et journée d'effet, numéro continu par ligne), `NetworkSections` (sections ordonnées d'une version, la première est la section par défaut) et `PublicHolidayEvents` (journal des jours fériés : ajout, retrait, déplacement). Tables neuves, en ajout seul (triggers `prevent_referential_tampering()`, droits `SELECT, INSERT` du rôle runtime), clés étrangères composites vers l'organisation. |
| **13** | `20261209192032_AddCatalogAndPrices` | Lot 7.1b ([ADR-010 §2.2, §2.5 et §2.7](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : catalogue. `Profiles` et `ProfileVersions` (profils en versions datées), `Products` et `ProductSections` (produits immuables et leur périmètre), `PriceGrids` et `PriceGridEntries` (grilles de prix versionnées, frais de nouvelle carte). Tables neuves, en ajout seul (triggers sur la fonction `prevent_referential_tampering()` du lot 7.1a, droits `SELECT, INSERT` du rôle runtime), clés étrangères composites vers l'organisation. Le `Down` retire seulement les triggers et les tables. |
| **14** | `20261211121456_AddHoldersAndProofs` | Lot 7.1c ([ADR-010 §2.5](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : porteurs et justificatifs. `Holders`, `HolderProofs`, `HolderProofWithdrawals` et `HolderAuditLogs` ; index de recherche `lower("LastName")` partiel (porteurs non effacés) ; triggers `protect_holder_identity()`, `protect_holder_proofs()` et `prevent_holder_journal_tampering()` ; droits `SELECT, INSERT` du rôle runtime et `UPDATE` des seules colonnes de rectification et d'effacement. Tables neuves : aucune donnée existante n'est modifiée. Le `Down` retire les triggers, les fonctions, l'index et les tables. |
| **15** | `20261211140853_AddCountersAndSales` | Lot 7.2a ([ADR-010 §6](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : `Terminals.EquipmentType` ajouté avec `DEFAULT 'TERMINAL'` puis `DROP DEFAULT` (aucun `UPDATE`), `Terminals.JournalPublicKey` ; tables `Sales`, `SaleBatches`, `SaleAnomalies`, `CardHolders` ; `EdgeSettlements.SaleId` (colonne nulle, historique inchangé) ; index unique partiel `IX_EdgeAnomalies_ContractWithoutSale` ; fonction `prevent_sales_tampering()` et ses triggers ; `protect_terminal_identity()` remplacée par `CREATE OR REPLACE`. Aucun trigger désactivé. Le `Down` retire les triggers, la fonction et les tables et rétablit la fonction d'identité précédente. |

### 7.4 Cycle d'exécution des migrations (`db-migrator` vs `api`)
En déploiement Docker Compose ([`compose.yaml`](compose.yaml)) :
1. Le conteneur `db` démarre et passe sa sonde `pg_isready`. Lors de la toute première création du volume, PostgreSQL exécute `/docker-entrypoint-initdb.d/01-init-postgres-least-privilege.sh`.
2. Le conteneur one-shot **`db-migrator`** démarre avec `Database__MigrateOnly="true"`, `Database__SkipMigration="false"` et détient seul `ConnectionStrings__MigrationDb` (compte propriétaire `janus_app`). Il exécute `migrationDb.Database.MigrateAsync()` puis [`PostgresLeastPrivilegeProvisioner.EnsureProvisionedAsync()`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), sème les 2 cartes de démonstration si et seulement si `ASPNETCORE_ENVIRONMENT=Development` et `Cards` est vide, puis s'arrête proprement avec le code **`0`** (ou **`1`** en cas d'erreur fatale telle que `28P01`, sans boucle de 30 tentatives).
3. Le conteneur **`api`** (qui dépend de `db-migrator` avec `condition: service_completed_successfully`) démarre avec `Database__SkipMigration="true"` et reçoit uniquement `ConnectionStrings__JanusDb` (`janus_runtime`). Un redémarrage de `api` ne relance pas les migrations.

---

## 8. Garanties transactionnelles et financières

### 8.1 Arithmétique entière et verrouillage pessimiste
- **Zéro virgule flottante :** tous les soldes (`BalanceMillimes`), tarifs (`Fare:AmountMillimes`) et montants débités (`AmountMillimes`) sont représentés par des entiers signés 32 bits (`int`) en millimes (et `long` pour les agrégats globaux).
- **Verrouillage pessimiste (`SELECT ... FOR UPDATE`) :** dans `POST /api/validations` ([`ValidationEndpoints.cs`](src/Janus.Api/Features/Validations/ValidationEndpoints.cs)), `PUT /api/cards/{uid}` ([`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs)) et `POST /api/cards/{uid}/credits` ([`WalletEndpoints.cs`](src/Janus.Api/Features/Wallet/WalletEndpoints.cs)), la carte cible est lue via :
  ```csharp
  var card = await db.Cards.FromSqlInterpolated($"SELECT * FROM \"Cards\" WHERE \"Uid\" = {uid} FOR UPDATE").SingleOrDefaultAsync();
  ```
  Toute transaction concurrente visant le même `Uid` est bloquée au niveau de PostgreSQL jusqu'à la fin (`COMMIT` ou `ROLLBACK`) de la transaction détentrice du verrou.
- **Règles métier pures :** les décisions (`ValidationPolicy.Decide`, `CreditPolicy`, et depuis le lot 6.0a la règle hors ligne `OfflineValidationPolicy.Decide` de l'[ADR-009](docs/adr/ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md), pas encore branchée sur l'API) et les invariants de solde (`TransitCard.Debit` / `Credit`, qui lèvent une exception si le solde deviendrait négatif ou dépasserait la capacité d'un `int`) sont dans [`src/Janus.Domain/`](src/Janus.Domain/), sans dépendance d'infrastructure, et couverts par les tests unitaires de [`tests/Janus.Domain.Tests/`](tests/Janus.Domain.Tests/).

### 8.2 Timeouts transactionnels bornés
Au début de chaque transaction d'écriture, le [`FinancialTransactionRunner`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs) appelle [`PostgresTransactions.ApplyTimeoutsAsync`](src/Janus.Api/Infrastructure/Persistence/PostgresTransactions.cs), qui applique :
```sql
SET LOCAL lock_timeout = '5000ms';
SET LOCAL statement_timeout = '10000ms';
```
Par ailleurs, `UseNpgsql` configure `CommandTimeout(10)` (configurable via `Database:CommandTimeoutSeconds`). Cela empêche l'épuisement du pool de connexions Npgsql en cas de contention prolongée.

### 8.3 Idempotence et rôle exact de `PayloadHash`
- Chaque événement de validation est identifié par le couple `(TerminalId, EventId)`.
- L'empreinte `PayloadHash` est le condensat `SHA256` hexadécimal de la sérialisation JSON canonique `{"eventId", "cardUid", "occurredAt", "eventType"}`.
> [!IMPORTANT]
> **Nature cryptographique de `PayloadHash` :** `PayloadHash` est une **empreinte d'intégrité et de comparaison d'idempotence**, et **non** une signature cryptographique ni une preuve d'authenticité de l'émetteur (qui relève de l'authentification Bearer et, dans un système matériel complet, d'un MAC/signature généré par un module SAM). Son rôle est de détecter si un même `EventId` est réutilisé avec des paramètres différents (`409 Conflict`).

### 8.4 Matrice de traitement des erreurs SQL et réconciliation post-COMMIT en nouveau scope DI

Les trois écritures financières (`POST /api/validations`, `PUT /api/cards/{uid}`, `POST /api/cards/{uid}/credits`) déclarent chacune une `FinancialOperation` (`ExecuteAsync`, `FindCommittedAsync`, `ReconcileAmbiguousCommitAsync`) exécutée par l'unique boucle de résilience [`FinancialTransactionRunner.ExecuteAsync`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs). Chaque tentative s'exécute dans un **nouveau scope DI** (`scopeFactory.CreateAsyncScope()`). Le runner distingue strictement les situations suivantes :

| Situation / SQLSTATE | Cause | Comportement implémenté | Compteur `janus_db_transaction_events_total` |
| :--- | :--- | :--- | :--- |
| **Situation 1 — Conflit d'unicité pré-commit (`23505` / `DbUpdateException` avant `CommitAsync`)** | Sur `POST /api/validations` : deux requêtes concurrentes ont soumis le même `(TerminalId, EventId)`.<br>Sur `PUT /api/cards/{uid}` : deux requêtes concurrentes ont créé simultanément la même nouvelle carte (`FinancialAttempt.RetryOnceOnUniqueViolation`, positionné par l'opération quand la carte n'existe pas, et première tentative uniquement).<br>Sur `POST /api/cards/{uid}/credits` : deux requêtes concurrentes ont soumis le même `operationId` (index unique `IdempotencyKey`). | • **Validation et crédit (`IsIdempotencyRace`) :** `Rollback`, ouverture d'un **nouveau scope DI**, relecture de l'opération gagnante par `FindCommittedAsync` et renvoi de la réponse idempotente (`200 duplicate=true` ou `409 Conflict`).<br>• **Card Upsert :** `Rollback`, reprise unique (première tentative) dans un **nouveau scope DI** qui verrouille la carte nouvellement créée (`FOR UPDATE`) et enregistre la seconde requête comme `ADMIN_CARD_UPDATED` avec `PreviousBalanceMillimes` exact. | `outcome="conflict_recovered"` |
| **Situation 1bis — Conflit transitoire (`40001` sérialisation / `40P01` deadlock)** | Conflit transactionnel transitoire PostgreSQL avant commit. | `Rollback`, attente exponentielle courte (`15ms * (attempt + 1)`) et reprise de la transaction complète dans un **nouveau scope DI** (maximum `FinancialTransactionRunner.MaxTransientRetries = 2` reprises, sinon `503 Service Unavailable`). | `outcome="transient_retry"` |
| **Situation 1ter — Timeout de verrou ou de requête (`55P03` / `57014`)** | La ligne `Cards` est verrouillée au-delà de `lock_timeout` (`5000ms`) ou la requête dépasse `statement_timeout` (`10000ms`). | `Rollback`, **aucun retry automatique** (pour ne pas aggraver la contention), retour immédiat `503 Service Unavailable` (`{"error": "database_busy"}`) invitant le terminal à rejouer avec le même `eventId`. | `outcome="lock_timeout"` |
| **Situation 2 — Échec pendant ou après `tx.CommitAsync()` (`commitAttempted == true`)** | Coupure ou exception survenant alors que `CommitAsync()` a été invoqué : l'état du `DbContext` courant est corrompu et le résultat du `COMMIT` est **ambigu**. | **Aucun retry financier aveugle.** Le runner ouvre un **nouveau scope DI indépendant** (`reconcileScope = scopeFactory.CreateAsyncScope()`) sur une connexion saine et appelle `ReconcileAmbiguousCommitAsync` de l'opération (pour une validation : recherche dans `Validations` par `(TerminalId, EventId)` ; pour un crédit : recherche de l'écriture `credit:{operationId}`) :<br>• Si l'événement est trouvé et `PayloadHash` concorde : restitue `200 OK` (`duplicate=true`) avec le solde relu sans nouveau débit.<br>• Si l'événement est trouvé mais `PayloadHash` diffère : restitue `409 Conflict`.<br>• Si la requête de réconciliation elle-même échoue : renvoie `503 Service Unavailable` (`database_unavailable`) sans retry.<br>• Si l'opération est absente dans le scope sain : `Rollback` et au plus 1 reprise complète (première tentative uniquement) en nouveau scope DI, sinon `503` (`database_unavailable`). | `outcome="ambiguous_commit_recovered"` (ou `conflict_recovered` / `transient_retry`) |

> [!NOTE]
> **Portée exacte du test post-COMMIT (`Test09`) :** Le test [`Test09_Validation_WhenExceptionOccursAfterDatabaseCommit_ShouldReconcileInNewScopeWithoutDoubleDebit`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) utilise le point d'injection [`JanusTransactionCommitHook.OnAfterValidationDatabaseCommitAsync`](src/Janus.Api/Infrastructure/Persistence/JanusTransactionCommitHook.cs) pour lever une `TimeoutException` immédiatement après l'exécution effective de `await tx.CommitAsync()` dans PostgreSQL. Il valide de façon déterministe la logique de réconciliation en nouveau scope DI, mais ne simule pas une coupure de trame TCP au niveau du noyau OS pendant la réception du paquet réseau `CommandComplete(COMMIT)`.

### 8.5 Authentification de la borne et transaction financière (Lot 5A)
L'authentification de la borne (empreinte du jeton, révocation, expiration, suspension de l'organisation) est vérifiée par le gestionnaire d'authentification, **avant** l'ouverture de la transaction financière, et sans cache. Conséquences :
- toute requête **authentifiée après le COMMIT d'une révocation** est refusée (`401 revoked_token`) — vérifié par `CON01` sous charge concurrente ;
- une requête authentifiée **juste avant** la révocation peut encore aboutir (débit inclus) : la fenêtre est bornée par la durée d'une requête. Fermer cette fenêtre imposerait de relire la borne sous verrou dans chaque transaction de validation ; ce n'est pas fait en 5A (coût sur le chemin critique), le risque est consigné en §16.


### 8.6 Règlement des passages remontés : suite des compteurs de la carte (lots 6A.2 et 7.0b)
Depuis le lot 7.0b ([ADR-010 §10.1](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)), le règlement ne déplace plus d'argent : il suit seulement la suite des compteurs de transaction de chaque carte, pour détecter les passages perdus, clonés ou rejoués. Le calcul est une fonction pure, [`EdgeSettlementPlanner`](src/Janus.Domain/EdgeSync/EdgeSettlementPlanner.cs) ; [`EdgeSettlementService`](src/Janus.Api/Features/EdgeSync/EdgeSettlementService.cs) charge et écrit, une transaction par carte sous `FinancialTransactionRunner`.
- **Quand :** à la fin de chaque lot, pour les cartes touchées, puis par une tâche périodique (`EdgeSettlement__SweepIntervalMinutes`, 60 min) qui comble les trous arrivés à échéance et rattrape un règlement interrompu. Un échec de règlement ne fait jamais échouer le lot.
- **Quoi :** seules les écritures confirmées, au sceau valide, d'une carte connue. Elles se règlent dans l'ordre du compteur de la carte, à partir de 0 : une carte émise a son compteur à 0, sa première écriture porte 1 (T11). Chaque pas écrit une ligne `EdgeSettlements` (`POSTED`), sans montant : débit, crédit et ajustement à 0, aucun motif, solde avant = solde après = solde courant de la carte, recopié tel quel.
- **Aucun argent :** aucune écriture `WalletLedgerEntries`, aucune ligne `FareTransactions`, aucun ajustement ni `MIRROR_MISMATCH`. Le solde de la carte et le journal ne sont jamais modifiés par le règlement, même pendant un crédit en ligne concurrent (`Settle14`).
- **Trou de compteur :** l'écriture suivante attend 7 jours depuis la réception du premier passage arrivé au-delà du trou, puis le trou est comblé (`GAP_CLOSED`, anomalie `CARD_COUNTER_GAP`, détail `counters={de}-{à}`). Si le passage manquant arrive ensuite, il est rattaché à sa place (`LATE_AFTER_GAP`), sans nouvelle anomalie.
- **Compteur en double :** une seconde écriture au même compteur (carte clonée avec ses clés) n'est pas réglée : `REWIND_NOT_POSTED` et `CARD_COUNTER_REWIND` (`detectedBy=platform`), quel que soit l'ordre d'arrivée des lots.
- **Ordre d'arrivée libre :** des lots de plusieurs bornes arrivent dans n'importe quel ordre ; un passage au-delà d'un compteur manquant attend, sans anomalie, puis la suite se règle d'un bloc à l'arrivée du manquant (`Settle15` : compteurs 1 et 2 sur une borne, 3 sur une autre, lot de la seconde reçu d'abord ; aucun faux trou après 8 jours).
- **Concurrence :** la carte est verrouillée par `SELECT … FOR NO KEY UPDATE`, et la suite est relue après le verrou. Deux lots de la même carte reçus en même temps par deux bornes se règlent l'un après l'autre. Ce verrou ne bloque pas l'enregistrement concurrent des passages (clé étrangère, verrou `KEY SHARE`). Les index uniques de `EdgeSettlements` servent de second filet.
- **Historique :** les règlements du lot 6A.2 (montants, ajustements, motifs `EdgeAdjustmentReasons`) restent en base, intacts et lisibles ; `SUM(WalletLedgerEntries.AmountMillimes) == Cards.BalanceMillimes` reste vrai (vérifié par chaque test de `EdgeSettlementTests` et par le test de migration `MIG7B`).
---

## 9. Sécurité et modèle de confiance

### 9.1 Mesures de sécurité vérifiées dans le dépôt
1. **Validation stricte de la configuration en environnement hors-`Development` (`Production` / `Staging`) :**
   - Au démarrage ([`StartupConfigurationValidator.cs`](src/Janus.Api/Configuration/StartupConfigurationValidator.cs)), si `!app.Environment.IsDevelopment()`, l'API refuse de démarrer (`InvalidOperationException`) si `AdminAuth:DemoToken` ou `MetricsAuth:ScrapeToken` est manquant, comporte moins de `16` caractères, correspond à une valeur de démonstration connue ou est dupliqué. Depuis le Lot 5A, `TerminalAuth:*` n'est plus utilisé hors Development (les bornes s'authentifient par des jetons enrôlés en base) ; en Development, ces jetons servent uniquement à enrôler `TERMINAL-DEMO-01/02` au démarrage de l'API. `Terminals:TokenLifetimeDays` doit être un entier entre 1 et 3650.
   - [`PostgresLeastPrivilegeProvisioner.ValidateProductionDatabaseConfiguration`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs) et [`scripts/init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh) refusent le démarrage si `ConnectionStrings:JanusDb` ou `ConnectionStrings:MigrationDb` utilise le superutilisateur `postgres`, utilise le même rôle pour la migration et le runtime, possède un mot de passe de moins de `12` caractères, ou utilise un mot de passe de développement (`local-dev-db-password-change-me`, `local-dev-runtime-password-change-me`, `change_me_runtime_only`, `postgres`, `password`, `admin`, `change-me`, `change_me`, ou toute chaîne contenant `change-me` / `change_me`).
2. **Séparation des rôles PostgreSQL et moindre privilège (`janus_app` vs `janus_runtime`) :**
   - `janus_app` est le rôle de migration utilisé uniquement par `db-migrator`.
   - `janus_runtime` est créé/maintenu avec `LOGIN NOINHERIT NOCREATEDB NOCREATEROLE NOSUPERUSER NOBYPASSRLS NOREPLICATION`.
   - `PUBLIC` se voit révoquer `ALL` sur la base, le schéma `public`, les tables et les séquences.
   - Droits effectifs de `janus_runtime`, calculés **par règle** sur toutes les tables du schéma `public` (boucle sur `pg_class` dans [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs) et [`init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh), liste d'exceptions **par colonne** `v_column_updates`, Lot 5A) :
     - **Aucune table n'a d'`UPDATE` global.** `Cards` : `SELECT, INSERT` + `UPDATE` sur `Status`, `Label`, `BalanceMillimes` uniquement (`Uid` et `OrganizationId` immuables) ; `Terminals` : `SELECT, INSERT` + `UPDATE` sur `Status`, `RevokedAt`, `RevokedBy`, `RevocationReason` uniquement (jamais `TokenHash`, `Code`, `OrganizationId`, `ExpiresAt`) ;
     - `Organizations`, `TerminalAuditLogs` : `SELECT, INSERT` uniquement (Lot 5A ; pas de suspension par le runtime avant le Lot 5B) ;
     - `Validations`, `FareTransactions`, `CardAuditLogs`, `WalletLedgerEntries` : `SELECT, INSERT` uniquement (aucun `UPDATE`, `DELETE` ni `TRUNCATE`) ; le journal comptable ne peut donc être qu'alimenté, jamais réécrit, par l'API ;
     - `__EFMigrationsHistory` : **aucun droit** (`REVOKE ALL`) ;
     - Séquences `*_Id_seq` : `USAGE, SELECT`.
3. **Protection du mot de passe runtime lors du provisionnement SQL :**
   - Le mot de passe de `janus_runtime` n'est jamais concaténé en clair dans une chaîne C# SQL : il est transmis par paramètre `NpgsqlParameter` à `set_config('janus.runtime_password', @runtimePass, true)` (portée locale à la transaction), lu par `current_setting('janus.runtime_password', true)` dans le bloc `DO $$`, puis immédiatement effacé via `PERFORM set_config('janus.runtime_password', '', true);`.
   - Un bloc `DO $$ BEGIN EXECUTE 'SET LOCAL log_statement = ''none'''; EXECUTE 'SET LOCAL log_min_duration_statement = -1'; EXCEPTION WHEN insufficient_privilege THEN NULL; END $$;` réduit l'exposition dans les journaux PostgreSQL lorsque le provisionnement s'exécute sous un compte superutilisateur.
4. **Masquage des erreurs internes (`JANUS-SEC-009`) :** le middleware global `UseExceptionHandler` intercepte toute exception non gérée et retourne une réponse générique `500` (`{"error": "internal_error", "message": "An unexpected error occurred.", "traceId": "..."}`) sans exposer de pile d'appels ni de chaîne de connexion.
5. **En-têtes HTTP de sécurité Nginx (`JANUS-SEC-016`) :** [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf) applique `server_tokens off`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy: camera=(), microphone=(), geolocation=()` et une `Content-Security-Policy` restrictive.

### 9.2 Limites du modèle de confiance actuel
- **Privilèges de `janus_app` dans le conteneur `postgres:18` :** l'image officielle `postgres:18` attribue l'attribut `SUPERUSER` à l'utilisateur initial défini par `POSTGRES_USER` (`janus_app`). Bien que `janus_app` soit désormais confiné au conteneur one-shot `db-migrator` et absent du conteneur `api`, dans un déploiement de production sur PostgreSQL géré, le compte de migration devrait être un rôle propriétaire de schéma (`NOLOGIN` ou `NOSUPERUSER`) distinct du superutilisateur de l'instance.
- **Limites des triggers (`CardAuditLogs`, `WalletLedgerEntries`, `TerminalAuditLogs`, identité des `Cards` et `Terminals`) :** les triggers (par exemple `trg_protect_card_audit_logs` et `trg_protect_card_audit_logs_truncate`) bloquent toute altération issue de `janus_runtime` ou d'opérations DML accidentelles, mais un superutilisateur PostgreSQL ou le propriétaire de la table peut exécuter `DROP TRIGGER` ou `ALTER TABLE ... DISABLE TRIGGER`. Une immuabilité légale exige l'export en temps réel des journaux vers un puits externe WORM / SIEM.
- **Limites de `SET LOCAL log_statement = 'none'` :** dans PostgreSQL, `log_statement` et `log_min_duration_statement` sont des paramètres de catégorie `SUSET`. L'instruction prend effet lorsque le rôle de migration est superutilisateur, mais est ignorée (`insufficient_privilege`) sous un rôle propriétaire non-superutilisateur et ne désactive pas d'éventuelles extensions d'audit externes telles que `pgaudit`.
- **Absence de TLS/HTTPS et de HSTS en local :** les services écoutent en HTTP (`:4280`, `:5080`). L'en-tête `Strict-Transport-Security` (HSTS) n'est pas activé car un navigateur ignore HSTS sur HTTP. En production, une terminaison TLS 1.2/1.3 (avec certificats gérés hors dépôt) et l'en-tête HSTS sont indispensables.

---

## 10. Configuration et variables d'environnement

### 10.1 Tableau complet des variables d'environnement
Sources vérifiées : [`.env.example`](.env.example), [`compose.yaml`](compose.yaml), [`src/Janus.Api/Configuration/`](src/Janus.Api/Configuration/), [`src/Janus.Api/Features/`](src/Janus.Api/Features/) et [`scripts/init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh).

| Variable d'environnement (`.env` / Compose) | Clé ASP.NET Core correspondante | Service(s) consommateur(s) | Obligatoire | Valeur d'exemple fictive (Développement) | Règles et validations en `Production` |
| :--- | :--- | :--- | :---: | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | — | `db`, `db-migrator`, `api` | Oui | `Development` | Si $\neq$ `Development`, active toutes les validations strictes de secrets et désactive le seed démo et `/test-fault/*`. |
| `POSTGRES_DB` | *(dans `ConnectionStrings__*`)* | `db`, `db-migrator`, `api` | Oui | `janus_db` | Doit être non vide et identique entre `JanusDb` et `MigrationDb`. |
| `POSTGRES_USER` | *(dans `ConnectionStrings__MigrationDb`)* | `db`, `db-migrator` | Oui | `janus_app` | Doit être distinct de `POSTGRES_RUNTIME_USER`. |
| `POSTGRES_PASSWORD` | *(dans `ConnectionStrings__MigrationDb`)* | `db`, `db-migrator` | Oui | `<REMPLACER_MOT_DE_PASSE_MIGRATION_DEV>` | Longueur $\ge 12$, interdit tout placeholder connu ou contenant `change-me` / `change_me`. |
| `POSTGRES_RUNTIME_USER` | *(dans `ConnectionStrings__JanusDb`)* | `db`, `db-migrator`, `api` | Oui | `janus_runtime` | Interdit d'utiliser `postgres` ou le même compte que `POSTGRES_USER`. |
| `POSTGRES_RUNTIME_PASSWORD` | *(dans `ConnectionStrings__JanusDb`)* | `db`, `db-migrator`, `api` | Oui | `<REMPLACER_MOT_DE_PASSE_RUNTIME_DEV>` | Longueur $\ge 12$, interdit tout placeholder connu (`change_me_runtime_only`, `*change-me*`, `*change_me*`). |
| — *(injecté par Compose)* | `Database__MigrateOnly` (`Database:MigrateOnly`) | `db-migrator` | Oui (`db-migrator`) | `"true"` | Ne peut pas être `true` si `Database:SkipMigration` vaut `true`. Exige `ConnectionStrings:MigrationDb`. |
| `DATABASE_SKIP_MIGRATION` | `Database__SkipMigration` (`Database:SkipMigration`) | `api`, `db-migrator` | Oui | `true` (`api`), `false` (`db-migrator`) | `true` sur `api` permet de ne pas injecter `ConnectionStrings__MigrationDb` dans le conteneur `api`. |
| `DATABASE_LOCK_TIMEOUT_MS` | `Database__LockTimeoutMs` (`Database:LockTimeoutMs`) | `api` | Non | `5000` | Borné entre `50` et `60000` ms (`SET LOCAL lock_timeout`). |
| `DATABASE_STATEMENT_TIMEOUT_MS` | `Database__StatementTimeoutMs` (`Database:StatementTimeoutMs`) | `api` | Non | `10000` | Borné entre `100` et `120000` ms (`SET LOCAL statement_timeout`). |
| `DATABASE_COMMAND_TIMEOUT_SECONDS` | `Database__CommandTimeoutSeconds` (`Database:CommandTimeoutSeconds`) | `api` | Non | `10` | Borné entre `1` et `120` s (`NpgsqlDbContextOptionsBuilder.CommandTimeout`). |
| `DATABASE_MIGRATION_MAX_RETRIES` | `Database__MigrationMaxRetries` (`Database:MigrationMaxRetries`) | `db-migrator`, `api` | Non | `29` | Borné entre `0` et `60` tentatives (espacées de `2s`) uniquement sur erreurs transitoires. |
| `TERMINAL_DEMO_TOKEN` | `TerminalAuth__DemoToken` | `api` | Development uniquement | `<REMPLACER_JETON_BORNE_01_DEV>` | Lot 5A : sert uniquement à enrôler `TERMINAL-DEMO-01` au démarrage en Development (empreinte en base) ; ignoré ailleurs. Distinct des autres jetons. Le modifier après l'enrôlement : voir §11.6. |
| `TERMINAL_02_TOKEN` | `TerminalAuth__Terminal2Token` | `api` | Development uniquement | `<REMPLACER_JETON_BORNE_02_DEV>` | Idem pour `TERMINAL-DEMO-02`. |
| `TERMINAL_TOKEN_LIFETIME_DAYS` | `Terminals__TokenLifetimeDays` | `api` | Non | `365` | Durée de validité des jetons de borne enrôlés (entier 1..3650), validée au démarrage. |
| `ADMIN_DEMO_TOKEN` | `AdminAuth__DemoToken` | `api` | Oui | `<REMPLACER_JETON_ADMIN_DEV>` | Longueur $\ge 16`, distinct des 3 autres jetons, hors liste par défaut. |
| `METRICS_SCRAPE_TOKEN` | `MetricsAuth__ScrapeToken` + secret `metrics_token` | `api`, `prometheus` | Oui | `<REMPLACER_JETON_METRICS_DEV>` | Longueur $\ge 16`, distinct des 3 autres jetons, monté dans Prometheus via `/run/secrets/metrics_token`. |
| `FARE_AMOUNT_MILLIMES` | `Fare__AmountMillimes` (`Fare:AmountMillimes`) | `api` | Oui | `1500` | Entier strictement positif (`> 0`), sinon échec immédiat au démarrage de l'API (aucune valeur par défaut dans le code ; non requis par `db-migrator`). |
| `ANTIPASSBACK_ENABLED` | `AntiPassback__Enabled` | `api` | Non | `true` | Actif par défaut sauf si égal à `"false"` (insensible à la casse). |
| `ANTIPASSBACK_WINDOW_SECONDS` | `AntiPassback__WindowSeconds` | `api` | Non | `30` | Entier strictement positif (`> 0`), sinon échec immédiat au démarrage. |
| `VALIDATIONS_PERMIT_LIMIT` | `RateLimiting__ValidationsPermitLimit` | `api` | Non | `30` | Requêtes/s par borne authentifiée (burst = $2 \times$ limite). |
| `ADMIN_PERMIT_LIMIT` | `RateLimiting__AdminPermitLimit` | `api` | Non | `15` | Requêtes/s par administrateur authentifié. |
| `CARDS_READ_PERMIT_LIMIT` | `RateLimiting__CardsReadPermitLimit` | `api` | Non | `60` | Requêtes/s par identité en lecture. |
| `ANONYMOUS_PERMIT_LIMIT` | `RateLimiting__AnonymousPermitLimit` | `api` | Non | `30` | Requêtes/s par adresse IP pour les routes anonymes. |
| `CARD_SECURITY_MODE` | `CardSecurity__Mode` | `api` | Non | `Simulation` (compose) | Lot 6A.1 : clés de sceau des cartes pour vérifier les passages remontés. `Simulation` = clés de test publiques, **refusées hors `Development`** (l'API ne démarre pas) ; vide = aucune clé, `POST /api/terminals/me/validation-batches` répond `503 card_security_unavailable`. |
| `EDGE_EVENTS_PER_SECOND` / `EDGE_EVENT_BURST` | `RateLimiting__EdgeEventsPerSecond` / `RateLimiting__EdgeEventBurst` | `api` | Non | `200` / `5000` | Limiteur de la réception des lots : un jeton par événement et par borne (rafale au moins 500, la taille maximale d'un lot). |
| `EDGE_CLOCK_SKEW_TOLERANCE_SECONDS` | `EdgeSync__ClockSkewToleranceSeconds` | `api` | Non | `120` | Tolérance d'horloge des véhicules (anomalie `CLOCK_SKEW`, ADR-009 §3.2). |
| `EDGE_STALE_EVENT_DAYS` / `EDGE_COUNTER_GAP_DEADLINE_DAYS` | `EdgeSync__StaleEventDays` / `EdgeSync__CounterGapDeadlineDays` | `api` | Non | `7` / `7` | Âge d'un passage marqué `STALE_EVENT` ; attente d'un compteur de carte manquant avant de combler le trou (`CARD_COUNTER_GAP`, lot 6A.2), comptée depuis la réception du premier passage arrivé au-delà du trou. |
| `EDGE_SETTLEMENT_SWEEP_INTERVAL_MINUTES` | `EdgeSettlement__SweepIntervalMinutes` | `api` | Non | `60` | Lot 6A.2 : intervalle de la tâche périodique de règlement (trous arrivés à échéance, règlements interrompus) ; `0` la désactive. Sûre avec plusieurs instances (verrou de carte et index uniques). |
| `SERVICE_DAY_TIME_ZONE` / `SERVICE_DAY_END_TIME` | `ServiceDay__TimeZone` / `ServiceDay__EndTime` | `api` | Non | `Africa/Tunis` / `03:00` | Lot 7.0b ([ADR-010 §2.3](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : journée de service, recalculée par la plateforme pour chaque passage remonté (anomalie `SERVICE_DAY_MISMATCH` en cas d'écart). Depuis le lot 7.1a, elle fixe aussi « aujourd'hui » pour le référentiel (une modification prend effet au plus tôt le lendemain). Elle reste une variable d'environnement, propre au déploiement de chaque société, jusqu'au paquet signé du lot 7.4 (ADR-010 §10.1). Fuseau IANA présent dans l'image (sinon échec immédiat au démarrage) ; heure locale de fin `HH:mm` entre `00:00` et `06:00` (sinon échec immédiat au démarrage). Vide = valeur par défaut. |
| `TRUSTED_PROXIES` | `ReverseProxy__TrustedProxies` | `api` | Non | `172.28.0.10` | Liste d'IP séparées par virgule autorisées à fournir `X-Forwarded-For`. |
| `TRUSTED_NETWORKS` | `ReverseProxy__TrustedNetworks` | `api` | Non | *(vide)* | Liste de CIDR (ex. `172.28.0.0/24`) autorisés à fournir `X-Forwarded-For`. |
| `FRONTEND_PORT` | — | `web` | Non | `4280` | Port hôte mappé vers le port `8080` du conteneur `janus-web`. |
| `GRAFANA_ADMIN_USER` | — | `grafana` | Non | `admin` | Compte administrateur local Grafana. |
| `GRAFANA_ADMIN_PASSWORD` | — | `grafana` | Oui | `<REMPLACER_MOT_DE_PASSE_GRAFANA_DEV>` | Mot de passe administrateur Grafana. |
| `GRAFANA_ANONYMOUS_ENABLED` | — | `grafana` | Non | `false` | Conserver à `false` pour exiger une authentification sur Grafana. |

### 10.2 Exemple de configuration avec placeholders fictifs
> [!CAUTION]
> Ne commitez jamais le fichier `.env` dans Git (il est exclu via [`.gitignore`](.gitignore)). En environnement `Staging` ou `Production`, remplacez systématiquement tous les placeholders par des secrets générés aléatoirement d'au moins 16 caractères (jetons API) et 12 caractères (mots de passe SQL), sans aucune sous-chaîne `change-me` ou `change_me`.

```dotenv
ASPNETCORE_ENVIRONMENT=Development
POSTGRES_DB=janus_db
POSTGRES_USER=janus_app
POSTGRES_PASSWORD=<VOTRE_MOT_DE_PASSE_MIGRATION_FORT>
POSTGRES_RUNTIME_USER=janus_runtime
POSTGRES_RUNTIME_PASSWORD=<VOTRE_MOT_DE_PASSE_RUNTIME_FORT>
DATABASE_SKIP_MIGRATION=true
DATABASE_LOCK_TIMEOUT_MS=5000
DATABASE_STATEMENT_TIMEOUT_MS=10000
DATABASE_COMMAND_TIMEOUT_SECONDS=10
TERMINAL_DEMO_TOKEN=<VOTRE_JETON_TERMINAL_01_UNIQUE>
TERMINAL_02_TOKEN=<VOTRE_JETON_TERMINAL_02_UNIQUE>
ADMIN_DEMO_TOKEN=<VOTRE_JETON_ADMIN_UNIQUE>
METRICS_SCRAPE_TOKEN=<VOTRE_JETON_PROMETHEUS_UNIQUE>
FARE_AMOUNT_MILLIMES=1500
ANTIPASSBACK_ENABLED=true
ANTIPASSBACK_WINDOW_SECONDS=30
FRONTEND_PORT=4280
TRUSTED_PROXIES=172.28.0.10
TRUSTED_NETWORKS=
GRAFANA_ADMIN_USER=admin
GRAFANA_ADMIN_PASSWORD=<VOTRE_MOT_DE_PASSE_GRAFANA>
GRAFANA_ANONYMOUS_ENABLED=false
```

---

## 11. Installation, démarrage local et exploitation

### 11.1 Prérequis logiciels
- **Système d'exploitation :** Linux, macOS ou Windows avec WSL2.
- **Conteneurisation :** Docker Engine 24+ et Docker Compose v2.
- **Python :** Python 3.10+ (3.12 utilisé en CI) pour exécuter les tests E2E et les simulateurs.
- **Développement local hors conteneur (optionnel) :** .NET SDK `10.0.x` et Node.js `22.x` + npm.

### 11.2 Démarrage pas à pas avec Docker Compose
```bash
# 1. Se placer à la racine du dépôt
cd janus-rfid-platform

# 2. Créer le fichier .env local à partir du modèle s'il n'existe pas encore
cp -n .env.example .env

# 3. Construire et démarrer l'ensemble de la pile en arrière-plan
docker compose up --build -d

# 4. Vérifier l'état des 6 services (db-migrator doit afficher "Exited (0)")
docker compose ps -a
```

### 11.3 Vérification du service de migration et de la disponibilité de l'API
```bash
# Consulter le journal du conteneur one-shot db-migrator
docker logs janus-rfid-platform-db-migrator-1
# Sortie attendue : "Database migrations and least-privilege provisioning completed successfully (MigrateOnly mode). Exiting."

# Vérifier la sonde de vivacité (liveness) et la sonde de connectivité PostgreSQL (readiness)
curl -sf http://127.0.0.1:5080/health/live
# -> {"status":"live","service":"janus-api"}

curl -sf http://127.0.0.1:5080/health/ready
# -> {"status":"ready","service":"janus-api","database":"connected"}
```

### 11.4 Accès aux interfaces locales
- **Application Web Angular 22 (Simulateur, Dashboard, Cartes, Audit) :** `http://localhost:4280`
- **API REST (accès local direct hors Nginx) :** `http://127.0.0.1:5080`
- **Prometheus (requêtes PromQL et état des cibles) :** `http://127.0.0.1:9090`
- **Grafana (tableau de bord `Janus Overview`) :** `http://127.0.0.1:3000` (identifiants définis par `GRAFANA_ADMIN_USER` / `GRAFANA_ADMIN_PASSWORD` dans `.env`).

### 11.5 Exploitation courante, consultation des logs et arrêt
```bash
# Suivre les journaux de l'API et de PostgreSQL
docker compose logs -f api db

# Redémarrer uniquement l'API (sans réexécuter les migrations ni perdre de données)
docker compose restart api

# Arrêter les conteneurs en PRÉSERVANT tous les volumes de données (PostgreSQL, Prometheus, Grafana)
docker compose down
```
> [!CAUTION]
> **Préservation des données :** N'exécutez **jamais** `docker compose down -v` sur un environnement contenant des données à conserver, car l'option `-v` détruit les volumes `janus_postgres_data`, `janus_prometheus_data` et `janus_grafana_data`.

### 11.6 Dépannage des problèmes fréquents
- **`service "db-migrator" didn't complete successfully: exit 1` :** indique que la migration ou le provisionnement a échoué (par exemple `sqlState=28P01` si `POSTGRES_PASSWORD` dans `.env` ne correspond pas au mot de passe déjà initialisé dans le volume `janus_postgres_data`). Consultez `docker logs janus-rfid-platform-db-migrator-1` pour lire le code `sqlState` exact.
- **Erreur `401 Unauthorized` dans le simulateur Angular :** vérifiez que les jetons configurés dans l'interface Angular (menu de sélection de rôle) correspondent aux variables `TERMINAL_DEMO_TOKEN`, `TERMINAL_02_TOKEN` et `ADMIN_DEMO_TOKEN` de votre fichier `.env`. Un `401` avec `revoked_token`, `expired_token` ou `organization_suspended` indique une borne connue mais refusée (voir ci-dessous).
- **L'API refuse de démarrer : « Demo terminal TERMINAL-DEMO-01 is already enrolled with a different token » (Lot 5A, Development) :** le jeton `TERMINAL_DEMO_TOKEN` / `TERMINAL_02_TOKEN` de `.env` a changé après le premier enrôlement. Les empreintes enrôlées sont immuables : l'API s'arrête (code 1) plutôt que de répondre `401` sans explication. **Sans supprimer de données (jamais `docker compose down -v`) :** (1) remettre l'ancienne valeur dans `.env`, puis `docker compose up -d api` ; ou (2) enrôler une nouvelle borne (`POST /api/organizations/DEMO-TRANSIT/terminals`) et utiliser le jeton renvoyé (son code diffère : les scripts Python qui attendent `TERMINAL-DEMO-01` exigent l'option 1). La rotation de jeton d'une borne existante est prévue au Lot 5B.
- **Avertissement « Demo terminal ... is enrolled but refused » :** la borne de démo a été révoquée ou son jeton a expiré ; l'API démarre et répond `401 revoked_token` / `expired_token` pour cette borne. Enrôler une nouvelle borne pour continuer.
- **Erreur NuGet `NETSDK1064` lors d'un build Docker :** vérifiez que [`.dockerignore`](.dockerignore) (racine, contexte de build de l'API depuis le Lot 4 : `docker build -f src/Janus.Api/Dockerfile .`) exclut bien `**/bin/`, `**/obj/` et `**/node_modules/`.

---

## 12. Tests automatisés et validation

### 12.1 Vue d'ensemble des suites de tests et résultats vérifiés
Les résultats ci-dessous ont été **effectivement exécutés et observés le 27 novembre 2026** (Lot 5A, PR #32), en local et dans la CI GitHub Actions ; les suites Python ont été exécutées par la CI sur une pile Docker isolée :

| Suite de validation | Commande exacte d'exécution | Résultat observé *(27 nov. 2026 — Lot 5A)* | Périmètre technique validé |
| :--- | :--- | :---: | :--- |
| **Compilation Release** | `dotnet build JanusRfid.slnx -c Release` | **PASS** (`0 Warning(s)`, `0 Error(s)`, `TreatWarningsAsErrors`) | Compilation stricte .NET 10 de l'ensemble de la solution ; tout avertissement casse le build. |
| **Tests unitaires du domaine (xUnit)** | `dotnet test tests/Janus.Domain.Tests -c Release` | **483 / 483 PASS** (`~0,2 s`, sans base de données) | Décision de validation (ordre normatif), règles de crédit, invariants `Debit`/`Credit`, formats contractuels d'idempotence (empreinte de référence recalculée indépendamment) ; Lot 5A : format et empreinte de référence des jetons de borne, règle d'accès (révocation, expiration à la borne, suspension), formats de codes, durée de validité, rattachement des cartes. Lot 6.0c : comparaison et progression du dernier compteur connu. Lots 6A.1 et 7.0b : forme d'un passage remonté au contrat v2 (nature, état et décision cohérents, contrat présent si et seulement si le passage est accepté, emplacement de contrat 0 à 3, preuve complète d'une écriture confirmée), contrôles a posteriori (sceau, horloge décalée et heure corrigée, passage ancien, carte inconnue, trou de séquence de la borne, marqueurs de la borne dont données de carte invalides et section par défaut, journée de service recalculée à Tunis et écart signalé), empreinte de décision v2 de référence recalculée indépendamment, codes du contrat figés (codes v1 refusés). Lots 6A.2 et 7.0b : règlement dans l'ordre du compteur sans argent, trou comblé à 7 jours exactement et sur plusieurs compteurs, passage en retard rattaché sans anomalie, compteur en double, 500 historiques aléatoires (chaque compteur porté une fois, tête sans trou), types figés. Lot 7.0a ([ADR-010](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)) : journée de service finissant à 3 h (passages à 2 h 59 et 3 h un dimanche, un jour férié, en fin d'abonnement et en fin de carte ; heure de fin réglée à 4 h ; heure sautée et heure répétée d'un fuseau à heure d'été ; journée croissante minute par minute ; 4 000 journées aléatoires), règle en 6 étapes et motif le plus précis de l'étape 6, abonnement tronqué à la fin du profil (plein tarif, fin réelle signalée) puis profil expiré qui ne bloque pas la carte, durées 7, 30, 182 et 365, motifs figés. Lot 7.1a (`NetworkReferentialTests`, 36 tests) : format des codes de ligne et de section, version de ligne (sections ordonnées et uniques, ligne inactive sans section, prise d'effet au plus tôt le lendemain), version en vigueur (dernière publiée parmi celles déjà entrées en vigueur ; une correction remplace une version planifiée ; aucune publication acceptée ne change une journée commencée), section par défaut, calendrier des fériés issu du journal, fête lunaire ajoutée, déplacée ou retirée jusqu'à la veille et figée le jour même. Lot 7.1b (`CatalogRulesTests`, 38 tests) : fin d'année `MM-dd` (29 février refusé), fin d'un profil scolaire à la première fin d'année strictement après l'attribution (attribution le 30/06 : fin le 30/06 suivant ; attribution un 29 février), fin d'une gratuité au justificatif plafonnée à la veille du premier anniversaire, fin d'un profil civil absente, abonnement tronqué à la fin du profil, versions de profil (fin d'année selon la nature, prise d'effet au plus tôt le lendemain), périmètre d'un produit vérifié contre la dernière version publiée (ligne inconnue ou inactive, section inconnue), grille de prix (gratuité à 0, prix et frais de 0 à 1 000 TND, jamais rétroactive, produit et profil connus, profil actif à la date d'effet, couple unique) et grille en vigueur. Lot 7.1c (`HolderRulesTests`, 69 tests) : nom en écriture latine ou arabe normalisé (NFC, espaces fusionnés, 64 caractères), date de naissance de 1900 à aujourd'hui, message de refus sans valeur saisie, champs modifiés nommés sans valeur, préfixe de recherche sans joker, référence de justificatif, émetteur facultatif, civil sans justificatif, gratuité avec fin du document, scolaire valable jusqu'à la première fin d'année strictement après le contrôle (contrôle le 29/06 puis le 30/06), justificatif retiré ou de porteur effacé qui ne justifie plus rien, états `VALID`, `EXPIRED`, `WITHDRAWN`, codes motifs fermés. Lot 7.2a (`SaleRulesTests`, 69 tests) : ligne canonique, empreinte et clé publique de test figées (empreinte recalculée indépendamment en Python), signature vérifiée seulement pour la ligne signée et la clé du guichet, clé P-256 seule acceptée, champs obligatoires et interdits de chaque type, chaînage (genèse, ligne précédente, vente en retard qui doit être celle que la suivante a chaînée), trou depuis le plus grand numéro reçu, début entre la vente et J+30, gratuité à 0, emplacement réutilisé seulement après la fin de son contrat, prix, grille, durée et troncature au profil, émission unique et gratuite, frais seulement après perte ou vol, reconstitution à 0 avec la dernière journée d'origine, justificatif du même porteur, fin de profil, lien carte-porteur posé une fois et hérité par une carte de remplacement, `CONTRACT_WITHOUT_SALE` à 7 jours exactement, ventes et passages dans une même suite de compteurs, valeurs figées. |
| **Tests de la borne (xUnit, lots 6.0b-6.0c, 7.0a-7.0b)** | `dotnet test tests/Janus.Edge.Tests -c Release` | **93 / 93 PASS** (`~0,1 s`, sans base ni réseau) | Vecteurs officiels AES-CMAC (RFC 4493) et diversification de clés (NXP AN10922) ; carte DESFire virtuelle v2 du lot 7.0b (environnement et contrats scellés à l'émission, compteur à 0 après émission, validation groupée tout ou rien, trois derniers passages conservés, sceau de transaction v2 vérifié et falsifications refusées) ; SAM (sceaux de données vérifiés : contrat prolongé, profil modifié ou contrat transplanté refusés en `CARD_DATA_INVALID` ; carte clonée et SAM d'un autre émetteur refusés, SAM absent) ; traitement d'un passage par la règle en 6 étapes (refus journalisé avec le compteur lu) ; kit de conformité sur le banc simulé (K01 à K10, K13 à K20) : clone, compteur qui recule vu par la borne (K02) et seulement par la plateforme (K03), carte retirée, « en cours » avant l'écriture puis « confirmé » avec preuve vérifiée, journal indisponible avant ou après l'écriture, SAM absent, horloges décalées de 50 s et 90 s, listes périmées, invariants, contrat ou profil prolongés sans la clé et contrat transplanté (K15 à K17, `CARD_DATA_INVALID`), compteur à 0 après émission (K18), passage de nuit rattaché à la journée de service précédente (K19), périmètre et variante dimanche (K20), perte de l'historique des compteurs au redémarrage (limite connue jusqu'au lot 6C). Lot 7.0a : sceaux d'environnement, de contrat et de transaction v2 (vecteurs figés), refus de toute donnée modifiée sans la clé (profil prolongé, période, périmètre, variante, référence de vente), d'un sceau copié depuis une autre carte, d'une clé d'un autre émetteur ou d'un autre usage, et d'un passage remonté dont un champ a changé ; périmètre canonique. Lot 7.2a : sceau d'écriture au guichet (étiquette `0x03`, vecteurs figés) lié au compteur, à l'heure, au guichet, au numéro de vente et à l'emplacement. |
| **Tests d'intégration .NET 10 (xUnit, PostgreSQL réel)** | `dotnet test tests/Janus.Api.Tests/Janus.Api.Tests.csproj -c Release` | **248 / 248 PASS** (`0 Failed`, `0 Skipped`, `~55 s` sur secteur, `~1 min 50` sur batterie) | Lots 6A.2 et 7.0b (`EdgeSettlementTests`, 12 tests) : règlement après le lot dans l'ordre du compteur sans aucun argent (solde, journal et `FareTransactions` inchangés, règlements sans montant), écritures non réglées (refus sans écriture, sceau invalide, carte inconnue), deux lots de la même carte reçus en même temps par deux bornes (compteurs entremêlés, 10 tours), clone au même compteur (un seul réglé), même lot en double, trou comblé à 7 jours puis passage en retard (rejeu sans effet), passage manquant arrivé dans les 7 jours, crédit en ligne concurrent jamais touché par le règlement, règlement bloqué rattrapé par la tâche périodique, `GET /api/edge-anomalies`, table *append-only*, carte émise au compteur 0 vue par deux bornes et lots reçus dans le désordre sans faux trou (`Settle15`, T11). Lots 6A.1 et 7.0b (`EdgeBatchReceptionTests`, 26 tests, passages produits par le vrai code de la borne) : contrat v2 enregistré (contrat, section, journée de service) ; sceau vérifié, falsifié, ou remonté par une autre borne ; rejeu d'un lot, `batch_conflict`, `DUPLICATE`, `CONFLICT` ; événements invalides, « en cours » ou v1 (`legacy_format`) ; lot v1 enregistré avant la bascule rejoué à l'identique (empreinte v1 figée) ; enveloppe (`401`, `403`, `400`, `413`) ; carte inconnue ou d'une autre organisation ; horloge et trou de séquence ; compteur qui recule vu par la borne ; données de carte falsifiées (`CARD_DATA_INVALID`), section par défaut (`SECTION_DEFAULTED`), journée de service erronée (`SERVICE_DAY_MISMATCH`, la plateforme garde la sienne) ; écriture abandonnée ; `429` puis rejeu ; commit ambigu ; même lot en parallèle ; tables *append-only* ; `503` sans clés et refus de démarrer avec les clés de test hors `Development`. Migration du contrat v2 (`MIG7B`) : historique v1 complet relu à l'identique par SQL, EF et `GET /api/edge-anomalies`, triggers actifs, invariant du journal. Référentiel du réseau (`NetworkReferentialApiTests`, lot 7.1a, 13 tests) : accès administrateur seul (`401`, `403`), ligne en vigueur à partir du lendemain avec sa section par défaut, refus explicites en `400`, code de ligne unique par organisation et isolation, historique des versions et `stale_version`, publications et créations concurrentes (une seule réussit), organisation suspendue, fête lunaire annoncée puis déplacée la veille puis figée le jour même, erreurs du calendrier, ajouts concurrents du même jour férié, tables en ajout seul (`42501` pour le runtime, trigger `23000` pour le propriétaire, aucune colonne modifiable, 8 triggers actifs), clé étrangère composite, réseau de démonstration SORETRAK en `Development`. Catalogue (`CatalogApiTests`, lot 7.1b, 24 tests) : accès administrateur seul (une borne ne voit jamais de prix), catalogue propre à chaque organisation, profil changé seulement par versions datées, refus explicites en `400`, `profile_code_taken` et `stale_version` sous créations et publications concurrentes, périmètre vérifié contre la dernière version publiée de la ligne, grilles versionnées jamais rétroactives (y compris le jour d'entrée en vigueur), refus des prix (gratuité, plafond, frais), profil inactif ou pas encore en vigueur à la date d'effet, grilles concurrentes sur la même base (une seule réussit), tables en ajout seul (12 triggers actifs), clé étrangère composite et contraintes `CHECK`, catalogue fictif et huit jours fériés fixes officiels de démonstration. Porteurs et justificatifs (`HolderApiTests`, lot 7.1c, 16 tests) : accès administrateur seul, création et justificatif idempotents par `requestId` (`request_id_conflict`), refus sans valeur saisie dans la réponse, recherche paginée et isolée par organisation, rectification avec `stale_holder` et audit sans valeur, justificatif scolaire et gratuité, profil pas encore en vigueur, retrait unique, effacement vérifié en base (plus aucune valeur personnelle, profil conservé) puis définitif, droits de colonne (8 colonnes, ni `DELETE` ni `TRUNCATE`), triggers contre le runtime et le propriétaire (porteur effacé jamais ré-identifié), clés étrangères composites et contraintes `CHECK`, effacement concurrent d'ajouts de justificatifs (jamais de référence sur un porteur effacé), rectifications concurrentes (une seule réussit), aucune valeur personnelle dans les journaux applicatifs (`Hld16`). Vente au guichet (`CounterSaleTests`, lot 7.2a, 14 tests) : enrôlement d'un guichet avec sa clé, `403` entre bornes et guichets, catalogue du guichet ; émission puis abonnement enregistrés, carte à solde 0 sans écriture de porte-monnaie, lien carte-porteur posé une fois, lot rejoué et `batch_conflict`, lecture administrateur (journal, recette, liens) ; porteur jamais changé et seconde émission en anomalie ; ventes bien signées enregistrées avec leur anomalie et comptées dans la recette ; signature fausse, ligne modifiée après signature, genèse rompue, ligne mal formée (rien d'enregistré) ; `DUPLICATE` et `CONFLICT` ; trou, vente en retard, ligne réécrite et journal bifurqué refusés ; carte et porteur d'une autre organisation ; vente et passage d'une même carte réglés dans une seule suite sans faux trou, sceau faux jamais réglé ; `CONTRACT_WITHOUT_SALE` à 7 jours exactement, une seule fois, et jamais pour une vente reçue ; même lot en double en parallèle ; deux guichets sur le même emplacement en parallèle ; tables en ajout seul pour le runtime et le propriétaire, identité du guichet immuable, `CHECK` ; aucun nom, date de naissance, référence de justificatif, signature, empreinte ni UID de carte dans les journaux applicatifs, framework compris, et aucun journal du framework web sous `Warning` même au niveau minimal `Trace` (`Sale14`). Les classes qui écrivent les tables atteintes par le `TRUNCATE … CASCADE` des tests du catalogue et des porteurs (`CounterSaleTests`, `EdgeBatchReceptionTests`, `EdgeSettlementTests`) sont sérialisées avec eux (`ProfilesAndHoldersCollection`, comme au correctif #56). Journée de service (`SDAY01`) : refus de démarrer avec un fuseau inconnu ou une heure de fin invalide, valeurs par défaut. Concurrence financière (`SELECT FOR UPDATE`), réconciliation post-COMMIT (`Test09`), course `23505` sur création de carte (`Test10`), `lock_timeout` `55P03` (`Test11`), Anti-Passback avec `SimulatedTimeProvider`, RBAC, pagination, moindre privilège PostgreSQL (`SEC_LOT2B*`), rejet des mots de passe dev en `Production` (`SEC_LOT2B1_11`, `SEC_LOT2C_13`) et code de sortie `1` de `MigrateOnly` sur erreur `28P01` (`SEC_LOT2C_15`). |
| **Tests unitaires Frontend Angular 22 (Karma)** | `npm --prefix src/Janus.Web test -- --watch=false` | **125 / 125 PASS** (`~1,5 s`, local + CI) | Composants standalone (`Dashboard`, `Simulator`, `Cards`, `Audit`, `Sidebar`), intercepteurs HTTP (`auth`, `error`), `SessionService`, `ApiService` et `MillimesPipe`. |
| **Tests d'intégration API E2E (Python)** | `python3 tests/test_api.py` | **53 / 53 PASS** (`~31 s`, CI GitHub Actions sur pile Docker isolée) | Tests boîte noire HTTP contre la pile Docker Compose : réception des lots de bornes au contrat v2 (enveloppe, rejeu, événement « en cours », événement v1 refusé, `test_32`), journée de service calculée à Tunis par l'API du conteneur (`test_34`), référentiel du réseau et lignes SORETRAK de démonstration (`test_35`), jours fériés modifiables jusqu'à la veille (`test_36`), catalogue fictif et jours fériés fixes de démonstration (`test_37`), grilles de prix versionnées et refus (`test_38`), journal signé du guichet en Python sans dépendance (ECDSA P-256), émission sans porte-monnaie, rejeu et signature fausse (`test_41`), journal des ventes et recette réservés à l'administrateur (`test_42`), journal d'accès de nginx sans UID de carte (`test_43`, lit `docker compose logs web`), consultation des anomalies réservée à l'administrateur (`test_33`), débits, rejeux idempotents, conflits `409`, courses concurrentes, Anti-Passback, RBAC, anti-BOLA (`test_24`), rate limiting (`429`), `X-Forwarded-For`, en-têtes de sécurité Nginx et masquage des exceptions `500`. |
| **Scénario E2E de démonstration** | `python3 simulator/demo_scenario.py` | **PASS** (`7 / 7 étapes`, `exit 0`) | Parcours complet d'une carte : création (3000m) $\rightarrow$ débit borne 1 (1500m) $\rightarrow$ rejeu idempotent $\rightarrow$ rejet Anti-Passback $\rightarrow$ débit borne 2 (0m) $\rightarrow$ rejets solde insuffisant/carte révoquée $\rightarrow$ contrôle RBAC et lecture de l'audit. |
| **Vérification d'ingestion Prometheus** | `python3 tests/verify_metrics.py` | **PASS** (`exit 0`) | Interrogation de l'API Prometheus (`http://localhost:9090`) : présence des séries `janus_validations_total`, `janus_validation_duration_seconds`, `janus_fare_amount_millimes_total` et absence d'identifiants à forte cardinalité (`cardUid`) ; séries des bornes `janus_edge_settlements_total` et `janus_edge_anomalies_total`, facultatives, à labels bornés (lot 6A.2 ; types du lot 7.0b ajoutés) ; séries des ventes `janus_sales_total{type, outcome}` et `janus_sale_amount_millimes_total{type}` (lot 7.2a), sans label de guichet, de carte ni de numéro de vente. |

### 12.2 Distinction entre validations réalisées et validations non couvertes
- **Exécution CI distante GitHub Actions :** `VALIDÉ`. Les 5 jobs (build + tests unitaires, Angular, intégration E2E, Trivy, SonarCloud Quality Gate) sont verts sur chaque PR des Lots 3A à 4 (#26 à #30) et sur `main`.
- **Matériel RFID physique :** `SIMULÉ`. Aucun test n'est exécuté sur lecteur NFC matériel ou carte physique.
- **Pannes réseau au niveau noyau :** `IMPLÉMENTÉ — VALIDATION PARTIELLE`. La réconciliation après commit ambigu est testée par injection d'exception C# après `CommitAsync()` (`Test09`), mais n'a pas fait l'objet de tests par perte de paquets TCP au niveau noyau (`tc netem` / `toxiproxy`).

---

## 13. CI/CD et chaîne DevSecOps

### 13.1 Fonctionnement du workflow [`.github/workflows/ci.yml`](.github/workflows/ci.yml)
- **Déclencheurs configurés :**
  - `push` sur les branches `main`, `'feat/**'` et `'fix/**'` ;
  - `pull_request` ciblant `main` ;
  - `workflow_dispatch` (exécution manuelle).
- **Contrôle de concurrence :** `concurrency.group: ${{ github.workflow }}-${{ github.ref }}` avec `cancel-in-progress: true` hors `main`.
- **Épinglage de la chaîne d'approvisionnement :** toutes les GitHub Actions tierces (`actions/checkout`, `actions/setup-dotnet`, `actions/setup-node`, `actions/setup-python`, `actions/upload-artifact`, `actions/download-artifact`, `actions/setup-java`, `aquasecurity/trivy-action`, `github/codeql-action/upload-sarif`) sont épinglées par leur **hash de commit SHA complet (40 caractères)**.

### 13.2 Architecture des 5 jobs du pipeline

```mermaid
flowchart LR
    J1["1. build-dotnet\n.NET 10 Release Build\n345 tests du domaine\n86 tests de la borne"] --> J3["3. integration-tests\nDocker Compose + Sondes\n216 xUnit intégration + 48 Python E2E\ndemo_scenario + verify_metrics"]
    J2["2. test-and-build-frontend\nnpm ci --ignore-scripts\n125 tests Karma + LCOV\nBuild Angular production"] --> J3
    J3 --> J4["4. security-scan (Trivy)\nScan OS + libs (janus-api & janus-web)\nUpload SARIF GitHub Security\nGate bloquant sur CRITICAL corrigibles"]
    J1 --> J5["5. sonarcloud\nPostgres 18 service + init-postgres-least-privilege.sh\nCouverture OpenCover (.NET) + LCOV (Angular)\nQuality Gate SonarCloud (si SONAR_TOKEN présent)"]
    J2 --> J5
```

1. **`build-dotnet` (`1. Build .NET 10 (Release)`) :** restaure les paquets NuGet, compile la solution en configuration `Release` (`TreatWarningsAsErrors`) et exécute les **483 tests unitaires du domaine** (`tests/Janus.Domain.Tests`) puis les **93 tests de la borne** (`tests/Janus.Edge.Tests`, kit de conformité inclus), sans base de données.
2. **`test-and-build-frontend` (`2. Frontend Angular (Tests & Build)`) :** installe les dépendances via `npm ci --ignore-scripts`, exécute les tests unitaires Karma sous Chrome Headless avec couverture LCOV, normalise les chemins `SF:src/Janus.Web/src/`, publie l'artefact `frontend-coverage` et compile le bundle de production Angular.
3. **`integration-tests` (`3. Integration Tests & E2E Validation`) :** démarre la pile complète via `docker compose up --build -d` avec des comptes distincts (`janus_ci_user` pour la migration et `janus_runtime` pour l'exécution), attend `/health/ready`, Prometheus (`/-/healthy`), Grafana (`/api/health`) et le frontend (`:4280`), puis exécute séquentiellement :
   - `dotnet test tests/Janus.Api.Tests/Janus.Api.Tests.csproj --configuration Release` (232 tests d'intégration)
   - `python3 tests/test_api.py`
   - `python3 simulator/demo_scenario.py`
   - `python3 tests/verify_metrics.py`
   avant de nettoyer l'environnement éphémère (`docker compose down -v`).
4. **`security-scan` (`4. Container Security Scan (Trivy DevSecOps)`) :** construit les images `janus-api` et `janus-web`, génère et téléverse les rapports SARIF (`CRITICAL,HIGH`) vers l'onglet GitHub Security, et applique un **Quality Gate bloquant (`exit-code: '1'`)** sur toute vulnérabilité `CRITICAL` disposant d'un correctif (`ignore-unfixed: true`).
5. **`sonarcloud` (`5. SonarCloud Code Analysis & Quality Gate`) :** démarre un service `postgres:18-alpine`, exécute `./scripts/init-postgres-least-privilege.sh` pour initialiser `janus_runtime`, collecte la couverture C# au format OpenCover (232 tests d'intégration + 414 tests du domaine + 86 tests de la borne), importe l'artefact LCOV Angular et évalue le Quality Gate SonarCloud (`sonar.qualitygate.wait=true`). Si le secret `SONAR_TOKEN` n'est pas défini sur le dépôt (par exemple sur un fork), le job émet un avertissement explicite et ignore les étapes SonarScanner sans faire échouer le pipeline.

---

## 14. Historique des lots d'ingénierie (Lots P1 à 4)

### 14.1 Jalons historiques fusionnés dans `main` (`0bd75e681cc163c0652ff031820fb76b365723df`)
- **Lots P1 à P5 (PR #1 à #12) :** création du moteur de validation billettique, débit atomique sous verrou `SELECT ... FOR UPDATE`, idempotence SHA-256, règle Anti-Passback, authentification Bearer et RBAC, observabilité OpenTelemetry/Prometheus/Grafana et application Angular 19.
- **Lots P6 & P7 (PR #14 à #24) :** remédiation des dépendances npm, durcissement Docker (`npm ci --ignore-scripts`, Nginx non-root et actifs statiques en lecture seule), intégration SonarCloud (PR #18 `2629d3b`), épinglage SHA des GitHub Actions (PR #17 `53d0e3d`) et résolution des diagnostics Roslyn (`fix/p7a-program-roslyn`, `fix/p7b-tests-roslyn`).
- **PR #25 (`refactor/ui-redesign` $\rightarrow$ `0bd75e6`) :** refonte de l'interface d'exploitation Angular et ajout de la pagination serveur sur `GET /api/cards` et `GET /api/cards/{uid}/audit`.

### 14.2 Chaîne des 6 lots de sécurité et de résilience (Lots 1 à 2C.1)

Tous les lots ci-dessous forment une chaîne linéaire de **6 commits** entre `0bd75e6` (PR #25) et `fix/lot-2c1-migrator-exit-and-prod-guards` (`849650e`) :

| Lot | Commit (SHA court / complet) | Branche de lot | Objectif et modifications principales | Fichiers clés touchés | Statut |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Lot 1 & 1.1** | `e29bc74` (`e29bc74cd9bcc0bccd8127e8cdd16a0237e3ac2e`) | *(Ancêtre de `feat/lot-2a-deployment-hardening`)* | Durcissement immédiat : secret Docker `metrics_token` (`bearer_token_file`) pour Prometheus, sonde `/health/ready` (`CanConnectAsync`), segmentation réseau initiale `frontend_net` / `backend_net`, durcissement de `api.service.ts` et tests `SecurityHardeningTests`. | [`compose.yaml`](compose.yaml), [`Program.cs`](src/Janus.Api/Program.cs), [`prometheus.yml`](monitoring/prometheus/prometheus.yml), [`SecurityHardeningTests.cs`](tests/Janus.Api.Tests/SecurityHardeningTests.cs) | **Validé et intégré** |
| **Lot 2A** | `d7b88d8` (`d7b88d81e6c2ab3577f686fcf6a668fe758c272a`) | `feat/lot-2a-deployment-hardening` | Durcissement du déploiement : limites et réservations CPU/RAM (`deploy.resources`) sur tous les conteneurs Compose, masquage `server_tokens off` et en-têtes HTTP de sécurité (CSP, XFO, `nosniff`, `Referrer-Policy`, `Permissions-Policy`) dans Nginx. | [`compose.yaml`](compose.yaml), [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf), [`tests/test_api.py`](tests/test_api.py) | **Validé et intégré** |
| **Lot 2B** | `00ba99e` (`00ba99e341fbfc3e28c4155f3dce11733cace43b`) | `feat/lot-2b-postgres-least-privilege` | Séparation initiale des rôles PostgreSQL (`janus_app` vs `janus_runtime`), création de la migration `20261019215017_AddCardAuditLogsProtectionTrigger`, du script `init-postgres-least-privilege.sh` et des premiers tests `PostgresSecurityTests`. | [`Program.cs`](src/Janus.Api/Program.cs), [`init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh), [`PostgresSecurityTests.cs`](tests/Janus.Api.Tests/PostgresSecurityTests.cs) | **Validé et intégré** *(complété par Lot 2B.1)* |
| **Lot 2B.1** | `1faf96e` (`1faf96e2169ffd05ccbed5d820d5783b02cb9b9b`) | `fix/lot-2b1-postgres-hardening` | Remédiation de sécurité PostgreSQL : suppression du mot de passe codé en dur de la migration `20261019215017`, création de [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs) (provisionnement idempotent après `MigrateAsync` via `set_config` local et verrou consultatif `pg_advisory_xact_lock`), ajout du trigger `BEFORE TRUNCATE` sur `CardAuditLogs`, et séparation des rôles dans `.github/workflows/ci.yml`. | [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), [`20261019215017_AddCardAuditLogsProtectionTrigger.cs`](src/Janus.Api/Migrations/20261019215017_AddCardAuditLogsProtectionTrigger.cs), [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | **Validé et intégré** |
| **Lot 2C** | `77c9f0f` (`77c9f0f40338ea00df32494715f75ea7ce3c132e`) | `feat/lot-2c-transactional-resilience` | Résilience transactionnelle et isolation des migrations : extraction d'un conteneur one-shot `db-migrator` (`Database__MigrateOnly=true`) et retrait de `ConnectionStrings__MigrationDb` du conteneur `api` (`Database__SkipMigration=true`) ; ajout des timeouts SQL (`lock_timeout`, `statement_timeout`, `CommandTimeout`), réconciliation post-COMMIT et course `23505` en nouveau scope DI, compteur `janus_db_transaction_events_total` et déclencheur CI sur `'fix/**'`. | [`compose.yaml`](compose.yaml), [`Program.cs`](src/Janus.Api/Program.cs), [`JanusMetrics.cs`](src/Janus.Api/Observability/JanusMetrics.cs), [`FinancialConcurrencyTests.cs`](tests/Janus.Api.Tests/FinancialConcurrencyTests.cs) | **Validé et intégré** *(complété par Lot 2C.1)* |
| **Lot 2C.1** | `849650e` (`849650ed5c5decd8cbe66187757bafc557b66894`) | `fix/lot-2c1-migrator-exit-and-prod-guards` | Remédiation ciblée du migrateur et des gardes `Production` : ajout de `init: true` sur `db-migrator` et `api` (évitant la transformation de `SIGABRT` en `SIGSEGV` `139` sur PID 1 Linux), arrêt propre `return 1;` avec log `LogCritical` structuré sans secret en cas d'échec de migration en mode `MigrateOnly`, rejet explicite de `change_me_runtime_only` et des motifs `*change-me*`/`*change_me*` en `Production`, et ajout du test `SEC_LOT2C_15`. | [`compose.yaml`](compose.yaml), [`Program.cs`](src/Janus.Api/Program.cs), [`PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), [`init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh), [`PostgresSecurityTests.cs`](tests/Janus.Api.Tests/PostgresSecurityTests.cs) | **Validé et intégré** |

> Les fichiers cités dans les lots 1 à 2C.1 correspondent à l'organisation du code de l'époque (logique dans `Program.cs`) ; depuis le Lot 4, cette logique est répartie dans `src/Janus.Domain` et `src/Janus.Api/Features/*` (voir §3.3).

### 14.3 Lots de correction financière, d'architecture, multi-organisation et dépendances (Lots 3A à 5S)

Ces lots font suite à l'analyse complète du dépôt ([`docs/ANALYSE_PROJET.md`](docs/ANALYSE_PROJET.md)) et corrigent en priorité les risques financiers identifiés.

| Lot | PR | Objectif et modifications principales | Fichiers clés | Statut |
| :--- | :---: | :--- | :--- | :--- |
| **Lot 3A** | #26 | Robustesse : tarif `Fare:AmountMillimes` obligatoire au démarrage (fail-fast au lieu de `500` à chaque validation), validation des entrées (`400` au lieu de `500` PostgreSQL `22001`), horloge injectée (`TimeProvider`) pour l'audit, rapport d'analyse. | [`StartupConfigurationValidator.cs`](src/Janus.Api/Configuration/StartupConfigurationValidator.cs), [`InputAndConfigurationRobustnessTests.cs`](tests/Janus.Api.Tests/InputAndConfigurationRobustnessTests.cs) | **Validé et intégré** |
| **Lot 3B** | #27 | Cœur financier : journal comptable unique *append-only* `WalletLedgerEntries` (reprise des soldes existants), crédit idempotent `POST /api/cards/{uid}/credits`, consultation `GET /api/cards/{uid}/ledger` avec contrôle de réconciliation, garde optimiste `expectedBalanceMillimes`. | [`WalletEndpoints.cs`](src/Janus.Api/Features/Wallet/WalletEndpoints.cs), migration `AddWalletLedger`, [`WalletLedgerTests.cs`](tests/Janus.Api.Tests/WalletLedgerTests.cs) | **Validé et intégré** |
| **Lot 3C** | #28 | Sécurité : synthèse financière `GET /api/dashboard/summary` réservée aux administrateurs (`403` pour les bornes), bannière dédiée dans l'interface. | [`SecurityServiceCollectionExtensions.cs`](src/Janus.Api/Security/SecurityServiceCollectionExtensions.cs), [`dashboard.component.ts`](src/Janus.Web/src/app/features/dashboard/dashboard.component.ts) | **Validé et intégré** |
| **Lot 3D** | #29 | Garde de solde obligatoire (`428 expected_balance_required`) pour toute correction absolue ; l'interface ne réécrit plus jamais le solde (recharge par crédit idempotent avec `operationId` réutilisé lors d'un nouvel essai) ; suppression de la fausse erreur `libgssapi_krb5` (`GSS Encryption Mode=Disable`). | [`CardsEndpoints.cs`](src/Janus.Api/Features/Cards/CardsEndpoints.cs), [`cards.component.ts`](src/Janus.Web/src/app/features/cards/cards.component.ts), [`compose.yaml`](compose.yaml) | **Validé et intégré** |
| **Lot 4** | #30 | Architecture : monolithe modulaire (`Janus.Domain` pur + `Janus.Api/Features/*`), `Program.cs` de 1638 à 44 lignes, `FinancialTransactionRunner` unique, droits PostgreSQL par règle, `TreatWarningsAsErrors`, 47 tests unitaires du domaine. | [`src/Janus.Domain/`](src/Janus.Domain/), [`FinancialTransactionRunner.cs`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs), [`tests/Janus.Domain.Tests/`](tests/Janus.Domain.Tests/) | **Validé et intégré** |
| **Lot 5A** | #32 | Multi-organisation, première étape : organisations et bornes en base (jetons opaques hachés, expirants, révocables sans cache), organisation suspendue, audit *append-only* des bornes, `OrganizationId` sur toutes les tables (migration sans `UPDATE`), isolation des cartes entre organisations, clés étrangères composites, droits PostgreSQL par colonne (plus aucun `UPDATE` de table entière), retrait du label Prometheus `terminal_id`. | [`TerminalEndpoints.cs`](src/Janus.Api/Features/Terminals/TerminalEndpoints.cs), [`JanusTokenAuthHandler.cs`](src/Janus.Api/Security/JanusTokenAuthHandler.cs), [`OrganizationsAndTerminalsTests.cs`](tests/Janus.Api.Tests/OrganizationsAndTerminalsTests.cs) | **Validé et intégré** |
| **Lot 5S** | #34 à #38 | Dépendances : correctifs de niveau patch (vite, follow-redirects, fast-uri, body-parser), passage aux builders `@angular/build` (suppression de la chaîne webpack, 381 paquets), puis Angular 19 → 20.3 → 21.2 → 22.3 et TypeScript 6.0 (Karma conservé). Les 26 alertes Dependabot sont closes et `npm audit` ne signale aucune vulnérabilité. | [`src/Janus.Web/package.json`](src/Janus.Web/package.json), [`src/Janus.Web/angular.json`](src/Janus.Web/angular.json) | **Validé et intégré** |

---

## 15. État du projet au 27 novembre 2026 — documentation de référence

### 15.1 Références Git exactes documentées
- **État courant :** `main` intègre les Lots 1 à 5A (PR #26 à #32) et le lot 5S de dépendances (PR #34 à #38), fusionnés le 27 novembre 2026, CI verte.
- **Fin de la chaîne de sécurité et de résilience (historique) :** `fix/lot-2c1-migrator-exit-and-prod-guards` (`849650ed5c5decd8cbe66187757bafc557b66894`)
- **Parent fonctionnel du Lot 2C.1 :** `77c9f0f40338ea00df32494715f75ea7ce3c132e` (`feat/lot-2c-transactional-resilience`)
- **Base historique `main` antérieure au Lot 1 :** `0bd75e681cc163c0652ff031820fb76b365723df`
- **Branches jalons conservées :**
  1. `fix/lot-2c1-migrator-exit-and-prod-guards` (`849650ed5c5decd8cbe66187757bafc557b66894`) — contient l'intégralité des 6 commits (`e29bc74`, `d7b88d8`, `00ba99e`, `1faf96e`, `77c9f0f`, `849650e`) ;
  2. `feat/lot-2c-transactional-resilience` (`77c9f0f40338ea00df32494715f75ea7ce3c132e`) ;
  3. `fix/lot-2b1-postgres-hardening` (`1faf96e2169ffd05ccbed5d820d5783b02cb9b9b`) ;
  4. `feat/lot-2b-postgres-least-privilege` (`00ba99e341fbfc3e28c4155f3dce11733cace43b`) ;
  5. `feat/lot-2a-deployment-hardening` (`d7b88d81e6c2ab3577f686fcf6a668fe758c272a`, incluant son parent `e29bc74cd9bcc0bccd8127e8cdd16a0237e3ac2e`).
- **Branche obsolète exclue de l'intégration :** `feat/ci-sonarqube-cloud-integration` (`0106486be0b4508317a5bddefe4ee2fc3f22326d`), remplacée dans `main` par `feat/ci-sonarcloud-integration` (`2629d3b6abd0cec895093c427da5679314624ecf`, PR #18).

### 15.2 Feuille de route (Roadmap) et critères de passage vers une qualification de production
Avant toute qualification pour une exploitation réelle, les travaux suivants doivent être menés :
1. **Multi-organisation :** Lot 5A `IMPLÉMENTÉ ET TESTÉ` (PR #32) (organisations, bornes enrôlées et révocables, `OrganizationId` partout, isolation des cartes ; les codes de borne étant uniques sur la plateforme, la clé d'idempotence `(TerminalId, EventId)` reste inchangée). Lot 5B `EN PAUSE` (priorité donnée au lot 6, validation autonome des bornes) : Row-Level Security PostgreSQL, opérateurs administrateurs par organisation (une réponse `organization_mismatch` ne devra alors jamais révéler à une organisation qu'une carte existe ailleurs), suspension et réactivation des organisations avec audit, rotation du jeton d'une borne.
2. **Terminaison TLS / HTTPS et HSTS (`PLANIFIÉ`) :** configurer TLS 1.2/1.3 avec certificats valides sur le reverse proxy ou un ingress amont et activer `Strict-Transport-Security`.
3. **Gestionnaire de secrets et rotation des jetons (`PLANIFIÉ`) :** remplacer les jetons statiques de configuration par des jetons signés à durée de vie courte (JWT/mTLS) ou gérés via un coffre-fort de secrets (Vault / KMS).
4. **Rôle de migration non-superutilisateur en production (`PLANIFIÉ`) :** utiliser sur PostgreSQL de production un rôle propriétaire dédié `NOSUPERUSER` pour `db-migrator` au lieu du compte superutilisateur initial du conteneur.
5. **Puits d'audit externe immuable WORM / SIEM et sauvegardes (`PLANIFIÉ`) :** diffuser en temps réel `CardAuditLogs` et `FareTransactions` vers un stockage WORM externe et automatiser les sauvegardes chiffrées (`pg_backrest` / WAL archiving) avec tests périodiques de restauration.
6. **Tests de chaos réseau et de charge (`PLANIFIÉ`) :** valider la réconciliation post-COMMIT sous coupure réseau physique (`tc netem` / `toxiproxy`) et réaliser des campagnes de tests de charge soutenue (k6 / Locust).
7. **Intégration matérielle RFID et mode Edge-to-Cloud (`EN COURS`, [ADR-009](docs/adr/ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md) ; lot 6.0a : règle de décision hors ligne dans `Janus.Domain` ; lot 6.0b : carte DESFire virtuelle, SAM logiciel et traitement d'un passage dans `Janus.Edge.Core` ; lot 6.0c : compteur qui recule et kit de conformité `tests/Janus.Edge.Conformance` ; lot 6A.1 : réception des lots de passages `POST /api/terminals/me/validation-batches`, sceau vérifié par la plateforme, anomalies `EdgeAnomalies` ; lot 6A.2 : règlement du compte miroir dans l'ordre du compteur de la carte, trous comblés après 7 jours, `GET /api/edge-anomalies` ; [ADR-010](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md), modèle sans porte-monnaie, lot 7.0a : journée de service, abonnements, règle en 6 étapes et sceaux v2 ; lot 7.0b : bascule de la borne et de la plateforme sur les abonnements, contrat de lot v2, règlement sans argent, historique v1 conservé ; lot 7.1a : référentiel du réseau, lignes et sections en versions datées, journal des jours fériés ; lot 7.1b : profils, produits et grilles de prix ; lot 7.1c : porteurs et justificatifs ; lot 7.2a : vente au guichet, journal signé et lien carte-porteur) :** interfacer de véritables valideurs NFC avec authentification cryptographique matérielle MIFARE DESFire EV3 + SAM et synchronisation hors-ligne.

---

## 16. Limites et risques connus

| # | Risque ou limitation | État actuel | Impact potentiel | Mesure d'atténuation existante | Action recommandée | Priorité |
| :---: | :--- | :--- | :--- | :--- | :--- | :---: |
| **1** | **Absence de TLS/HTTPS sur le déploiement Compose local** | `IMPLÉMENTÉ — VALIDATION PARTIELLE` (HTTP uniquement sur `:4280` et `:5080`) | Interception en clair des jetons Bearer et des payloads si exposé sur un réseau non fiable | Liaison de `:5080`, `:5433`, `:9090` et `:3000` sur `127.0.0.1` uniquement | Terminer TLS 1.3 en amont ou dans Nginx et activer HSTS avant tout déploiement hors machine locale | **Critique (P0)** |
| **2** | **Administrateur unique de plateforme et isolation applicative seulement** | `IMPLÉMENTÉ — VALIDATION PARTIELLE` (Lot 5A : bornes et organisations en base, isolation appliquée par l'API ; administrateur encore unique et statique, pas encore de Row-Level Security) | Impossible d'enregistrer, de révoquer ou de faire tourner les identités d'une borne sans redéploiement ; aucune isolation des données entre organisations clientes | Comparaison des jetons à temps constant, rôles et permissions, identité du terminal toujours dérivée du jeton | Lot 5 : organisations, terminaux et opérateurs en base, jetons révocables, isolation par Row-Level Security | **Haute (P1)** |
| **3** | **Compte `janus_app` superutilisateur dans l'image `postgres:18`** | `IMPLÉMENTÉ — VALIDATION PARTIELLE` (`rolsuper = t` pour `POSTGRES_USER`) | Si `db-migrator` ou ses identifiants étaient compromis, l'attaquant disposerait des privilèges superutilisateur sur l'instance PostgreSQL | Isolation stricte de `ConnectionStrings__MigrationDb` dans le conteneur one-shot `db-migrator` (absent de `api`) | En production, provisionner un rôle propriétaire de schéma `NOSUPERUSER` distinct du superutilisateur `postgres` | **Haute (P1)** |
| **4** | **Contournement possible des triggers `CardAuditLogs` par un superutilisateur DB** | `IMPLÉMENTÉ ET TESTÉ` contre `janus_runtime` | Un administrateur disposant du compte `janus_app` ou `postgres` peut désactiver ou supprimer les triggers d'audit | Révocation de tout droit `UPDATE/DELETE/TRUNCATE/DDL` pour `janus_runtime` + triggers `BEFORE UPDATE/DELETE/TRUNCATE` | Exporter les journaux d'audit en continu vers un puits externe en écriture seule (SIEM / stockage WORM) | **Haute (P1)** |
| **5** | **Portée `SUSET` de `SET LOCAL log_statement = 'none'`** | `IMPLÉMENTÉ ET TESTÉ` | Sous un rôle propriétaire non-superutilisateur ou avec `pgaudit`, la commande `CREATE/ALTER ROLE ... PASSWORD` peut apparaître dans les journaux du serveur PostgreSQL | Bloc `DO $$ ... EXCEPTION WHEN insufficient_privilege` + passage par variable locale `set_config(..., true)` et effacement immédiat | Interdire `log_statement = 'all'` au niveau global `postgresql.conf` en production et restreindre l'accès aux logs SGBD | **Moyenne (P2)** |
| **6** | **Réconciliation post-COMMIT non testée sous coupure TCP noyau** | `IMPLÉMENTÉ — VALIDATION PARTIELLE` | Une coupure réseau exacte sur la trame retour du `COMMIT` PostgreSQL n'est testée que par injection d'exception applicative (`Test09`) | Nouveau scope DI (`CreateAsyncScope()`), contrainte unique `IX_Validations_TerminalId_EventId` et verrou `FOR UPDATE` | Ajouter un test de chaos réseau par proxy TCP (`toxiproxy` / `tc netem`) | **Moyenne (P2)** |
| **7** | **Absence de sauvegardes automatisées et de plan de reprise (PRA)** | `PLANIFIÉ` | Perte de données en cas de corruption physique du volume `janus_postgres_data` | Persistance sur volume nommé Docker | Mettre en place des sauvegardes automatisées chiffrées et tester périodiquement la restauration | **Moyenne (P2)** |
| **8** | **Émulation logicielle du lecteur et des cartes RFID** | `SIMULÉ` | Absence de protection contre le clonage matériel d'UID si transposé tel quel sur des cartes sans cryptographie | Contrôle Anti-Passback serveur et révocation administrative | Intégrer MIFARE DESFire EV3 (authentification AES-128 avec module SAM) lors d'un passage sur matériel physique | **Moyenne (P2)** |
| **9** | **Compteur de conflits d'idempotence en mémoire** | `IMPLÉMENTÉ — VALIDATION PARTIELLE` (champ statique `_conflictValidationsCount` dans [`JanusMetrics.cs`](src/Janus.Api/Observability/JanusMetrics.cs), exposé par `conflictValidations` de `GET /api/dashboard/summary`) | Valeur propre à chaque processus : fausse dès qu'il y a plusieurs instances de l'API et remise à zéro à chaque redémarrage ; le tableau de bord sous-estime alors les conflits `409` | Les conflits restent comptés de façon fiable par la métrique Prometheus `janus_validations_total{decision="CONFLICT"}`, agrégeable entre instances | Calculer l'indicateur à partir de Prometheus ou d'une donnée persistée en base, puis supprimer le compteur statique | **Basse (P3)** |
| **10** | **Fenêtre entre authentification de la borne et transaction financière** | `IMPLÉMENTÉ ET TESTÉ` (`CON01`) | Une requête authentifiée juste avant le COMMIT d'une révocation peut encore débiter une carte | Aucun cache d'authentification : toute requête authentifiée après le COMMIT est refusée ; révocation définitive et auditée | Si nécessaire, relire la borne sous verrou dans la transaction de validation (coût sur le chemin critique) | **Basse (P3)** |
| **11** | **Séries Prometheus historiques avec `terminal_id`** | `IMPLÉMENTÉ ET TESTÉ` (label retiré au Lot 5A, `verify_metrics.py` le refuse) | Sur une pile locale mise à jour, Prometheus conserve les anciennes séries jusqu'à leur expiration | Les nouvelles séries n'ont plus le label ; le suivi par borne se fait en SQL (`Validations`) | Aucune (les séries obsolètes disparaissent avec la rétention) | **Basse (P3)** |
| **12** | **Alerte Dependabot n° 62 sur `glob` 7.2.3 (GHSA-c6wh-w8c3-cv3g), risque accepté** | `RISQUE ACCEPTÉ` (alerte fermée le 7 décembre 2026, motif « vulnerable code not used ») | La faille ne concerne que l'option `ignore` de glob avec un motif absolu. `glob` n'est tiré que par `karma@6.4.4` et `rimraf@3` (dépendances de développement du front, absentes des images livrées), qui ne passent jamais cette option. | Le correctif (glob ≥ 14.0.6) casse Karma, qui lit `Glob.found` et `Glob.statCache`, supprimés depuis glob 9 (vérifié : `TypeError` au chargement des fichiers de test). | Migrer les tests du front de Karma (abandonné) vers Vitest dans un lot dédié, puis supprimer cette entrée. | Basse |
| **13** | **Crédit en ligne retiré du compte miroir par le règlement d'un passage hors ligne** | `FERMÉ AU LOT 7.0b` (ouvert au lot 6A.2) | Le règlement du lot 6A.2 alignait le miroir sur la carte et pouvait retirer un crédit en ligne payé. | Depuis le lot 7.0b ([ADR-010 §10.1](docs/adr/ADR-010-abonnements-sans-porte-monnaie.md)), le règlement ne déplace plus d'argent : aucune écriture au journal, aucun ajustement, aucun `MIRROR_MISMATCH` ; un crédit en ligne concurrent reste intact (`Settle14`). Les ajustements déjà écrits au lot 6A.2 restent en base, tracés par leur motif. | Aucune. | — |
| **14** | **Données personnelles des porteurs (lot 7.1c)** | `IMPLÉMENTÉ ET TESTÉ` (minimisation, accès, rectification, effacement) ; lien carte-porteur `IMPLÉMENTÉ ET TESTÉ` (lot 7.2a, identifiant seul) ; purge automatique `PLANIFIÉ` (lot 7.2c) | La plateforme traite des données à caractère personnel, soumises à la **loi organique n° 2004-63 du 27 juillet 2004** sur la protection des données à caractère personnel et au contrôle de l'**Instance nationale de protection des données à caractère personnel (INPDP)**. Un profil de gratuité pour personne handicapée révèle une donnée de santé ; un profil militaire révèle une appartenance. | Identité minimale (nom, prénom, date de naissance ; ni CIN, ni adresse, ni téléphone, ni photo) ; **aucune copie de document** : un justificatif est une référence ; motifs en codes fermés et audit sans valeur personnelle ; accès administrateur seul ; nom jamais dans une URL ni dans les journaux applicatifs (`Hld16`), ni dans ceux des ventes (`Sale14`) ; **UID de carte hors des journaux de requêtes** (depuis le lien carte-porteur, l'UID est une donnée pseudonyme) : les routes `/api/cards/{uid}…` portent l'UID dans l'URL, donc les journaux du framework web de l'API sont limités à `Warning` (filtre `Microsoft.AspNetCore` dans `AddJanusObservability`, qui l'emporte sur `Logging__LogLevel__*`, `Sale14`) et le journal d'accès de nginx (format `janus_access`) remplace l'UID par `{uid}`, sans chaîne de requête ni `Referer` (`test_43`). les journaux `Information` des écritures administrateur du porte-monnaie (`Admin card update`, `Admin card credit`) gardent action, montants, `operationId` et acteur, sans l'UID ; la carte se retrouve par `CardAuditLogs` et `WalletLedgerEntries`, écrits dans la même transaction (`LED16`). **Reste** le journal d'erreurs de nginx, qui cite la ligne de requête d'une erreur de proxy (rare, niveau `error`) ; droit d'accès (`GET .../holders/{id}`), rectification et effacement irréversible. **Après effacement, le `ProfileId` reste sur le justificatif sans identité associée** : nom, prénom, date de naissance, référence et émetteur sont à `NULL`, seuls restent l'identifiant du porteur, le profil justifié et les dates du justificatif. | Avant toute mise en production : déclaration du traitement à l'INPDP par la société exploitante, et respect des règles particulières que la loi et l'INPDP prévoient pour les données de santé ; information des porteurs ; durée de conservation fixée (365 jours après la fin du but, décision G10) et purge automatique (lot 7.2c) ; rotation des sauvegardes, du WAL et des journaux PostgreSQL, qui gardent les anciennes valeurs jusqu'à leur expiration. | **Haute (P1)** |
| **15** | **Guichet hors réseau, point de confiance des ventes (lot 7.2a)** | `IMPLÉMENTÉ ET TESTÉ` (signature, chaînage, continuité, contrat sans vente) ; clé matérielle `SIMULÉ` | Un guichet volé ou compromis signe des ventes valides avec sa clé, ou en retient : la plateforme ne connaît une vente qu'à son arrivée. | La clé privée ne quitte jamais le guichet ; la plateforme n'a que la clé publique et ne peut pas fabriquer une vente. Chaînage par empreinte : une ligne réécrite ou un journal bifurqué est refusé ; un numéro manquant lève `SALE_SEQUENCE_GAP` ; un contrat vu en passage sans sa vente lève `CONTRACT_WITHOUT_SALE` après 7 jours ; jeton du guichet révocable (lot 5A). | Clé du journal dans un élément sécurisé ou le SAM du guichet (lot 6E) ; révocation et opposition des cartes vendues par un guichet compromis ; rapprochement de caisse quotidien entre la recette et les espèces. | **Haute (P1)** |

---

## 17. Contribution, qualité et maintenance documentaire

### 17.1 Règles d'ingénierie et de qualité du code
1. **Arithmétique financière stricte :** utiliser exclusivement des entiers (`int` / `long`) en millimes pour tout montant financier. L'usage de `float`, `double` ou `decimal` pour les soldes et tarifs est interdit.
2. **Hygiène de build Docker (.NET / Angular) :** maintenir impérativement `**/bin/`, `**/obj/` et `**/node_modules/` dans [`.dockerignore`](.dockerignore) (contexte de build racine de l'API), et utiliser `npm ci --ignore-scripts` pour l'installation des dépendances frontend.
3. **Analyseurs Roslyn et artefacts de migration EF Core :** compiler le backend avec `/p:AnalysisLevel=preview /p:AnalysisMode=All`. Ne jamais modifier les migrations EF Core historiques déjà appliquées pour supprimer des avertissements cosmétiques (tels que `CA1861` sur les tableaux constants générés par EF Core dans `Up()`), sauf en cas de défaut de sécurité ou de schéma avéré (comme la suppression du mot de passe codé en dur réalisée dans le Lot 2B.1). Le dossier `Migrations/` est déclaré code généré ([`src/Janus.Api/Migrations/.editorconfig`](src/Janus.Api/Migrations/.editorconfig)) et exclu de l'analyse SonarCloud (`sonar.exclusions`).
4. **Pagination :** tout nouvel endpoint paginé lit ses paramètres avec `PageRequest` / `OffsetRequest` ([`Common/Pagination.cs`](src/Janus.Api/Common/Pagination.cs)) au lieu de relire la chaîne de requête à la main.
5. **Protection des secrets et fichiers personnels :** ne jamais commiter de mot de passe réel, de jeton de production, ni les fichiers locaux `.env` et `GEMINI.md`.
6. **Vérification systématique avant toute Pull Request :**
   ```bash
   dotnet build JanusRfid.slnx -c Release                    # bloquant : TreatWarningsAsErrors
   dotnet test tests/Janus.Domain.Tests -c Release
   dotnet test tests/Janus.Api.Tests/Janus.Api.Tests.csproj -c Release   # base PostgreSQL jetable, voir CLAUDE.md / §12
   npm --prefix src/Janus.Web test -- --watch=false
   python3 tests/test_api.py
   python3 simulator/demo_scenario.py
   python3 tests/verify_metrics.py
   git diff --check
   ```
   Audit Roslyn complémentaire, **non bloquant** : `dotnet build JanusRfid.slnx -c Release /p:AnalysisLevel=preview /p:AnalysisMode=All /p:TreatWarningsAsErrors=false`. Au 27 novembre 2026, ce mode signale plusieurs centaines d'avertissements (surtout `CA2007`, `CA1515`, `CA1707`, `CA1848`, `CA1062`) ; sans `/p:TreatWarningsAsErrors=false`, il échoue, car `Directory.Build.props` transforme tout avertissement en erreur.

### 17.2 Règle de maintenance du `README.md`
Ce fichier `README.md` constitue la documentation officielle de référence du dépôt. **Il doit être mis à jour lors de toute modification significative touchant l'architecture, les routes d'API, le schéma ou les migrations EF Core, les rôles PostgreSQL, les variables d'environnement, les commandes d'installation ou les suites de tests**, en distinguant toujours explicitement ce qui est implémenté et testé de ce qui est simulé ou planifié.

---

## 18. Glossaire et références internes

### 18.1 Glossaire technique et métier
- **Anti-Passback :** règle métier interdisant qu'une même carte soit validée positivement plusieurs fois de suite sur une même borne à l'intérieur d'une fenêtre temporelle configurable (`AntiPassback:WindowSeconds`, 30 secondes par défaut).
- **Commit ambigu (Post-COMMIT failure) :** situation dans laquelle la base de données PostgreSQL a effectivement validé (`COMMIT`) une transaction, mais où une erreur réseau ou applicative survient avant que l'application ne reçoive ou ne traite la confirmation, rendant incertain l'état de la transaction du point de vue du client.
- **Edge-to-Cloud :** architecture cible de billettique dans laquelle les terminaux embarqués disposent d'une capacité de décision autonome hors-ligne avec synchronisation différée vers le serveur central.
- **Idempotence :** propriété garantissant qu'un même événement de validation `(TerminalId, EventId)` transmis plusieurs fois produit exactement le même effet financier qu'une transmission unique (un seul débit) et renvoie la décision initiale (`duplicate=true`).
- **Millime :** sous-unité monétaire entière utilisée dans le projet ($1\text{ TND} = 1\,000\text{ millimes}$), permettant d'effectuer tous les calculs tarifaires en nombres entiers (`int`).
- **Migrateur (`db-migrator`) :** conteneur ponctuel (*one-shot*) chargé d'appliquer les migrations de schéma EF Core et le provisionnement des privilèges SQL avec le rôle privilégié `janus_app`, puis de s'arrêter avant le démarrage de l'API publique.
- **Moindre privilège (*Least Privilege*) :** principe de sécurité selon lequel le compte d'exécution de l'API (`janus_runtime`) ne dispose que des permissions DML strictement nécessaires (`SELECT, INSERT` et `UPDATE` uniquement sur `Cards`), sans aucun droit DDL, `DELETE` ou `TRUNCATE`.
- **Réconciliation en nouveau scope DI :** mécanisme consistant, après une erreur lors du `CommitAsync()`, à abandonner le `JanusDbContext` courant et à ouvrir un nouveau scope d'injection de dépendances (`IServiceScopeFactory.CreateAsyncScope()`) pour vérifier sur une connexion saine si l'événement a été persisté dans PostgreSQL.
- **`SQLSTATE` :** code normalisé sur 5 caractères retourné par PostgreSQL pour qualifier une erreur (ex. `23505` violation d'unicité, `28P01` échec d'authentification par mot de passe, `40001` échec de sérialisation, `40P01` deadlock, `42501` privilège insuffisant, `55P03` dépassement de `lock_timeout`, `57014` dépassement de `statement_timeout`).
- **Verrouillage pessimiste (`SELECT ... FOR UPDATE`) :** instruction SQL verrouillant en écriture la ligne lue dans `Cards` pendant toute la durée de la transaction, sérialisant ainsi les opérations concurrentes sur une même carte.

### 18.2 Références internes du dépôt
- Orchestration et conteneurs : [`compose.yaml`](compose.yaml), [`.env.example`](.env.example), [`src/Janus.Api/Dockerfile`](src/Janus.Api/Dockerfile), [`src/Janus.Web/Dockerfile`](src/Janus.Web/Dockerfile), [`src/Janus.Web/nginx.conf`](src/Janus.Web/nginx.conf)
- Domaine : [`src/Janus.Domain/`](src/Janus.Domain/) (entités, `ValidationPolicy`, `CreditPolicy`, `LedgerIdempotencyKeys`, règle hors ligne `Subscriptions/SubscriptionValidationPolicy`) et ses tests [`tests/Janus.Domain.Tests/`](tests/Janus.Domain.Tests/).
- Backend API et sécurité : [`src/Janus.Api/Program.cs`](src/Janus.Api/Program.cs), [`src/Janus.Api/Features/`](src/Janus.Api/Features/), [`src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs`](src/Janus.Api/Infrastructure/Persistence/FinancialTransactionRunner.cs), [`src/Janus.Api/Observability/JanusMetrics.cs`](src/Janus.Api/Observability/JanusMetrics.cs), [`src/Janus.Api/Security/JanusTokenAuthHandler.cs`](src/Janus.Api/Security/JanusTokenAuthHandler.cs), [`src/Janus.Api/Security/JanusAuthorizationMiddlewareResultHandler.cs`](src/Janus.Api/Security/JanusAuthorizationMiddlewareResultHandler.cs), [`src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs`](src/Janus.Api/Security/PostgresLeastPrivilegeProvisioner.cs), [`scripts/init-postgres-least-privilege.sh`](scripts/init-postgres-least-privilege.sh)
- Migrations EF Core : [`src/Janus.Api/Migrations/`](src/Janus.Api/Migrations/)
- Frontend Angular 22 : [`src/Janus.Web/package.json`](src/Janus.Web/package.json), [`src/Janus.Web/src/app/`](src/Janus.Web/src/app/)
- Supervision et observabilité : [`monitoring/prometheus/prometheus.yml`](monitoring/prometheus/prometheus.yml), [`monitoring/grafana/dashboards/janus-overview.json`](monitoring/grafana/dashboards/janus-overview.json)
- Tests et simulateurs : [`tests/Janus.Api.Tests/`](tests/Janus.Api.Tests/), [`tests/test_api.py`](tests/test_api.py), [`tests/verify_metrics.py`](tests/verify_metrics.py), [`simulator/demo_scenario.py`](simulator/demo_scenario.py), [`simulator/janus_simulator.py`](simulator/janus_simulator.py)
- Pipeline CI/CD : [`.github/workflows/ci.yml`](.github/workflows/ci.yml)

---

*Auteur : Nacef Moula (`nacef.moula@esprit.tn`) — Projet de Fin d'Études (PFE), ESPRIT.*
