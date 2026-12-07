# ADR-007 — Isolation multi-organisation par Row-Level Security et opérateurs par organisation (lot 5B)

- **Statut :** Décisions de principe prises par le propriétaire le 27 novembre 2026 ; **mise en œuvre suspendue** depuis le 28 novembre (priorité à l'ADR-006). Aucun code du lot 5B n'est écrit.
- **Voir aussi :** [ADR-005](ADR-005-organisations-et-bornes-enrolees.md), [ADR-004](ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md), [ADR-006](ADR-006-validation-autonome.md).
- **Numérotation :** cet ADR porte le numéro 007 parce que l'ADR-006 existait déjà ; il consigne des décisions antérieures à l'ADR-006.

## 1. Contexte

Le lot 5A isole les organisations **dans le code** : les requêtes de borne filtrent par `OrganizationId`. C'est insuffisant pour un produit multi-clients :

- un seul `Where` oublié dans une future requête suffirait à exposer les données d'un client à un autre ;
- les routes d'administration sont globales ;
- l'administrateur est unique et statique ; l'audit ne distingue pas les personnes.

## 2. Décisions de principe (propriétaire, 27 novembre 2026)

1. **Base partagée + Row-Level Security PostgreSQL** (pas de schéma par organisation, pas de filtre applicatif seul).
2. **Découpage :**
   - 5A (livré) : organisations, bornes enrôlées, données rattachées, isolation applicative ;
   - 5B : RLS et opérateurs par organisation, en sous-lots 5B.1, 5B.2, 5B.3.
3. **Contexte RLS :** un intercepteur de connexion EF Core positionne `janus.organization_id` (via `set_config`) ; `FORCE ROW LEVEL SECURITY`, **fermé par défaut** (sans contexte, aucune ligne et aucune erreur).
4. **Administrateur de plateforme :** un rôle PostgreSQL distinct `janus_platform` avec `BYPASSRLS`, utilisé uniquement par les routes de plateforme.
5. **Opérateurs :** table `Operators` avec jetons opaques hachés, rôles `OrgAdmin` et `OrgViewer`, expirants, révocables et audités. OIDC viendra plus tard.
6. **UID de carte existant dans une autre organisation :** réponse générique `409 card_uid_unavailable`, qui ne révèle jamais où la carte existe.
7. **Rotation du jeton d'une borne :** l'ancien jeton est invalide dès le COMMIT, avec audit `TERMINAL_TOKEN_ROTATED`. Autorisée pour un jeton expiré mais non révoqué ; **jamais** pour un jeton révoqué.
8. **Suspension et réactivation d'organisation :** avec audit, dans le périmètre 5B.

## 3. Corrections exigées avant le codage du 5B.1

Le propriétaire a imposé, avant de coder, de présenter le SQL de migration et la liste de tests, avec ces exigences :

- les politiques utilisent `NULLIF(current_setting('janus.organization_id', true), '')::int`, et le test « contexte manquant » vérifie **0 ligne et aucune erreur** ;
- l'organisation est résolue depuis le principal **avant** qu'un `DbContext` métier n'ouvre une connexion. Tests obligatoires : (a) la réconciliation après commit ambigu (scope DI neuf, ADR-002) conserve la même organisation ; (b) la réutilisation d'une connexion du pool ne conserve jamais l'organisation précédente ;
- la résolution d'une borne à partir de l'empreinte du jeton (qui a lieu **avant** de connaître l'organisation) passe par une fonction `janus_resolve_terminal` : `SECURITY DEFINER`, `SET search_path = pg_catalog, public`, `REVOKE EXECUTE FROM PUBLIC`, `GRANT` au seul rôle runtime, propriétaire non superutilisateur. Test : un hash inconnu ne renvoie rien, et aucune colonne supplémentaire n'est exposée ;
- expliquer et documenter comment les migrations de données fonctionnent avec `FORCE RLS` et un migrateur `NOSUPERUSER` en production (migrateur `BYPASSRLS`, ou contexte positionné dans la migration) ;
- `janus_platform` ne fait que préparer et vérifier des données dans les tests ; les requêtes de borne des tests existants doivent passer par le rôle runtime sous RLS ;
- README §16 : le conteneur `api` détient le mot de passe de `janus_platform` ; une injection SQL dans une route de plateforme contournerait la RLS ; la garantie couvre les requêtes de borne (et d'opérateur au 5B.2).

## 4. Pourquoi ce choix

| Option | Verdict |
|---|---|
| Filtre applicatif seul | Rejeté : une erreur de développeur = fuite entre clients. La RLS rend la base **elle-même** responsable de l'isolation. |
| Schéma ou base par organisation | Rejeté : multiplication des migrations, des sauvegardes et du pooling pour des gains d'isolation marginaux à ce stade. |
| RLS ouverte par défaut | Rejeté : un contexte oublié ne doit jamais donner accès à tout ; la politique est fermée par défaut. |
| Opérateurs authentifiés par OIDC dès le 5B | Reporté : jetons opaques d'abord (même mécanisme que les bornes, déjà éprouvé), OIDC ensuite. |

## 5. Risques et points ouverts

- **Priorité :** le 5B est en pause. Tant qu'il n'est pas livré, l'isolation reste applicative (ADR-005 §4) et le produit ne doit pas héberger plusieurs clients réels.
- **Interaction avec l'ADR-006 :** la liste signée téléchargée par une borne, la quarantaine ou la créance hors ligne et les nouveaux endpoints de lot devront porter `OrganizationId` dès leur création et fonctionner sous RLS.
- **Unicité de l'UID de carte :** à trancher avant le 5B.1 (unicité globale assumée, ou `(OrganizationId, Uid)`, ce qui change la clé de recherche partout).
- **Pooling :** le contexte RLS par connexion est le point le plus délicat (fuite d'organisation entre deux requêtes) ; il est couvert par des tests obligatoires (§3).
