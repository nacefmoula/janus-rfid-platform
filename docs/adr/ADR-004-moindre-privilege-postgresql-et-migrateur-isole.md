# ADR-004 — Moindre privilège PostgreSQL, migrateur isolé et immuabilité par triggers

- **Statut :** Accepté et implémenté (lots 2B, 2B.1, 2C, 2C.1, 4.2, 5A). ADR rétrospectif, rédigé en décembre 2026.
- **Voir aussi :** [ADR-003](ADR-003-journal-comptable-append-only.md), [ADR-007](ADR-007-isolation-multi-organisation-rls.md).
- **Code :** `Security/PostgresLeastPrivilegeProvisioner.cs`, `scripts/init-postgres-least-privilege.sh`, `Infrastructure/Persistence/DatabaseMigrationRunner.cs`, `Configuration/StartupConfigurationValidator.cs`, `compose.yaml`.

## 1. Contexte

Si l'API est compromise (injection, dépendance vulnérable, fuite de la chaîne de connexion), l'attaquant hérite des droits du compte de base de données de l'API. Avec un compte propriétaire, il pourrait modifier le journal comptable, effacer l'audit, ou changer le schéma. Le produit manipule de l'argent : la base doit se défendre elle-même.

## 2. Décision

### 2.1 Deux rôles, deux conteneurs

| Rôle | Utilisé par | Droits |
|---|---|---|
| `janus_app` | uniquement le conteneur one-shot `db-migrator` (`Database__MigrateOnly=true`) | DDL : migrations EF Core et provisionnement des droits. |
| `janus_runtime` | l'API (`Database__SkipMigration=true`) | DML minimal, voir §2.2. Créé avec `NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION NOINHERIT`. |

- **L'API ne s'applique jamais de migration** et ne reçoit pas la chaîne `ConnectionStrings__MigrationDb` : si elle est compromise, elle ne peut pas modifier le schéma.
- `db-migrator` démarre avant l'API (`depends_on: service_completed_successfully`) et sort avec le code 0 ou 1. Un échec de migration arrête proprement le déploiement avec un journal critique **sans secret**.
- Les migrateurs concurrents sont sérialisés par un verrou consultatif PostgreSQL (`pg_advisory_lock(20261019, 1)`).
- `PUBLIC` perd tout droit sur la base, le schéma `public`, les tables et les séquences.

### 2.2 Droits calculés par règle, pas par liste de tables

Le provisionneur boucle sur **toutes** les tables du schéma `public` :

- **par défaut : `SELECT` et `INSERT` uniquement** (table append-only pour le runtime), et `USAGE, SELECT` sur les séquences ;
- **aucun `UPDATE` de table entière.** Seules les colonnes de la liste `v_column_updates` sont modifiables :
  `Cards.Status`, `Cards.Label`, `Cards.BalanceMillimes`, `Terminals.Status`, `Terminals.RevokedAt`, `Terminals.RevokedBy`, `Terminals.RevocationReason` ;
- aucun `DELETE`, `TRUNCATE` ni droit DDL ; aucun droit sur `__EFMigrationsHistory`.

*Pourquoi par règle ?* Avant le lot 4, l'ajout d'une table sans mise à jour des listes de `GRANT` produisait une erreur 42501 en production, découverte tard. Avec la règle « tout est append-only par défaut », **une nouvelle table est sûre d'office**, et il faut un acte explicite (ajouter la colonne à `v_column_updates`) pour autoriser une modification.

La liste `v_column_updates` existe en **deux copies** qui doivent rester identiques : `PostgresLeastPrivilegeProvisioner.cs` (appliquée par le migrateur) et `scripts/init-postgres-least-privilege.sh` (appliquée à l'initialisation du conteneur). Un test de privilèges (`PostgresSecurityTests`) échoue si elles divergent du comportement attendu.

### 2.3 Triggers d'immuabilité

| Table / colonnes | Protection |
|---|---|
| `CardAuditLogs`, `WalletLedgerEntries`, `TerminalAuditLogs` | `BEFORE UPDATE OR DELETE` et `BEFORE TRUNCATE` : exception. |
| `Cards (Id, Uid, OrganizationId)` | `trg_protect_card_identity` : une carte ne change jamais d'identité ni d'organisation. |
| `Terminals (Id, Code, TokenHash, OrganizationId, ExpiresAt, …)` | `trg_protect_terminal_identity` ; la révocation est irréversible ; `DELETE` et `TRUNCATE` interdits (on révoque, on ne supprime pas). |

*Règle de migration :* une migration ne désactive **jamais** un trigger. Pour remplir une nouvelle colonne sur une table protégée, on utilise `ADD COLUMN ... NOT NULL DEFAULT <constante>` puis `DROP DEFAULT`, jamais un `UPDATE`. C'est ainsi que la migration 5A a rattaché les données existantes à l'organisation de reprise sans toucher aux triggers.

### 2.4 Garde-fous de démarrage hors Development

Hors `Development`, l'API **refuse de démarrer** si :

- `AdminAuth:DemoToken` ou `MetricsAuth:ScrapeToken` est absent, de moins de 16 caractères, égal à une valeur de démonstration connue, ou dupliqué ;
- la chaîne de connexion runtime ou migration utilise le rôle `postgres`, le même rôle pour les deux, un mot de passe de moins de 12 caractères ou un mot de passe de développement (`*change-me*`…) ;
- `Fare:AmountMillimes` n'est pas un entier strictement positif (le tarif est une donnée financière : pas de valeur implicite) ;
- `Terminals:TokenLifetimeDays` est hors de [1, 3650].

Le mot de passe du rôle runtime transite par `set_config('janus.runtime_password', …, true)` (paramètre Npgsql), jamais concaténé dans du SQL, et est effacé juste après usage.

## 3. Alternatives écartées

| Alternative | Raison du rejet |
|---|---|
| Un seul rôle propriétaire pour tout | Une compromission de l'API donnerait le contrôle du schéma, de l'audit et du ledger. |
| Migrations appliquées au démarrage de l'API | Oblige l'API à détenir un compte DDL en permanence. |
| `GRANT` listés table par table | Fragile : oubli = incident en production, ou pire, droit trop large conservé. |
| Triggers désactivables par les migrations | Un défaut dans une migration pourrait réécrire l'historique comptable. |

## 4. Conséquences et limites assumées

- **Positives :** la compromission de l'API ne permet ni de réécrire le ledger ou l'audit, ni de changer l'identité d'une carte ou d'une borne, ni de modifier le schéma. Une suppression par erreur est impossible depuis l'application.
- **Négatives :** deux copies de la liste `v_column_updates` à maintenir ; chaque nouvelle colonne modifiable demande une modification **et** un test ; les données de reprise exigent des techniques de migration spécifiques (§2.3).
- **Limites (README §9.2 et §16) :**
  - dans l'image `postgres:18`, `janus_app` est **superutilisateur** : il peut désactiver les triggers. En production, il faut un rôle propriétaire `NOSUPERUSER` distinct ;
  - les triggers protègent contre l'erreur et l'accident, pas contre un superutilisateur : une immuabilité légale exige un export en continu vers un stockage WORM ou un SIEM (planifié) ;
  - `SET LOCAL log_statement = 'none'` n'est effectif que sous un rôle superutilisateur ;
  - le compose démarre en `Development` par défaut : les gardes de production ne s'exécutent donc pas dans la pile locale (elles sont couvertes par des tests dédiés).
