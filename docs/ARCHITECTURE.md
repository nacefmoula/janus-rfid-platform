# Janus : architecture technique

> **État :** refonte complète, décembre 2026 ([plan](PLAN_REFONTE.md)).
> **Public :** ingénieurs qui reprennent le projet, jury, futurs exploitants.
> **Principe de lecture :** chaque choix est suivi de sa **raison**. Les décisions structurantes ont un ADR dans [`docs/adr/`](adr/README.md).
> Les règles métier sont dans [REGLES_METIER.md](REGLES_METIER.md) ; l'état, les risques et la suite dans [ANALYSE_PROJET.md](ANALYSE_PROJET.md).

---

## 1. Vue d'ensemble

Janus est une plateforme de billettique de transport. Les abonnements sont vendus au guichet et écrits sur la carte ; la borne décide seule, sans réseau, puis envoie ses passages ; la plateforme vérifie, règle, montre et comptabilise. Les cartes et les modules de sécurité sont **simulés** (`Janus.Edge.Core`) ; le programme de la borne et la lecture par un vrai lecteur existent ([ADR-016](adr/ADR-016-programme-de-la-borne.md)).

```mermaid
flowchart LR
    subgraph Personnes
        N[Responsable, guichet, comptable,<br/>contrôleur, voyageur, plateforme]
    end
    subgraph Équipements
        E[Borne ou guichet<br/>certificat et jeton]
    end
    subgraph Réseau frontend
        W[nginx et site Angular<br/>8080 local, 8443 HTTPS, 8444 équipements]
        P[Prometheus, Grafana]
    end
    subgraph API["Janus.Api (ASP.NET Core 10)"]
        MW[Pipeline : erreurs, en-têtes, routage, certificat,<br/>proxy, identité, débit, droits, session]
        F[Features : une tranche par fonctionnalité]
        D[Janus.Domain : règles pures]
    end
    subgraph Réseau backend
        PG[(PostgreSQL 18, TLS)]
        M[db-migrator<br/>une fois, rôle janus_app]
    end
    N -->|HTTPS, cookie| W
    E -->|TLS mutuel, jeton| W
    W --> MW --> F --> D
    P -->|jeton dédié| MW
    F -->|rôle janus_runtime| PG
    M -->|schéma et droits| PG
```

## 2. Pile technique et raisons

| Composant | Choix | Raison |
|---|---|---|
| Backend | ASP.NET Core 10, Minimal APIs, C# | Typage fort et un seul langage pour le domaine, l'API, la borne et le guichet |
| ORM | EF Core 10 et Npgsql | Migrations versionnées ; le SQL direct reste possible pour les verrous, les déclencheurs et les agrégats |
| Base | PostgreSQL 18 | Transactions, verrous de ligne, contraintes, déclencheurs et droits par colonne : la base porte une partie des garanties |
| Site | Angular 22, TypeScript 6, signaux | Composants autonomes chargés à la demande, par rôle |
| 3D | three.js, chargé après la première page | La page de connexion s'affiche sans moteur 3D ; sans WebGL, une image et le plan la remplacent |
| Entrée | nginx 1.30 sans privilège | Termine TLS, sépare le site et les équipements, vérifie les certificats clients |
| Supervision | OpenTelemetry, Prometheus 2.54, Grafana 11.2 | Standard ouvert ; étiquettes à cardinalité bornée |
| CI | GitHub Actions, CodeQL, Trivy, SonarQube Cloud | [CI_CD.md](CI_CD.md) |

## 3. Organisation du code

```text
src/
├── Janus.Domain/            Règles métier pures : aucune dépendance d'infrastructure
│   ├── Accounts/            Comptes, rôles et droits, mots de passe, codes à usage unique, attente après échecs
│   ├── Accounting/          Étalement, partages exacts, écritures équilibrées, règles d'un mois
│   ├── Tills/, Field/       Caisse comptée à l'aveugle ; contrôles, constats et messages du terrain
│   ├── Subscriptions/       Journée de service, jours fériés, contrats, règle de validation en six étapes
│   ├── Sales/               Ligne de vente signée (format figé), continuité, inspection, remplacement
│   ├── EdgeSync/            Passages reçus : forme, contrôles, règlement par le compteur de la carte
│   ├── Network/, Catalog/   Lignes, fériés, profils, produits, grilles : versions datées
│   ├── Holders/             Clients et justificatifs, conservation et effacement
│   ├── Organizations/, Terminals/   Sociétés, équipements, identifiants et leur renouvellement
│   └── Cards/, Validations/, Offline/, Wallet/   Carte, passages, compteurs ; ancien porte-monnaie figé
├── Janus.CardSecurity/      AES-CMAC, clés diversifiées (AN10922), sceaux de la carte
├── Janus.Edge.Core/         Borne et guichet : ports matériels, passage, vente, journal, identité, envoi, matériel simulé
├── Janus.Edge.Storage/      Mémoire durable de la borne : un fichier SQLite
├── Janus.Edge.PcSc/         Lecteur sans contact PC/SC : numéro et modèle de la carte posée
├── Janus.Edge.Terminal/     Programme de la borne : matériel choisi, passages, échanges, état, commandes
├── Janus.Api/
│   ├── Program.cs           Racine de composition
│   ├── Features/<Nom>/      Routes et contrats d'une fonctionnalité
│   ├── Infrastructure/      Base, transactions, migrations, erreurs
│   ├── Security/            Identités, droits, débit, certificats, signature des listes, provisionnement PostgreSQL
│   ├── Configuration/       Lecture bornée, refus de démarrer sur une configuration dangereuse
│   └── Migrations/          26 migrations
└── Janus.Web/
    ├── nginx/               Trois entrées, en-têtes de sécurité, relais vers l'API
    └── src/app/
        ├── core/            Session, appels à l'API, gardes, formats
        ├── shell/           Deux cadres : bureau, et poche pour le contrôleur et le voyageur
        ├── features/        Un dossier par écran
        ├── city/, objects/  Ville et objets en 3D (carte, lecteur, borne)
        └── shared/          Boîtes de dialogue, graphiques, composants communs
deploy/borne/                Installation de la borne : service systemd durci, réglages, droit d'accès au lecteur
tests/                       Domaine, borne (avec kit de conformité), API sur vraie base, HTTP, transport, métriques
scripts/                     Rôles de la base, certificats, sauvegarde, essai de restauration
```

**Règle de dépendance :** `Janus.Domain` et `Janus.CardSecurity` ne référencent rien ; `Janus.Edge.Core` les référence, `Janus.Edge.Storage` et `Janus.Edge.PcSc` référencent `Janus.Edge.Core`, `Janus.Edge.Terminal` les assemble, et `Janus.Api` ne se sert des deux premiers que pour héberger la borne et le guichet de démonstration ; `Janus.Web` ne parle à l'API que par HTTP. Raison : la règle de validation et le sceau de la carte sont le même code sur la borne, dans l'outil du contrôleur et sur la plateforme ([ADR-001](adr/ADR-001-monolithe-modulaire-et-domaine-pur.md)).

## 4. Pipeline HTTP

Ordre strict, modifié uniquement avec un test : **erreurs → en-têtes de réponse → routage → certificat client → en-têtes de proxy → identité → débit → droits → garde de session**.

- **Erreurs.** Toute exception donne un 500 JSON générique avec `traceId`, jamais de pile. Une base saturée ou injoignable donne `503 database_busy` avec `Retry-After`. Un JSON illisible, ou un texte avec un caractère nul, donne 400.
- **Certificat client.** Lu dans l'en-tête posé par nginx, seulement si la connexion vient du proxy de confiance ; retiré de toute autre requête ([ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md) §2.4).
- **En-têtes de proxy.** Pris en compte pour les seuls proxys configurés, un seul saut. Raison : empêcher un client de choisir son adresse pour contourner la limite de débit.
- **Débit.** Après l'identité, donc par personne ou par équipement :

| Limite | Par | Défaut |
|---|---|---|
| Sans identité | adresse | 30 par seconde |
| Connexion | adresse | 30 par minute |
| Écritures et lectures d'administration | identité | 15 par seconde |
| Lecture des cartes | identité | 60 par seconde |
| Événements envoyés par lot | équipement | un jeton par événement |

- **Garde de session.** Refuse une écriture faite avec le cookie sans jeton anti-CSRF ou venue d'un autre site, et toute adresse d'une autre société. Une session mobile n'a pas besoin de ce jeton : aucun navigateur ne signe à la place du téléphone. Un compte dont le mot de passe est provisoire, ou dont la double vérification manque, n'a aucun droit avant de les avoir réglés.

## 5. Identités et droits

| Identité | Mécanisme | Droits |
|---|---|---|
| **Personne** | Compte nominatif, session en base, cookie `__Host-janus` ([ADR-011](adr/ADR-011-comptes-nominatifs-et-sessions.md)) | Un rôle sur six ; la table des droits est dans `AccountPermissions` et nulle part ailleurs |
| **Personne, sur son téléphone** | Même compte ; jeton de session et preuve signée par la clé du téléphone ([ADR-014](adr/ADR-014-applications-mobiles.md)) | Ceux de son rôle ; une application n'ouvre qu'à son rôle |
| **Borne, guichet** | Certificat client et jeton opaque, liés l'un à l'autre ([ADR-005](adr/ADR-005-organisations-et-bornes-enrolees.md), [ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md)) | Ses propres routes « me » : envoyer, lire ses listes ou son catalogue, renouveler ses identifiants |
| **Automatisation** | Jeton de configuration, coupé en production une fois le premier compte créé | Administration, pour les tests et le premier compte |
| **Prometheus** | Jeton dédié | `/metrics` seulement |

Chaque route demande un droit nommé, jamais un rôle. Un test parcourt toutes les routes montées avec chaque rôle : une route ajoutée sans droit fait échouer la construction. Une adresse qui nomme une autre société répond comme une société inexistante. **Les bornes ne voient jamais un montant ni un nom.**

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
    Organizations ||--o{ ArabicNames : "OrganizationId"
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
    Organizations |o--o{ Accounts : "OrganizationId, NULL pour la plateforme"
    Accounts ||--o{ AccountSessions : "AccountId"
    Accounts ||--o{ AccountAuditLogs : "AccountId"
    Holders |o--o| Accounts : "HolderId, voyageur"
    Terminals ||--o{ EquipmentCredentials : "TerminalId"
    Terminals ||--o{ TillOpenings : "guichet"
    TillOpenings ||--o| TillClosings : "OpeningId"
    TillClosings ||--o| TillReviews : "ClosingId"
    TillClosings ||--o| BankDepositTills : "ClosingId"
    BankDeposits ||--o{ BankDepositTills : "DepositId"
    BankLines ||--o{ BankMatches : "BankLineId"
    AccountingMonths ||--o{ AccountingEntries : "MonthId"
    Accounts ||--o{ InspectionChecks : "contrôleur"
    InspectionChecks |o--o| FieldReports : "CheckId"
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
| `ArabicNames` | Nom arabe d'un nom français du référentiel ([ADR-015](adr/ADR-015-noms-en-arabe.md)) | Append-only (triggers), le dernier l'emporte |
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
| `CardLossDeclarations` | Perte ou vol d'une carte | Append-only (triggers), une déclaration par carte |
| `Accounts` | Comptes nominatifs | Identifiant, rôle et société immuables ; jamais supprimé ; seules les colonnes d'état et d'accès changent |
| `AccountSessions` | Sessions : empreinte du jeton seulement | Une session fermée ne se rouvre pas |
| `AccountAuditLogs` | Qui a créé, coupé ou remis à zéro un compte | Append-only (triggers) |
| `EquipmentCredentials` | Jeton et certificat remis à un équipement : empreintes | Append-only (triggers) ; le suivant remplace |
| `OrganizationStatusChanges` | Suspensions et réactivations, avec leur motif | Append-only (triggers) |
| `SalePayments` | Espèces ou carte bancaire, à côté de la vente signée | Append-only (triggers), un moyen par vente |
| `TillOpenings`, `TillClosings` | Fond, compté et attendu | Append-only (triggers), une fermeture par ouverture |
| `CounterPassSales` | Titre numérique vendu à un guichet, dans une caisse ouverte (ADR-020) | Append-only (triggers), une vente par titre, moyen de paiement absent seulement si le titre est gratuit |
| `TillReviews`, `BankDeposits`, `BankDepositTills` | Validation et remise en banque | Append-only (triggers), une caisse dans une seule remise |
| `BankLines`, `BankMatches` | Relevé importé et rapprochements | Référence unique ; un rapprochement s'annule avec un motif, il ne s'efface pas |
| `AccountingSettings` | Comptes et TVA de la société | Append-only (triggers), versionné |
| `AccountingMonths`, `AccountingEntries` | Mois fermé et ses écritures | Append-only (triggers), empreinte chaînée au mois précédent |
| `InspectionChecks`, `FieldReports`, `FieldMessages` | Contrôles, constats, pannes, messages | Append-only (triggers), sans nom de voyageur |
| `PassPassages` | Titre QR présenté à une borne : réponse, ligne, section, remarque (ADR-022). Jamais le texte du code | Append-only (triggers), unique `(TerminalId, EventId)`, accepté si et seulement si la réponse est `VALID` |

**Décisions de modélisation**

- **Montants en millimes entiers (`int`/`long`), jamais de flottant ni de décimal.** Raison : exactitude des sommes, pas d'arrondi ; 1 TND = 1 000 millimes. Plafond `int.MaxValue` contrôlé à chaque crédit.
- **Pas de clé étrangère de `Validations` vers `Cards`** : la validation d'une carte inconnue doit pouvoir être enregistrée (`UNKNOWN_CARD`) sans carte.
- **Statuts stockés en entier** avec `CHECK` pour les tables récentes (`Terminals`, `Organizations`).
- **`Validations.ReceivedAt`** (horloge serveur) est la référence de l'anti-passback ; `OccurredAt` (déclaré par la borne) est informatif.
- **Référentiel versionné, jamais réécrit (lot 7.1a).** Une modification d'une ligne est une nouvelle version, qui prend effet au plus tôt à la journée de service suivante ; le calendrier des fériés est le résultat d'un journal. Raison : les journées déjà commencées restent jugées avec le référentiel qui était en vigueur, et l'historique sert de base aux listes signées des bornes. Les publications d'une organisation sont sérialisées par un verrou consultatif transactionnel `(20261209, OrganizationId)` ; une version de base (`baseVersion`) refuse les publications faites sur un état dépassé (`409 stale_version`).
- **Porteurs : la seule exception à l'ajout seul (lot 7.1c).** La loi organique n° 2004-63 donne un droit de rectification et impose de détruire les données personnelles quand le but est atteint : une table en ajout seul ne le permet pas. L'identité d'un porteur et la référence de ses justificatifs sont donc modifiables, mais seulement par les colonnes listées dans `v_column_updates`, et des triggers limitent ces modifications à la rectification (révision + 1) et à l'effacement (définitif). Tout le reste (retraits, audit) reste en ajout seul, et l'audit ne contient aucune valeur personnelle. Les écritures d'un porteur verrouillent sa ligne (`SELECT ... FOR UPDATE`) au lieu du verrou de l'organisation.
- **Catalogue versionné, prix jamais rétroactifs (lot 7.1b).** Profils et grilles de prix suivent la même règle (version datée, au plus tôt le lendemain, même verrou consultatif) ; un produit ne change jamais. Le périmètre d'un produit cite lignes et sections **par leur code** et est vérifié contre la dernière version publiée de chaque ligne : une section retirée plus tard n'invalide aucun produit ni aucun abonnement vendu. Le plafond de 1 000 TND d'un prix est un contrôle contre la faute de frappe, doublé d'une contrainte `CHECK`.

## 7. Cycle de vie du schéma et des droits

0. `certificates` crée les autorités et les certificats manquants, dans des volumes séparés.
1. `db` démarre avec TLS ; à la première initialisation, `scripts/init-postgres-least-privilege.sh` crée le rôle des migrations (propriétaire, sans administration) et le rôle de l'API.
2. `db-migrator` (rôle `janus_app`) applique les migrations sous verrou consultatif, puis ré-applique de façon idempotente les triggers et les droits (`PostgresLeastPrivilegeProvisioner`), puis termine (code 0 ou 1).
3. `api` ne démarre qu'après le succès du migrateur et se connecte avec `janus_runtime`.

Détails et raisons : [ADR-004](adr/ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md).

**Les 26 migrations** sont dans `src/Janus.Api/Migrations`. Une migration est additive ou refuse de s'appliquer si elle perdrait une donnée ; la dernière étape de chaque exécution ré-applique droits et déclencheurs. Le détail des dix-sept premières est dans l'[historique technique](HISTORIQUE_TECHNIQUE.md) §7.3 ; la refonte ajoute les comptes, les statistiques de passages, le terrain, les caisses et la comptabilité, la plateforme et les identifiants d'équipement.

## 8. Flux principaux

### 8.1 Passage sur la borne, sans réseau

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

La borne enregistre le plus grand compteur vu par carte, lu ou issu d'une preuve ; il ne recule jamais.

**Mémoire durable (lot 6C).** `SqliteEdgeStore` garde dans un seul fichier le journal et sa file d'envoi, les compteurs des cartes et les dernières listes signées. Chaque écriture est sur le disque avant de rendre la main (WAL, `synchronous=FULL`) : un voyant vert veut toujours dire un passage gardé. Après une coupure :

- les passages pas encore reçus repartent dans l'ordre (`EdgeUploader`) ; si seule la réponse s'était perdue, la plateforme répond `DUPLICATE` ;
- les listes gardées sont vérifiées de nouveau (`EdgeLists`), et la borne reprend le service même sans réseau ;
- une carte remise à un état antérieur reste refusée (K14) ;
- un passage coupé entre l'écriture de la carte et sa confirmation reste « en cours » et n'est jamais envoyé : la plateforme voit le trou de séquence (`TERMINAL_SEQUENCE_GAP`).

Le fichier est verrouillé, lisible par le seul compte de la borne, et lié à son code. Abîmé, il est refusé et jamais effacé : il peut contenir les seules traces de passages non envoyés. Un passage reçu par la plateforme est effacé au bout de 30 jours. La borne de démonstration s'en sert avec `TerminalSimulator__JournalPath` (volume `janus_edge`) ; sans ce réglage, sa mémoire se perd au redémarrage.

**Kit de conformité (lots 6.0c et 7.0b).** `tests/Janus.Edge.Conformance` contient les cas d'erreur volontaires (K01 à K10 et K13 à K20, voir [REGLES_METIER §8.3](REGLES_METIER.md)) écrits contre `IConformanceTestBed` : lecteur, SAM, émission et inspection des cartes, injections (carte retirée, clone sans clés, état antérieur restauré, SAM absent, contrat ou profil falsifié, contrat transplanté), historique des compteurs. Le journal, le signal et l'horloge appartiennent au kit. `Janus.Edge.Tests` l'exécute sur le banc simulé, avec l'historique en mémoire puis avec l'historique durable ; le lot 6E ajoutera un banc PC/SC qui rejouera les mêmes cas.

### 8.2 Réception d'un lot de passages

`POST /api/terminals/me/validation-batches` (`EdgeBatchEndpoints`, politique `TerminalOnly`) :

1. corps lu dans une limite de 256 Kio (`413`), JSON et enveloppe contrôlés (`400`, au plus 500 événements) ; SAM central indisponible : `503` ;
2. empreinte SHA-256 du contenu ; si `(TerminalId, BatchId)` existe déjà dans `EdgeBatches`, les résultats stockés sont renvoyés, ou `409` si le contenu diffère (un lot v1 stocké avant le lot 7.0b est comparé à son empreinte v1, calculée par le contrat v1 figé `LegacyEdgeBatchEventV1`) ;
3. limiteur par borne, un jeton par événement (`429`) ;
4. chaque événement, dans l'ordre de sa séquence, est converti (`EdgeBatchEventMapper` ; un champ v1 donne `legacy_format`) puis contrôlé (`EdgePassageRules.Validate`, contrat v2), et un événement invalide reçoit `INVALID` sans écriture ;
5. sinon une `FinancialOperation` passe par `FinancialTransactionRunner` : recherche d'un événement déjà validé (`DUPLICATE` ou `CONFLICT` selon `ValidationPayloadFingerprint` et `EdgeDecisionFingerprint`), vérification du sceau v2 par `ICentralSecureModule` avec le code de la borne authentifiée, `EdgePassageRules.Inspect` (anomalies, heure corrigée, journée de service recalculée par `ServiceDayClock`), puis insertion de `Validations`, `EdgePassages` et `EdgeAnomalies` dans une seule transaction ;
6. les résultats sont enregistrés dans `EdgeBatches` ; si deux envois concurrents du même lot se croisent, le perdant renvoie les résultats du gagnant.

Une erreur de transaction non récupérable (`503`) interrompt le lot entier ; les événements déjà enregistrés reviendront en `DUPLICATE` au rejeu.

7. lots 6A.2 et 7.0b : `EdgeSettlementService.SettleBatchAsync` règle ensuite chaque carte touchée, sans argent (voir §8.3). La réponse est celle de l'étape 6, et un règlement en échec ne la change pas.

**Titres QR.** `POST /api/terminals/me/pass-passages` reçoit les titres présentés au lecteur de codes, 100 au plus. Chaque événement a sa réponse (`RECORDED`, `DUPLICATE`, `ANOMALY`, `CONFLICT`, `INVALID`) : un mauvais ne retient pas les autres. Sur la borne, `PassService` lit le code, `PassProcessor` décide avec la règle du contrôleur, écrit la réponse dans la table `Passes` de sa mémoire, puis allume le feu. Raisons : [ADR-022](adr/ADR-022-lecteur-de-codes-a-la-montee.md).

### 8.3 Règlement d'une carte par son compteur

`EdgeSettlementService.SettleCardAsync`, une `FinancialOperation` par carte :

1. `SELECT … FOR NO KEY UPDATE` sur la carte : sérialise les règlements de la carte entre eux et avec les opérations en ligne (`FOR UPDATE`), sans bloquer l'enregistrement concurrent de ses passages (clé étrangère `EdgePassages → Cards`, verrou `KEY SHARE`) ;
2. lecture, après le verrou, des écritures à régler (confirmées, sceau valide, sans ligne `EdgeSettlements`), du dernier compteur réglé et des compteurs déjà portés ;
3. `EdgeSettlementPlanner.Plan` (fonction pure de `Janus.Domain`) rend les étapes : passage réglé, trou comblé, passage en retard ou compteur en double, avec leurs anomalies ;
4. écriture des anomalies et des lignes `EdgeSettlements`, sans montant (solde de la carte recopié avant et après, `LedgerWatermark` à 0) ; COMMIT. Depuis le lot 7.0b, aucune écriture au journal, dans `FareTransactions` ni sur le solde.

Les index uniques de `EdgeSettlements` (passage, compteur, trou) servent de second filet. `EdgeSettlementSweeper` (`BackgroundService`, toutes les `EdgeSettlement__SweepIntervalMinutes` minutes) appelle `SweepAsync`, qui règle au plus 1 000 cartes en attente par passage.

### 8.4 Publication du réseau et des tarifs

`POST /api/organizations/{code}/lines` (puis `…/lines/{lineCode}/versions`), `POST /api/organizations/{code}/holidays` (puis `…/{day}/move` et `…/{day}/removal`), `…/profiles`, `…/products` et `…/price-grids`, `PUT …/arabic-names`, droit `referential:manage` : validation par `LineVersionRules`, `HolidaySchedule`, `ProfileRules`, `ProductRules` ou `PriceGridRules` dans `Janus.Domain` (journée en cours donnée par `ServiceDayClock`), puis transaction courte (`ReferentialTransaction`) qui prend le verrou consultatif de l'organisation, relit l'état (dernière version, calendrier courant), refuse ou insère, et valide. La borne reçoit les jours fériés et la fin de la journée de service dans ses listes signées (§8.8).

### 8.5 Clients et justificatifs

`POST /api/organizations/{code}/holders` (création), `…/holders/search` (recherche, nom dans le corps), `PUT …/holders/{id}/identity` (rectification), `POST …/holders/{id}/proofs`, `…/proofs/{proofId}/withdrawal` (droit `holders:manage`) et `…/holders/{id}/erasure` (droit `holders:erase`) : validation par `HolderIdentityRules` et `HolderProofRules` dans `Janus.Domain`, puis transaction courte (`ReferentialTransaction` sans le verrou de l'organisation) qui verrouille la ligne du porteur, relit son état (effacé, révision), refuse ou écrit, et ajoute la ligne d'audit. L'effacement écrit d'abord le porteur, puis ses justificatifs : le trigger n'accepte l'effacement d'une référence que pour un porteur déjà effacé.

### 8.6 Vente au guichet

`POST /api/counters/me/sale-batches` (rôle `Counter`) : le guichet est relu depuis son jeton (type `COUNTER`, clé publique du journal), le corps est lu avec une taille bornée, un lot déjà reçu est rejoué depuis `SaleBatches`. Les ventes sont traitées par numéro croissant : forme et signature (`SaleJournalFormat`, sans transaction ; un refus écrit seulement une `SaleAnomalies`), puis une opération `FinancialTransactionRunner` par vente : verrou consultatif du guichet, vente déjà reçue (`DUPLICATE` ou `CONFLICT`), chaînage (`SaleSequenceRules`), références de la même organisation, verrou de la carte (`FOR NO KEY UPDATE`), faits relus (profil, produit, grille, justificatif, lien, emplacements, vente d'origine), décision de `SaleInspector` dans `Janus.Domain`, puis écriture de `Cards` (émission), `Sales`, `CardHolders` et `SaleAnomalies`. Le lot est enregistré, puis chaque carte écrite par une vente au sceau valide est réglée (`EdgeSettlementService`, ventes et passages dans une même suite). La tâche périodique de règlement lève aussi `CONTRACT_WITHOUT_SALE` (`ContractWithoutSaleDetector`, une instruction `INSERT … SELECT … ON CONFLICT DO NOTHING`).

Le guichet de démonstration (`/api/simulator/counter/cards`, `/sales`, `/profile-renewals`) exige en plus un `requestId` par demande : renvoyée par le navigateur après une coupure, elle rend la vente déjà faite (`duplicate: true`). Les identifiants sont en mémoire, sous le verrou du guichet, et perdus au redémarrage comme les cartes virtuelles.

### 8.7 Enrôlement, identifiants et révocation d'un équipement

`POST /api/organizations/{code}/terminals` génère un jeton, n'en garde que l'empreinte et le montre **une seule fois**. L'équipement tire ensuite sa clé privée et échange ce jeton contre un certificat et un nouveau jeton (`POST /api/equipment/me/credentials`) ; il recommence seul aux deux tiers de leur vie. Un responsable peut donner une nouvelle clé (`POST /api/terminals/{code}/credentials`) ou révoquer pour de bon (`…/revocation`), avec un motif ([ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md)).

### 8.8 Listes signées des bornes

`GET /api/terminals/me/lists` remet un instantané signé (ES256) : cartes et titres numériques bloqués, clés publiques des titres, équipements révoqués, jours fériés, fin de la journée. La borne refuse une signature inconnue, une autre société ou une version plus ancienne que la sienne.

### 8.9 Connexion

`POST /api/session` : limite par adresse, attente éventuelle du compte, calcul de l'empreinte du mot de passe **même pour un compte inconnu**, code à usage unique si le rôle le demande, puis nouvelle session et cookie. L'API relit la session à chaque requête : désactiver un compte ou suspendre sa société coupe aussitôt.

`POST /api/mobile/session` suit exactement le même chemin pour une application, après avoir vérifié la preuve signée par la clé du téléphone. Le jeton rendu ne vaut qu'avec cette clé : chaque demande porte `Authorization: DPoP …` et une preuve neuve, valable deux minutes et une seule fois. `GET /api/account/devices` liste les sessions ouvertes de la personne et `POST /api/account/devices/{id}/end` en coupe une ([ADR-014](adr/ADR-014-applications-mobiles.md)).

### 8.10 Statistiques de passages

`GET …/passages/statistics` agrège en une lecture les passages réels des bornes (`EdgePassages`) et les autocollants scannés (`Boardings`), chacun avec son origine (`CARD` ou `PASS`) : heures, lignes, sections, titres, refus, jours, comparaison à une période antérieure. `untilNow=true` arrête la dernière journée à la durée déjà écoulée aujourd'hui, pour qu'une journée en cours ne paraisse pas en baisse ; `…/sales/summary` accepte le même réglage. `…/passages/live` donne la journée en cours, la dernière heure, la même heure une semaine plus tôt et l'arrêt du dernier passage de chaque borne. Sur la carte, un véhicule est une borne réelle posée à cet arrêt : rien n'est simulé entre deux passages. Un bus à autocollant n'y est pas : il ne connaît pas son arrêt. `coverage` dit combien de voyageurs contrôlés avaient scanné ; rien n'est corrigé avec ce nombre ([ADR-021](adr/ADR-021-trajets-comptes-par-autocollant.md)).

### 8.11 Caisse, banque et mois

Ouverture avec fond → ventes et moyens de paiement → fermeture comptée à l'aveugle → validation du comptable → remise en banque → relevé importé → rapprochement → fermeture du mois, qui enregistre des écritures équilibrées et chaînées. Tout montant vient des ventes signées ([ADR-013](adr/ADR-013-comptabilite-calculee-des-ventes-signees.md)).

### 8.12 Contrôle à bord et espace du voyageur

`POST /api/inspection/checks` applique la règle de la borne à une carte lue, sans l'écrire et sans rendre de nom. L'espace du voyageur (`/api/traveller/*`) déduit la personne du compte, jamais de la demande ; le numéro d'une carte déclarée perdue est dans le corps, pas dans l'adresse.

### 8.13 Abonnement en ligne et titre numérique (prototype)
```mermaid
sequenceDiagram
    participant V as Voyageur
    participant S as Site et API
    participant A as Agent
    participant P as Prestataire de paiement
    participant C as Contrôleur
    V->>S: Choix, photo, document
    S->>S: Réécrit l'image, cherche un visage, refuse ou accepte
    S->>A: Dossier à étudier (tarif réduit ou doute)
    A->>S: Accorde, le document est effacé
    V->>P: Paie sur la page du prestataire
    P-->>S: Notification
    S->>P: Est-ce payé, et combien ?
    S->>V: Titre signé pour la clé de son téléphone
    V->>C: QR : titre, heure, signature du téléphone
    C->>C: Vérifie les deux signatures, sans réseau
    C-->>S: Contrôle envoyé quand le réseau revient
```
- `Features/OnlineSales` : catalogue public, inscription, dossier, images, paiement, tâche de fond (paiements sans réponse, dossiers fermés, images à effacer).
- `CounterApplicationEndpoints` (`…/holders/{id}/application`) prépare le même dossier au guichet ; `POST …/till/passes` l'accorde, délivre le titre et l'attache à la caisse en une transaction ([ADR-020](adr/ADR-020-titre-numerique-vendu-au-guichet.md)). Le site : `/guichet` pour les titres, `/guichet/cartes` pour les cartes.
- `Features/Passes` : signature, remise au téléphone ou au papier, contrôle, bus et montées.
- `Janus.Domain/Passes` et `janus_core/src/passes` contiennent **la même règle**, vérifiée par `tests/data/pass-cases.json`.
- Les modèles tournent dans l'API (ONNX Runtime) : YuNet est embarqué ; OpenNSFW est ajouté à l'image Docker, reconnu à son empreinte. Sans lui, aucune photo n'est acceptée sans agent.
- Trois secrets : la clé des comptes (chiffre les images), `passes.key` (signe les titres) et les clés du prestataire.

## 9. Observabilité

Métriques OpenTelemetry sur `/metrics` (jeton dédié), collectées par Prometheus :

| Métrique | Usage |
|---|---|
| `janus_edge_batch_events_total`, `janus_edge_settlements_total`, `janus_edge_anomalies_total` | Passages reçus, réglés, anomalies par type |
| `janus_sales_total`, `janus_sale_amount_millimes_total` | Ventes reçues et montants |
| `janus_card_oppositions_total`, `janus_holders_purged_total` | Pertes déclarées, clients effacés en fin de conservation |
| `janus_security_auth_failures_total`, `janus_security_authz_denials_total` | Identités et droits refusés, par raison |
| `janus_db_transaction_events_total` | Conflits, nouvelles tentatives, validations ambiguës retrouvées |

**Cardinalité bornée :** jamais de numéro de carte, de code d'équipement ni d'identifiant en étiquette. `SecurityPathHelper` ramène tout chemin à une liste fermée, et `tests/verify_metrics.py` le vérifie. Le suivi par équipement se fait dans l'application.

**Journaux :** ni nom, ni numéro de carte, ni secret. Le journal d'accès de nginx masque la carte dans l'adresse.

Sondes : `/health` (sans dépendance), `/health/live`, `/health/ready` (base joignable).

## 10. Déploiement et CI

**Compose.** `certificates` (une fois), `db`, `db-migrator` (une fois), `api`, `web`, `prometheus`, `grafana`, et à la demande `backup` et `restore-check`. Trois réseaux : le site n'atteint pas la base, et la supervision ne voit que l'API. Tous les ports locaux sont sur `127.0.0.1`. En production, `compose.production.yaml` retire ceux de la base et de l'API et n'a aucun secret par défaut ([DEPLOIEMENT](DEPLOIEMENT.md)).

**CI et publication.** Contrôles, sécurité, publication et installation d'une version : [CI_CD.md](CI_CD.md).

## 11. Limites techniques actuelles

Le détail et les priorités sont dans [ANALYSE_PROJET.md](ANALYSE_PROJET.md). En résumé : carte, lecteur et module de sécurité simulés ; isolation entre sociétés faite par l'application et ses tests, pas par la base ; clés d'autorité dans des fichiers, pas dans un module matériel ; journaux d'audit pas encore copiés vers un stockage extérieur non modifiable ; une seule instance de base.
