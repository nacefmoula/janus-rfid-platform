# JANUS — Architecture technique

> **État :** `main` au commit `e301a0b` (lot 5S.3c, PR #38), décembre 2026.
> **Public :** ingénieurs qui reprennent le projet, jury, futurs exploitants.
> **Principe de lecture :** chaque choix est suivi de sa **raison**. Les décisions structurantes ont un ADR dans [`docs/adr/`](adr/README.md).
> Les règles métier sont dans [REGLES_METIER.md](REGLES_METIER.md) ; l'état, les risques et la feuille de route dans [ANALYSE_PROJET.md](ANALYSE_PROJET.md).

---

## 1. Vue d'ensemble

JANUS est une plateforme de cartes sans contact, d'accès et de paiement. Le premier module livré est la **billettique de transport** : une borne présente l'UID d'une carte, le serveur décide, débite le porte-monnaie et trace tout. Les bornes et les cartes sont **simulées** (scripts Python et simulateur Angular) ; DESFire EV3 est prévu.

```mermaid
flowchart LR
    subgraph Clients
        T[Borne simulée<br/>Python / simulateur Angular]
        A[Administrateur<br/>SPA Angular]
        P[Prometheus]
    end
    subgraph Réseau frontend
        W[Nginx + SPA<br/>:4280]
    end
    subgraph API["Janus.Api (ASP.NET Core 10)"]
        MW[Pipeline : erreurs, routage, en-têtes proxy,<br/>authentification, limitation de débit, autorisation]
        F[Features : Validations, Wallet, Cards, Terminals,<br/>Organizations, Dashboard, Simulator, Health]
        R[FinancialTransactionRunner]
        D[Janus.Domain<br/>règles pures]
    end
    subgraph Réseau backend
        PG[(PostgreSQL 18)]
        M[db-migrator<br/>one-shot, rôle janus_app]
    end
    T -->|Bearer jeton de borne| API
    A --> W --> API
    P -->|Bearer dédié| API
    MW --> F --> R --> PG
    F --> D
    M -->|DDL + droits| PG
    API -->|DML minimal, rôle janus_runtime| PG
```

## 2. Pile technique et raisons

| Composant | Choix | Raison |
|---|---|---|
| Backend | ASP.NET Core 10, Minimal APIs, C# | Performances, typage fort, un seul langage pour le domaine, l'API et la future borne `Janus.Edge`. |
| ORM | EF Core 10 + Npgsql | Migrations versionnées ; le SQL brut reste possible pour les verrous (`FOR UPDATE`) et les triggers. |
| Base | PostgreSQL 18 | Transactions, verrous de ligne, contraintes `CHECK`, triggers, droits par colonne et RLS (prévue) : la base porte une partie des garanties. |
| Front | Angular 22.3, TypeScript 6, builders `@angular/build` | Composants standalone ; le bundler a quitté webpack au lot 5S.2 pour réduire la surface de dépendances vulnérables. |
| Observabilité | OpenTelemetry, Prometheus v2.54.1, Grafana 11.2.0 | Standard ouvert ; métriques à cardinalité bornée. |
| Conteneurs | Docker Compose, images non-root, `init: true` | Reproductibilité ; PID 1 correct pour les signaux. |
| CI | GitHub Actions, Trivy, SonarCloud | Voir §10. |

## 3. Organisation du code

```text
src/
├── Janus.Domain/            # Règles métier pures, aucune dépendance d'infrastructure
│   ├── Cards/               # TransitCard (statut, libellé, solde historique figé), CardStatus, CardOrganizationPolicy, CardAuditLog
│   ├── Wallet/              # Historique figé du porte-monnaie retiré (lot 7.3b) : WalletLedgerEntry, LedgerEntryTypes, LedgerIdempotencyKeys, FareTransaction
│   ├── Validations/         # ValidationPayloadFingerprint (format figé), ValidationEvent, NormalizeCardUid ; décision en ligne retirée au lot 7.3b
│   ├── Organizations/       # Organization, OrganizationCodes, OrganizationDefaults (DEMO-TRANSIT, Id 1)
│   ├── Terminals/           # Terminal, TerminalToken, TerminalAccessPolicy, TerminalTokenLifetime, audit
│   ├── Subscriptions/       # Abonnements (ADR-010, lot 7.0a, branché au 7.0b) : ServiceDayClock, HolidayCalendar, contrats, profils, SubscriptionValidationPolicy (6 étapes)
│   ├── Offline/             # CardLayout (capacités de la carte), CardCounterPolicy (compteur qui recule) ; règle porte-monnaie retirée au lot 7.0b
│   ├── Network/             # Référentiel du réseau (lot 7.1a) : NetworkCodes, LineVersionRules (version en vigueur, section par défaut), HolidaySchedule (journal des fériés), ReferentialChangeWindow, VersionSchedule
│   ├── Catalog/             # Catalogue (lot 7.1b) : ProfileRules et ProfileEndRule (fin d'un profil), ProductRules (périmètre), PriceGridRules (prix et frais)
│   ├── Holders/             # Porteurs et justificatifs (lot 7.1c) : HolderIdentityRules (identité minimale), HolderProofRules (référence, durée justifiée), codes motifs fermés
│   ├── EdgeSync/            # Réception des lots (6A.1, contrat v2 au 7.0b) : EdgePassageRules, EdgeDecisionFingerprint v2 ; règlement sans argent : EdgeSettlementPlanner, entités
│   └── JanusSchemaLimits.cs # Longueurs maximales partagées entre persistance et validation d'entrée
├── Janus.Api/
│   ├── Program.cs           # Racine de composition (52 lignes)
│   ├── Features/<Nom>/      # Endpoints + contrats, un dossier par fonctionnalité
│   ├── Infrastructure/      # Persistence (DbContext, runner, migrations, seed), ErrorHandling
│   ├── Security/            # Auth des jetons, politiques, limitation de débit, provisionneur PostgreSQL
│   ├── Configuration/       # Lecture bornée de la configuration, validation fail-fast au démarrage
│   ├── Observability/       # JanusMetrics, export Prometheus authentifié
│   └── Migrations/          # 17 migrations EF Core
├── Janus.CardSecurity/      # Cryptographie de carte partagée : AES-CMAC (RFC 4493), diversification AN10922, clés et sceau JANUS
├── Janus.Edge.Core/         # Borne (lots 6.0b-6.0c) : ports matériels, PassageProcessor, carte DESFire virtuelle, SAM logiciel
│   ├── Hardware/            # ICardReader, ISecureModule, IPassengerSignal, IEventJournal
│   ├── Processing/          # PassageProcessor : décision, journal « en cours », écriture carte, confirmation, signal
│   └── Simulated/           # VirtualDesfireCard, SoftwareSam, SimulatedCardReader, InMemoryEventJournal (+ pannes injectables)
└── Janus.Web/               # SPA Angular : dashboard, cartes, référentiel, audit, guichet et borne de démonstration
tests/                       # Janus.Domain.Tests, Janus.Edge.Conformance (kit), Janus.Edge.Tests, Janus.Api.Tests (PostgreSQL réel), test_api.py, verify_metrics.py
simulator/                   # demo_scenario.py (scénario de bout en bout, guichet et borne de démonstration)
monitoring/                  # Prometheus, Grafana (dashboard provisionné)
scripts/                     # init-postgres-least-privilege.sh
```

**Règle de dépendance :** `Janus.Domain` et `Janus.CardSecurity` ne référencent rien ; `Janus.Api` et `Janus.Edge.Core` référencent ces deux projets, jamais l'un l'autre (le sceau de carte est ainsi calculé par la borne et vérifié par la plateforme avec le même code) ; `Janus.Web` ne parle à l'API que par HTTP. Raison : le domaine doit pouvoir être exécuté ailleurs (tests sans base, et demain la borne autonome). Voir [ADR-001](adr/ADR-001-monolithe-modulaire-et-domaine-pur.md).

## 4. Pipeline HTTP

Ordre strict (modifié uniquement avec un test) : **gestionnaire d'exceptions → routage → en-têtes de proxy → authentification → limitation de débit → autorisation**.

- **Gestionnaire d'exceptions :** toute exception non gérée donne un 500 JSON générique avec `traceId`, jamais de pile ni de chaîne de connexion.
- **En-têtes de proxy (`X-Forwarded-*`) :** activés seulement si des proxies de confiance sont configurés (`ReverseProxy:TrustedProxies/TrustedNetworks`), avec `ForwardLimit = 1`. Raison : empêcher un client d'usurper son IP pour contourner la limitation de débit. Nginx écrase `X-Forwarded-For` avec `$remote_addr`.
- **Authentification avant limitation de débit :** les limiteurs sont partitionnés **par identité authentifiée**. Les requêtes anonymes partagent un quota par IP.
- **Limitation de débit :**

| Politique | Partition | Défaut |
|---|---|---|
| Globale (anonyme) | IP | 30 req/s, fenêtre glissante |
| `ValidationsPolicy` | borne | seau de jetons : 30 req/s, rafale de 60 (absorbe la reprise d'un tampon hors ligne) |
| `AdminPolicy` | identité admin | 15 req/s |
| `CardsReadPolicy` | identité | 60 req/s |

Les valeurs se règlent par configuration. Le rejet est un 429 JSON `rate_limit_exceeded`.

## 5. Authentification et autorisation

| Identité | Mécanisme | Droits |
|---|---|---|
| **Borne** | Jeton opaque `jt_…` recherché par son **empreinte SHA-256** dans `Terminals`, sans cache. Contrôle de révocation, d'expiration et de suspension d'organisation. | rôle `Terminal` : `validations:create`, `cards:read`. Le principal porte `OrganizationId` et le code de la borne. |
| **Administrateur de plateforme** | Jeton statique de configuration, comparé en **temps constant** (`CryptographicOperations.FixedTimeEquals`). | rôle `Admin` : `cards:admin`, `cards:read`, `audit:read`, `metrics:scrape`, `dashboard:read`. |
| **Collecteur Prometheus** | Jeton statique dédié. | `metrics:scrape` uniquement. |

Politiques : `TerminalOnly`, `AdminOnly`, `CardsRead`, `DashboardRead` (Admin), `AuditRead` (Admin), `MetricsScrape`. La synthèse financière (`/api/dashboard/summary`) est réservée aux administrateurs : **les bornes ne voient jamais de soldes ni d'agrégats financiers** (lot 3C).

Les échecs d'authentification et d'autorisation incrémentent des métriques à raisons bornées et sont journalisés en Warning, sans secret. Les messages 401/403 sont des JSON contextualisés.

**Pourquoi deux mécanismes ?** Les bornes sont nombreuses, enrôlées dynamiquement et doivent se révoquer instantanément : elles vivent en base. L'administrateur et le collecteur sont des identités de plateforme, peu nombreuses : un secret de configuration suffit **pour l'instant** ; le remplacement par des opérateurs nominatifs est le lot 5B ([ADR-007](adr/ADR-007-isolation-multi-organisation-rls.md)).

## 6. Modèle de données

```mermaid
erDiagram
    Organizations ||--o{ Cards : "OrganizationId"
    Organizations ||--o{ Terminals : "OrganizationId"
    Cards ||--o{ FareTransactions : "(CardId, OrganizationId) FK composite"
    Cards ||--o{ WalletLedgerEntries : "(CardId, OrganizationId) FK composite"
    Cards ||..o{ CardAuditLogs : "CardUid logique"
    Cards ||..o{ Validations : "CardUid logique"
    Terminals ||..o{ Validations : "TerminalId = Code (logique)"
    Terminals ||--o{ TerminalAuditLogs : "TerminalId"
    Validations ||--o| EdgePassages : "ValidationId"
    Cards |o--o{ EdgePassages : "(CardId, OrganizationId) FK composite, NULL si carte inconnue"
    EdgePassages |o--o{ EdgeAnomalies : "EdgePassageId"
    Terminals ||..o{ EdgeBatches : "TerminalId = Code (logique)"
    Organizations ||--o{ NetworkLines : "OrganizationId"
    NetworkLines ||--o{ NetworkLineVersions : "(LineId, OrganizationId) FK composite"
    NetworkLineVersions ||--o{ NetworkSections : "(LineVersionId, OrganizationId) FK composite"
    Organizations ||--o{ PublicHolidayEvents : "OrganizationId"
    Organizations ||--o{ Profiles : "OrganizationId"
    Profiles ||--o{ ProfileVersions : "(ProfileId, OrganizationId) FK composite"
    Organizations ||--o{ Products : "OrganizationId"
    Products ||--o{ ProductSections : "(ProductId, OrganizationId) FK composite"
    Organizations ||--o{ PriceGrids : "OrganizationId"
    PriceGrids ||--o{ PriceGridEntries : "(PriceGridId, OrganizationId) FK composite"
    Products ||--o{ PriceGridEntries : "(ProductId, OrganizationId) FK composite"
    Profiles ||--o{ PriceGridEntries : "(ProfileId, OrganizationId) FK composite"
    Organizations ||--o{ Holders : "OrganizationId"
    Holders ||--o{ HolderProofs : "(HolderId, OrganizationId) FK composite"
    Profiles ||--o{ HolderProofs : "(ProfileId, OrganizationId) FK composite"
    HolderProofs ||--o| HolderProofWithdrawals : "(ProofId, OrganizationId) FK composite"
    Holders ||--o{ HolderAuditLogs : "(HolderId, OrganizationId) FK composite"
    Terminals ||--o{ Sales : "(CounterId, OrganizationId) FK composite, guichet"
    Cards |o--o{ Sales : "(CardId, OrganizationId) FK composite"
    Holders |o--o{ Sales : "(HolderId, OrganizationId) FK composite"
    HolderProofs |o--o{ Sales : "(ProofId, OrganizationId) FK composite"
    Sales |o--o{ Sales : "vente d'origine d'une reconstitution"
    Terminals ||--o{ SaleBatches : "(CounterId, OrganizationId) FK composite"
    Sales |o--o{ SaleAnomalies : "SaleId (NULL pour un refus)"
    Cards ||--o| CardHolders : "un porteur par carte"
    Holders ||--o{ CardHolders : "(HolderId, OrganizationId) FK composite"
    Sales |o--o| EdgeSettlements : "SaleId, écriture carte réglée"
```

| Table | Rôle | Garanties en base |
|---|---|---|
| `Organizations` | Clients de la plateforme | `CK_Organizations_Code` (format), statut 0/1 |
| `Cards` | Carte et **solde courant** | `Uid` unique, `CK_Cards_BalanceMillimes_NonNegative`, clé alternative `(Id, OrganizationId)`, trigger d'identité immuable |
| `Validations` | Chaque passage (accepté ou rejeté) | **Unique `(TerminalId, EventId)`** ; index `(TerminalId, CardUid, Decision, ReceivedAt)` pour l'anti-passback |
| `FareTransactions` | Registre des débits de validation | Unique `(TerminalId, EventId)`, FK composite vers la carte |
| `WalletLedgerEntries` | **Journal comptable unique, append-only** | Unique `IdempotencyKey`, montant non nul, solde après ≥ 0, type fermé, FK composite, triggers |
| `CardAuditLogs` | Audit administratif des cartes | Append-only (triggers) |
| `Terminals` | Bornes enrôlées (empreinte du jeton, jamais le jeton) | `Code` et `TokenHash` uniques, formats vérifiés, cohérence de révocation, identité immuable, jamais supprimée |
| `TerminalAuditLogs` | Audit des bornes | Append-only (triggers) |
| `EdgePassages` | Détail d'un passage reçu par lot (décision de la borne, preuve de la carte, soldes déclarés, statut du MAC) | Append-only (triggers), `ValidationId` unique, preuve exactement sur les écritures confirmées, FK composite vers la carte |
| `EdgeAnomalies` | Anomalies détectées à la réception | Append-only (triggers), type fermé |
| `EdgeBatches` | Lots reçus et leurs résultats, pour le rejeu | Append-only (triggers), unique `(TerminalId, BatchId)` |
| `NetworkLines` | Identité d'une ligne du réseau (lot 7.1a) | Append-only (triggers), code unique par organisation, format vérifié |
| `NetworkLineVersions` | Version datée d'une ligne : nom, statut, journée d'effet | Append-only (triggers), unique `(LineId, Version)`, statut fermé, FK composite vers la ligne |
| `NetworkSections` | Sections ordonnées d'une version (la première est la section par défaut) | Append-only (triggers), position et code uniques dans la version, FK composite vers la version |
| `PublicHolidayEvents` | Journal des jours fériés (ajout, retrait, déplacement) | Append-only (triggers), action fermée, `MovedFrom` seulement sur un ajout |
| `Profiles` | Identité d'un profil (lot 7.1b) : code et nature immuables | Append-only (triggers), code unique par organisation, nature fermée |
| `ProfileVersions` | Version datée d'un profil : nom, statut, fin d'année | Append-only (triggers), unique `(ProfileId, Version)`, fin d'année complète et valide chaque année, FK composite |
| `Products` | Produit vendu : durée, variante, tout le réseau ou non | Append-only (triggers), code unique par organisation, durée et variante fermées |
| `ProductSections` | Sections couvertes par un produit (ligne et section par leur code) | Append-only (triggers), unique `(ProductId, LineCode, SectionCode)`, FK composite |
| `PriceGrids` | Grille de prix versionnée et frais de nouvelle carte | Append-only (triggers), unique `(OrganizationId, Version)`, frais de 0 à 1 000 000 millimes |
| `PriceGridEntries` | Prix d'un couple produit et profil dans une grille | Append-only (triggers), unique `(PriceGridId, ProductId, ProfileId)`, prix de 0 à 1 000 000 millimes, FK composites |
| `Holders` | Porteur (lot 7.1c) : nom, prénom, date de naissance, révision | Seules la rectification et l'effacement modifient l'identité (droits de colonne et trigger) ; effacé si et seulement si l'identité est vide ; unique `(OrganizationId, RequestId)` ; jamais supprimé |
| `HolderProofs` | Justificatif : profil justifié, référence (jamais une copie), émetteur, journée du contrôle et dernière journée justifiée | Seuls la référence et l'émetteur changent, effacés avec le porteur ; aucun ajout pour un porteur effacé ; unique `(OrganizationId, RequestId)` ; FK composites |
| `HolderProofWithdrawals` | Retrait d'un justificatif | Append-only (triggers), un retrait par justificatif, code motif fermé |
| `HolderAuditLogs` | Audit des porteurs, sans valeur personnelle | Append-only (triggers), action et code motif fermés, noms de champs seulement |
| `Sales` | Journal des ventes au guichet (lot 7.2a) : ligne signée, empreinte, résultat, écriture carte | Append-only (triggers), unique `(CounterId, SaleNumber)`, type et résultat fermés, montant de 0 à 1 000 000 millimes, empreintes et signature en hexadécimal, forme d'une écriture carte, d'un contrat et d'une reconstitution, FK composites |
| `SaleBatches` | Lots de ventes reçus et leurs résultats, pour le rejeu | Append-only (triggers), unique `(CounterId, BatchId)` |
| `SaleAnomalies` | Refus et anomalies des ventes | Append-only (triggers), type fermé |
| `CardHolders` | Lien carte-porteur, posé une fois | Append-only (triggers), unique `CardId`, FK composites |

**Décisions de modélisation**

- **Montants en millimes entiers (`int`/`long`), jamais de flottant ni de décimal.** Raison : exactitude des sommes, pas d'arrondi ; 1 TND = 1 000 millimes. Plafond `int.MaxValue` contrôlé à chaque crédit.
- **Pas de clé étrangère de `Validations` vers `Cards`** : la validation d'une carte inconnue doit pouvoir être enregistrée (`UNKNOWN_CARD`) sans carte.
- **Statuts stockés en entier** avec `CHECK` pour les tables récentes (`Terminals`, `Organizations`).
- **`Validations.ReceivedAt`** (horloge serveur) est la référence de l'anti-passback ; `OccurredAt` (déclaré par la borne) est informatif.
- **Référentiel versionné, jamais réécrit (lot 7.1a).** Une modification d'une ligne est une nouvelle version, qui prend effet au plus tôt à la journée de service suivante ; le calendrier des fériés est le résultat d'un journal. Raison : les journées déjà commencées restent jugées avec le référentiel qui était en vigueur, et l'historique sert de base au paquet descendant signé du lot 7.4. Les publications d'une organisation sont sérialisées par un verrou consultatif transactionnel `(20261209, OrganizationId)` ; une version de base (`baseVersion`) refuse les publications faites sur un état dépassé (`409 stale_version`).
- **Porteurs : la seule exception à l'ajout seul (lot 7.1c).** La loi organique n° 2004-63 donne un droit de rectification et impose de détruire les données personnelles quand le but est atteint : une table en ajout seul ne le permet pas. L'identité d'un porteur et la référence de ses justificatifs sont donc modifiables, mais seulement par les colonnes listées dans `v_column_updates`, et des triggers limitent ces modifications à la rectification (révision + 1) et à l'effacement (définitif). Tout le reste (retraits, audit) reste en ajout seul, et l'audit ne contient aucune valeur personnelle. Les écritures d'un porteur verrouillent sa ligne (`SELECT ... FOR UPDATE`) au lieu du verrou de l'organisation.
- **Catalogue versionné, prix jamais rétroactifs (lot 7.1b).** Profils et grilles de prix suivent la même règle (version datée, au plus tôt le lendemain, même verrou consultatif) ; un produit ne change jamais. Le périmètre d'un produit cite lignes et sections **par leur code** et est vérifié contre la dernière version publiée de chaque ligne : une section retirée plus tard n'invalide aucun produit ni aucun abonnement vendu. Le plafond de 1 000 TND d'un prix est un contrôle contre la faute de frappe, doublé d'une contrainte `CHECK`.

## 7. Cycle de vie du schéma et des droits

1. `db` démarre ; `scripts/init-postgres-least-privilege.sh` crée le rôle runtime à la première initialisation.
2. `db-migrator` (rôle `janus_app`) applique les migrations sous verrou consultatif, puis ré-applique de façon idempotente les triggers et les droits (`PostgresLeastPrivilegeProvisioner`), puis termine (code 0 ou 1).
3. `api` ne démarre qu'après le succès du migrateur et se connecte avec `janus_runtime`.

Détails et raisons : [ADR-004](adr/ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md).

**Les 17 migrations** : `InitialCreate`, `AddFareTransactionsAndBalance`, `AddCardAuditLogs`, `AddAntiPassbackIndexOnValidations`, `AddCheckConstraintBalanceNonNegative`, `AddCardAuditLogsProtectionTrigger`, `AddWalletLedger` (reprise des soldes en `OPENING_BALANCE`), `AddOrganizationsAndTerminals` (organisation de reprise, `OrganizationId` partout sans `UPDATE`, FK composites, triggers), `AddEdgeBatchReception` (lot 6A.1), `AddEdgeSettlement` (lot 6A.2), `EdgePassagesContractV2` (lot 7.0b, historique v1 conservé), `AddNetworkReferential` (lot 7.1a), `AddCatalogAndPrices` (lot 7.1b), `AddHoldersAndProofs` (lot 7.1c), `AddCountersAndSales` (lot 7.2a), `AddCardLossDeclarations` (lot 7.2b-2) et `FreezeLegacyWallet` (lot 7.3b : journal et débits historiques en lecture seule, solde figé). Détail de chacune : README §7.3.

## 8. Flux principaux

### 8.1 Validation d'un passage (retirée au lot 7.3b)

> **Historique.** `POST /api/validations` est retirée au lot 7.3b (ADR-010 §10.4) : la borne décide hors ligne (§8.1 bis) et envoie ses passages par lots. Le diagramme ci-dessous décrit le flux tel qu'il existait jusqu'au lot 7.3a.

```mermaid
sequenceDiagram
    autonumber
    participant B as Borne
    participant MW as Pipeline
    participant V as ValidationEndpoints
    participant R as FinancialTransactionRunner
    participant PG as PostgreSQL

    B->>MW: POST /api/validations (Bearer jt_…)
    MW->>PG: empreinte du jeton → borne, organisation, statut
    MW->>MW: limitation de débit (par borne), autorisation
    MW->>V: requête
    V->>V: forme (eventId, cardUid, eventType), tarif, UID normalisé, empreinte SHA-256
    V->>R: FinancialOperation
    R->>PG: pré-contrôle idempotence (TerminalId, EventId)
    alt déjà connu
        R-->>B: 200 duplicate=true (même empreinte) ou 409
    else nouveau
        R->>PG: BEGIN + lock_timeout/statement_timeout
        R->>PG: SELECT carte WHERE Uid ET OrganizationId FOR UPDATE
        R->>PG: anti-passback (validation acceptée récente, même borne)
        R->>R: ValidationPolicy.Decide
        opt accepté
            R->>PG: carte.Debit + FareTransactions + WalletLedgerEntries (fare:…)
        end
        R->>PG: INSERT Validations (toujours) puis COMMIT
        R-->>B: 200 {decision, reason, balanceMillimes, amountDebited}
    end
```

Une carte d'une autre organisation est traitée comme inconnue. En cas d'échec autour du `COMMIT`, voir la réconciliation ([ADR-002](adr/ADR-002-ecritures-financieres-transactionnelles.md) §2.3).

### 8.1 bis Passage sur une borne autonome (lot 6.0b, simulé)

`PassageProcessor` déroule un passage sans réseau (ADR-009 §2.2) :

1. le lecteur détecte la carte (UID connu dès l'anticollision) ;
2. le SAM authentifie la carte par défi-réponse avec sa clé diversifiée (AN10922) ; SAM absent ou échec : refus ;
3. la carte est lue (environnement, contrats, derniers passages, compteur de transactions) ; le SAM vérifie les sceaux d'environnement et de contrat (`VerifyCardData`, sinon `CARD_DATA_INVALID`, lot 7.0b), puis `SubscriptionValidationPolicy.Decide` (règle en 6 étapes de l'ADR-010) calcule la décision, en comparant le compteur lu au dernier compteur connu de la borne (`ICardCounterHistory`) ;
4. sans écriture carte : l'événement est journalisé comme définitif, puis le signal est allumé ;
5. avec écriture carte : l'événement est d'abord journalisé **« en cours »** ; si le journal est indisponible, la carte n'est **pas** écrite et le signal est rouge (`JOURNAL_UNAVAILABLE`, borne en défaut) ;
6. l'enregistrement de passage (heure, ligne, section, emplacement du contrat) est validé en une transaction carte ; la carte incrémente son compteur et calcule son sceau de transaction v2 (lot 7.0b ; avant : crédits d'actions, débit et fichier 05) ;
7. carte retirée : rien n'est écrit, l'événement passe à « abandonné » (`CARD_WRITE_ABORTED`) et le signal est rouge ;
8. sinon l'événement est confirmé avec la preuve de la carte, puis le signal suit la décision. Si la confirmation échoue, le voyageur a payé : signal selon la décision, borne en défaut, trace « en cours » conservée.

Le format du sceau et l'authentification sont des formats de simulation JANUS ; les adaptateurs réels (lot 6E) les remplaceront derrière les mêmes ports.

La borne enregistre le plus grand compteur vu par carte, lu ou issu d'une preuve ; il ne recule jamais. L'historique est en mémoire jusqu'au lot 6C (SQLite) et se perd au redémarrage.

**Kit de conformité (lots 6.0c et 7.0b).** `tests/Janus.Edge.Conformance` contient les cas d'erreur volontaires (K01 à K10 et K13 à K20, voir [REGLES_METIER §8.3](REGLES_METIER.md)) écrits contre `IConformanceTestBed` : lecteur, SAM, émission et inspection des cartes, injections (carte retirée, clone sans clés, état antérieur restauré, SAM absent, contrat ou profil falsifié, contrat transplanté), historique des compteurs. Le journal, le signal et l'horloge appartiennent au kit. `Janus.Edge.Tests` l'exécute sur le banc simulé ; le lot 6E ajoutera un banc PC/SC qui rejouera les mêmes cas.

### 8.1 ter Réception d'un lot de passages (lot 6A.1)

`POST /api/terminals/me/validation-batches` (`EdgeBatchEndpoints`, politique `TerminalOnly`) :

1. corps lu dans une limite de 256 Kio (`413`), JSON et enveloppe contrôlés (`400`, au plus 500 événements) ; SAM central indisponible : `503` ;
2. empreinte SHA-256 du contenu ; si `(TerminalId, BatchId)` existe déjà dans `EdgeBatches`, les résultats stockés sont renvoyés, ou `409` si le contenu diffère (un lot v1 stocké avant le lot 7.0b est comparé à son empreinte v1, calculée par le contrat v1 figé `LegacyEdgeBatchEventV1`) ;
3. limiteur par borne, un jeton par événement (`429`) ;
4. chaque événement, dans l'ordre de sa séquence, est converti (`EdgeBatchEventMapper` ; un champ v1 donne `legacy_format`) puis contrôlé (`EdgePassageRules.Validate`, contrat v2), et un événement invalide reçoit `INVALID` sans écriture ;
5. sinon une `FinancialOperation` passe par `FinancialTransactionRunner` : recherche d'un événement déjà validé (`DUPLICATE` ou `CONFLICT` selon `ValidationPayloadFingerprint` et `EdgeDecisionFingerprint`), vérification du sceau v2 par `ICentralSecureModule` avec le code de la borne authentifiée, `EdgePassageRules.Inspect` (anomalies, heure corrigée, journée de service recalculée par `ServiceDayClock`), puis insertion de `Validations`, `EdgePassages` et `EdgeAnomalies` dans une seule transaction ;
6. les résultats sont enregistrés dans `EdgeBatches` ; si deux envois concurrents du même lot se croisent, le perdant renvoie les résultats du gagnant.

Une erreur de transaction non récupérable (`503`) interrompt le lot entier ; les événements déjà enregistrés reviendront en `DUPLICATE` au rejeu.

7. lots 6A.2 et 7.0b : `EdgeSettlementService.SettleBatchAsync` règle ensuite chaque carte touchée, sans argent (voir §8.1 quater). La réponse est celle de l'étape 6, et un règlement en échec ne la change pas.

### 8.1 quater Règlement d'une carte (lot 6A.2, sans argent depuis le lot 7.0b)

`EdgeSettlementService.SettleCardAsync`, une `FinancialOperation` par carte :

1. `SELECT … FOR NO KEY UPDATE` sur la carte : sérialise les règlements de la carte entre eux et avec les opérations en ligne (`FOR UPDATE`), sans bloquer l'enregistrement concurrent de ses passages (clé étrangère `EdgePassages → Cards`, verrou `KEY SHARE`) ;
2. lecture, après le verrou, des écritures à régler (confirmées, sceau valide, sans ligne `EdgeSettlements`), du dernier compteur réglé et des compteurs déjà portés ;
3. `EdgeSettlementPlanner.Plan` (fonction pure de `Janus.Domain`) rend les étapes : passage réglé, trou comblé, passage en retard ou compteur en double, avec leurs anomalies ;
4. écriture des anomalies et des lignes `EdgeSettlements`, sans montant (solde de la carte recopié avant et après, `LedgerWatermark` à 0) ; COMMIT. Depuis le lot 7.0b, aucune écriture au journal, dans `FareTransactions` ni sur le solde.

Les index uniques de `EdgeSettlements` (passage, compteur, trou) servent de second filet. `EdgeSettlementSweeper` (`BackgroundService`, toutes les `EdgeSettlement__SweepIntervalMinutes` minutes) appelle `SweepAsync`, qui règle au plus 1 000 cartes en attente par passage.

### 8.2 Recharge (retirée au lot 7.3b)

`POST /api/cards/{uid}/credits` (crédit delta idempotent par `operationId`, [ADR-003](adr/ADR-003-journal-comptable-append-only.md)) est retirée au lot 7.3b. Le journal `WalletLedgerEntries` et `FareTransactions` restent lisibles (`GET /api/cards/{uid}/ledger`, administrateur) et sont gelés : lecture seule pour `janus_runtime` (`v_read_only_tables` du provisionneur et du script d'initialisation) et déclencheurs `trg_freeze_*` pour tous les rôles.

### 8.3 Publication du référentiel et du catalogue (lots 7.1a et 7.1b)

`POST /api/organizations/{code}/lines` (puis `…/lines/{lineCode}/versions`), `POST /api/organizations/{code}/holidays` (puis `…/{day}/move` et `…/{day}/removal`), et depuis le lot 7.1b `…/profiles`, `…/products` et `…/price-grids`, administrateur seul : validation par `LineVersionRules`, `HolidaySchedule`, `ProfileRules`, `ProductRules` ou `PriceGridRules` dans `Janus.Domain` (journée en cours donnée par `ServiceDayClock`), puis transaction courte (`ReferentialTransaction`) qui prend le verrou consultatif de l'organisation, relit l'état (dernière version, calendrier courant), refuse ou insère, et valide. Les bornes ne lisent pas encore ce référentiel : il descendra dans le paquet signé du lot 7.4.

### 8.3 bis Porteurs et justificatifs (lot 7.1c)

`POST /api/organizations/{code}/holders` (création), `…/holders/search` (recherche, nom dans le corps), `PUT …/holders/{id}/identity` (rectification), `POST …/holders/{id}/proofs`, `…/proofs/{proofId}/withdrawal` et `…/holders/{id}/erasure`, administrateur seul : validation par `HolderIdentityRules` et `HolderProofRules` dans `Janus.Domain`, puis transaction courte (`ReferentialTransaction` sans le verrou de l'organisation) qui verrouille la ligne du porteur, relit son état (effacé, révision), refuse ou écrit, et ajoute la ligne d'audit. L'effacement écrit d'abord le porteur, puis ses justificatifs : le trigger n'accepte l'effacement d'une référence que pour un porteur déjà effacé.

### 8.3 ter Vente au guichet (lot 7.2a)

`POST /api/counters/me/sale-batches` (rôle `Counter`) : le guichet est relu depuis son jeton (type `COUNTER`, clé publique du journal), le corps est lu avec une taille bornée, un lot déjà reçu est rejoué depuis `SaleBatches`. Les ventes sont traitées par numéro croissant : forme et signature (`SaleJournalFormat`, sans transaction ; un refus écrit seulement une `SaleAnomalies`), puis une opération `FinancialTransactionRunner` par vente : verrou consultatif du guichet, vente déjà reçue (`DUPLICATE` ou `CONFLICT`), chaînage (`SaleSequenceRules`), références de la même organisation, verrou de la carte (`FOR NO KEY UPDATE`), faits relus (profil, produit, grille, justificatif, lien, emplacements, vente d'origine), décision de `SaleInspector` dans `Janus.Domain`, puis écriture de `Cards` (émission), `Sales`, `CardHolders` et `SaleAnomalies`. Le lot est enregistré, puis chaque carte écrite par une vente au sceau valide est réglée (`EdgeSettlementService`, ventes et passages dans une même suite). La tâche périodique de règlement lève aussi `CONTRACT_WITHOUT_SALE` (`ContractWithoutSaleDetector`, une instruction `INSERT … SELECT … ON CONFLICT DO NOTHING`).

Le guichet de démonstration (`/api/simulator/counter/cards`, `/sales`, `/profile-renewals`) exige en plus un `requestId` par demande : renvoyée par le navigateur après une coupure, elle rend la vente déjà faite (`duplicate: true`). Les identifiants sont en mémoire, sous le verrou du guichet, et perdus au redémarrage comme les cartes virtuelles.

### 8.4 Enrôlement et révocation d'une borne

`POST /api/organizations/{code}/terminals` génère le jeton, écrit l'empreinte, l'audit et renvoie le jeton **une seule fois**. `POST /api/terminals/{code}/revocation` verrouille la ligne, révoque et audite, avec un motif obligatoire ([ADR-005](adr/ADR-005-organisations-et-bornes-enrolees.md)).

## 9. Observabilité

Métriques OpenTelemetry exposées sur `/metrics` (jeton dédié) et collectées toutes les 2 s :

| Métrique | Labels | Usage |
|---|---|---|
| `janus_validations_total` | `decision`, `reason`, `duplicate` | Volume et motifs de refus |
| `janus_validation_duration_seconds` | `decision` | Latence |
| `janus_fare_amount_millimes_total` | aucun | Recettes |
| `janus_security_auth_failures_total` | `endpoint` normalisé, `reason` | Attaques et jetons invalides |
| `janus_security_authz_denials_total` | `endpoint`, `policy` | Accès refusés |
| `janus_db_transaction_events_total` | `operation`, `outcome` | Conflits, retries, commits ambigus récupérés |
| `janus_edge_batch_events_total` | `result` | Événements reçus par lot, par résultat |
| `janus_edge_anomalies_total` | `type` | Anomalies de réception, par type |

**Cardinalité bornée :** jamais d'UID de carte, d'`eventId`, d'`operationId` ni de code de borne en label (le nombre de bornes n'est plus borné depuis le lot 5A). `SecurityPathHelper` ramène tout chemin à une liste fermée, et `tests/verify_metrics.py` vérifie l'absence de ces labels. Le suivi par borne se fait en SQL.

Le compteur `conflictValidations` du tableau de bord est **statique en mémoire** (faux en multi-instance, remis à zéro au redémarrage) : dette connue, la source fiable est la métrique Prometheus.

Sondes : `/health` (sans dépendance), `/health/live`, `/health/ready` (connexion à PostgreSQL, timeout de 2 s).

## 10. Déploiement local et CI

**Compose (6 services, 2 réseaux)** : `db`, `db-migrator`, `api`, `web`, `prometheus`, `grafana`. Réseaux `backend_net` (base) et `frontend_net`. Ports exposés sur `127.0.0.1` sauf le web (`:4280`). Limites CPU et mémoire par service. Le jeton de Prometheus passe par un secret Docker (`bearer_token_file`).

**CI (`.github/workflows/ci.yml`, 5 jobs)** : 1. build .NET Release et tests de domaine ; 2. tests Angular (Chrome sans interface) et build de production ; 3. intégration (pile compose isolée, `dotnet test`, `test_api.py`, `demo_scenario.py`, `verify_metrics.py`) ; 4. Trivy sur les deux images (bloque sur les failles CRITICAL corrigeables) ; 5. SonarCloud (ignoré si le jeton est absent). Actions épinglées par SHA.

## 11. Limites techniques actuelles

Voir le détail et les priorités dans [ANALYSE_PROJET.md](ANALYSE_PROJET.md) §6. En résumé : pas de TLS, administrateur unique et statique, rôle de migration superutilisateur dans l'image locale, isolation applicative seulement (pas de RLS), cartes et lecteurs simulés, un aller-retour serveur par passage.
