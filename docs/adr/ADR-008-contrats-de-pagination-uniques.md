# ADR-008 — Un seul contrat par liste : suppression des endpoints hérités (lot qualité)

- **Statut :** Proposé (lot qualité), à valider par le propriétaire avant fusion.
- **Voir aussi :** [ANALYSE_PROJET.md §10](../ANALYSE_PROJET.md#10-dette-technique-et-documentaire).
- **Code :** `Common/Pagination.cs`, `Features/Cards/CardsEndpoints.cs`, `Features/Wallet/WalletEndpoints.cs`, `Features/Simulator/SimulatorEndpoints.cs`, `Janus.Web/src/app/features/audit/*`.

## 1. Contexte

Deux contrats coexistaient depuis l'ajout de la pagination serveur (PR #25) :

- `GET /api/demo/cards` renvoyait un tableau brut (`limit`, `offset`), doublon de `GET /api/cards` (paginé, filtrable) avec la même politique `AdminOnly`. Seul le sélecteur de carte de l'écran d'audit l'utilisait encore.
- `GET /api/cards/{uid}/audit` acceptait `page/pageSize` **ou** `limit/offset` et renvoyait les mêmes lignes deux fois (`items` et `auditLogs`), avec `limit` et `offset` en plus de `page`, `pageSize` et `totalPages`.

Chaque handler relisait aussi `page`, `pageSize`, `limit` et `offset` à la main, avec les mêmes bornes recopiées.

## 2. Décision

1. **Suppression de `GET /api/demo/cards`** (réponse 404). L'inventaire passe uniquement par `GET /api/cards`. L'écran d'audit charge la première page (`pageSize=100`) pour son sélecteur.
2. **Contrat d'audit unique** : `page` (≥ 1, défaut 1) et `pageSize` (1..100, défaut 25) ; réponse `{cardUid, items, page, pageSize, totalCount, totalPages}`. Les paramètres `limit` et `offset` sont ignorés ; `auditLogs`, `limit` et `offset` disparaissent de la réponse.
3. **Lecture centralisée** : `PageRequest.FromQuery` (page) et `OffsetRequest.FromQuery` (décalage) appliquent les bornes en un seul endroit. Les contrats `limit/offset` de `GET /api/cards/{uid}` (transactions) et `GET /api/simulator/cards` sont **conservés** tels quels : ils ne sont pas dupliqués.

## 3. Alternatives écartées

- **Garder les alias avec dépréciation** (`Deprecation` / `Sunset`) : aucun client externe connu ; l'interface Angular, les tests et le simulateur sont dans ce dépôt et migrent dans la même PR.
- **Rediriger `/api/demo/cards` vers `/api/cards`** : la forme de réponse diffère (tableau contre page), une redirection casserait quand même les clients.

## 4. Conséquences

- Un client qui appelait `/api/cards/{uid}/audit` **sans paramètre** reçoit désormais 25 lignes au lieu de 50.
- Le libellé de métrique `endpoint="/api/demo/cards"` disparaît ; `GET /api/cards` reçoit son propre libellé au lieu de `other`.
- Les tests (`PaginationTests`, `SecurityHardeningTests`, `test_api.py`, specs Angular) vérifient le contrat unique et l'absence de l'ancien endpoint.
