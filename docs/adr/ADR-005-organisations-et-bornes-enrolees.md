# ADR-005 — Organisations et bornes enrôlées en base (lot 5A)

- **Statut :** Accepté et implémenté (lot 5A, PR #32, fusionnée en novembre 2026). Les décisions de base ont été prises par le propriétaire avant tout code.
- **Voir aussi :** [ADR-007](ADR-007-isolation-multi-organisation-rls.md) (suite : RLS et opérateurs), [ADR-006](ADR-006-validation-autonome.md).
- **Code :** `Domain/Organizations/*`, `Domain/Terminals/*`, `Features/Terminals/TerminalEndpoints.cs`, `Features/Organizations/OrganizationEndpoints.cs`, `Security/JanusTokenAuthHandler.cs`, migration `AddOrganizationsAndTerminals`.

## 1. Contexte

Le produit vise plusieurs organisations clientes (réseaux de transport, campus, hôtels…), chacune émettant ses cartes et exploitant ses bornes. Avant le lot 5A :

- deux bornes `TERMINAL-DEMO-01/02`, un administrateur et un collecteur de métriques étaient **codés en dur** dans `JanusTokenAuthHandler`, avec des jetons statiques en configuration ;
- aucune notion d'organisation : impossible d'enrôler, de révoquer ou de faire expirer une borne sans redéploiement, et aucune isolation entre clients.

## 2. Décisions

### 2.1 Modèle de données

- **Une base PostgreSQL partagée**, avec un `OrganizationId` sur **toutes** les tables métier (`Cards`, `Validations`, `FareTransactions`, `WalletLedgerEntries`, `CardAuditLogs`, `Terminals`, `TerminalAuditLogs`).
- Nouvelles tables : `Organizations` (code public `^[A-Z0-9][A-Z0-9-]{1,31}$`, statut Active ou Suspended) et `Terminals`.
- **Organisation de reprise** `DEMO-TRANSIT` (Id 1, valeurs figées par tests) : toutes les données antérieures y sont rattachées par la migration, sans `UPDATE` (voir ADR-004 §2.3).
- **Plus aucune valeur par défaut en base** pour `OrganizationId` : toute nouvelle ligne le fournit explicitement (celui de la carte pour un mouvement ou un audit de carte, celui de la borne pour une validation). Un oubli provoque une erreur, jamais un rattachement silencieux.
- **Clés étrangères composites** : `FareTransactions` et `WalletLedgerEntries` référencent `Cards (Id, OrganizationId)` via la clé alternative `AK_Cards_Id_OrganizationId`. La **base** garantit donc qu'un mouvement appartient à l'organisation de sa carte, même si le code se trompe.
- **Une carte ne change jamais d'organisation** (règle de domaine `CardOrganizationPolicy` + trigger).

### 2.2 Authentification des bornes

Choix du propriétaire : **jeton opaque, haché, révocable, expirant** (pas de JWT, pas de mTLS pour l'instant).

- Format : `jt_` + 32 octets aléatoires (CSPRNG) en base64url. Le préfixe permet aux scanners de secrets de détecter une fuite.
- La base ne stocke **que l'empreinte SHA-256** (hex majuscule, contrainte `CK_Terminals_TokenHash`). Le jeton est remis **une seule fois**, dans la réponse d'enrôlement (`Cache-Control: no-store`). Avec 256 bits d'entropie, une empreinte sans sel ne permet pas de retrouver le jeton ; un sel n'apporterait rien et empêcherait la recherche par empreinte.
- **Aucun cache d'authentification** : chaque requête relit la borne en base. Une révocation est donc effective **dès son COMMIT**. Le coût (une lecture indexée par `TokenHash`) est accepté.
- Règle d'accès (`TerminalAccessPolicy`, ordre normatif) : révoquée, puis expirée (inclusif à `ExpiresAt`), puis organisation suspendue. Chaque refus a une raison bornée (`revoked_token`, `expired_token`, `organization_suspended`) utilisée en métrique et en code 401.
- **La révocation est définitive** (trigger + `CK_Terminals_RevocationConsistency`) : une borne compromise ne se « réactive » pas ; on en enrôle une nouvelle.
- Durée de vie : `Terminals:TokenLifetimeDays` (365 par défaut, 1 à 3 650).
- L'identité de la borne vient **uniquement du jeton authentifié** (claims `JanusClaims.OrganizationId` et code), jamais du corps JSON.

### 2.3 Isolation applicative (première étape)

- Une borne ne voit et ne débite que les cartes de **son organisation** : la requête de validation filtre `OrganizationId` dans le `SELECT ... FOR UPDATE`. Une carte d'une autre organisation est traitée comme **inconnue** (`UNKNOWN_CARD`) : aucun débit et aucune fuite d'existence.
- Le simulateur (`/api/simulator/cards`) applique le même filtre pour les bornes.
- **Codes de borne uniques sur toute la plateforme** (`IX_Terminals_Code`), ce qui évite de changer la clé d'idempotence `(TerminalId, EventId)`.
- **Audit append-only des bornes** (`TerminalAuditLogs` : `TERMINAL_ENROLLED`, `TERMINAL_REVOKED`), écrit dans la même transaction que l'action, sans jamais contenir de jeton ni d'empreinte.
- **Bornes de démonstration** : en `Development` uniquement, l'API enrôle `TERMINAL-DEMO-01/02` depuis `TerminalAuth:*` en n'écrivant que l'empreinte, et **refuse de démarrer** avec un message explicite si un jeton de `.env` a changé après création (au lieu de répondre 401 sans explication). Hors Development, `TerminalAuth:*` est ignoré.
- **Métriques :** le label Prometheus `terminal_id` a été retiré (le nombre de bornes n'est plus borné). Le suivi par borne se fait en SQL sur `Validations`.

### 2.4 Administration

Un seul administrateur de plateforme (jeton statique) gère les organisations et les bornes : `POST/GET /api/organizations`, `POST/GET /api/organizations/{code}/terminals`, `POST /api/terminals/{code}/revocation`. Ces routes sont `AdminOnly`, limitées en débit, et chaque action écrit une trace d'audit.

## 3. Alternatives écartées

| Alternative | Raison du rejet |
|---|---|
| Schéma PostgreSQL par organisation, ou base par organisation | Migrations et opérations multipliées par le nombre de clients ; une base partagée avec RLS (ADR-007) est plus simple à exploiter et suffit en sécurité. |
| Filtre applicatif seul, sans plan de RLS | Un oubli de `Where` dans une requête suffit à fuiter les données d'un client. D'où la décision d'ajouter la RLS en 5B. |
| JWT signé pour les bornes | Une borne volée reste valide jusqu'à expiration sans liste de révocation ; le jeton opaque haché en base se révoque instantanément. À reconsidérer avec mTLS et les lecteurs DESFire. |
| Cache d'authentification des bornes | Retarderait l'effet d'une révocation. |
| Réactivation d'une borne révoquée | Affaiblit la réponse à incident ; l'enrôlement d'une nouvelle borne est peu coûteux. |

## 4. Conséquences

- **Positives :** les bornes s'enrôlent et se révoquent sans redéploiement ; l'effet d'une révocation est immédiat ; aucun secret de borne dans la base ni dans les journaux ; isolation garantie jusque dans les clés étrangères.
- **Négatives et limites connues (à traiter en 5B, voir ADR-007) :**
  - l'administrateur reste **unique et statique** (un seul acteur `ADMIN` dans l'audit) ;
  - les routes d'administration voient **toutes** les organisations ;
  - `PUT /api/cards/{uid}` renvoie `organization_mismatch` (409) si la carte existe dans une autre organisation, ce qui révèle son existence ;
  - `Cards.Uid` est unique **globalement** : deux organisations ne peuvent pas émettre le même UID. Hypothèse acceptable pour des UID matériels, à revoir si des UID aléatoires (DESFire EV3) sont utilisés ;
  - il n'y a pas encore de suspension ou de réactivation d'organisation via l'API, ni de rotation du jeton d'une borne ;
  - une requête authentifiée juste avant une révocation peut encore aboutir (fenêtre entre authentification et transaction, README §16, risque 10).
