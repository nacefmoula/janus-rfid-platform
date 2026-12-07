# ADR-001 — Monolithe modulaire et domaine pur

- **Statut :** Accepté et implémenté (lots 4.1 et 4.2, PR #30). ADR rétrospectif, rédigé en décembre 2026 pour documenter une décision déjà appliquée.
- **Décideur :** propriétaire du projet.
- **Voir aussi :** [ADR-002](ADR-002-ecritures-financieres-transactionnelles.md), [ARCHITECTURE.md](../ARCHITECTURE.md).

## 1. Contexte

Jusqu'au lot 3D, toute l'API tenait dans un seul fichier `Program.cs` de 1 638 lignes : routes, règles de tarification, anti-passback, idempotence, résilience PostgreSQL, migrations et données de démonstration. L'analyse du dépôt (`docs/ANALYSE_PROJET.md`, version de novembre 2026) l'avait classé parmi les dix risques principaux, pour trois raisons :

1. **Impossible de tester une règle métier sans base de données.** Chaque test passait par `WebApplicationFactory` et un PostgreSQL réel, donc lent et dépendant de l'environnement.
2. **Duplication.** La boucle de transaction (verrou, retries, réconciliation) existait en trois exemplaires (validation, PUT de carte, crédit), avec un risque de divergence sur une zone financière.
3. **Évolution bloquée.** Le projet doit devenir multi-organisation (lot 5) puis accueillir une borne autonome (ADR-006), qui devra réutiliser les mêmes règles dans un autre processus.

## 2. Décision

1. **Un seul déployable** (monolithe), organisé en modules. Pas de microservices : un seul propriétaire, une seule base, des invariants financiers qui exigent une transaction unique.
2. **`Janus.Domain` : projet de règles pures**, sans aucune dépendance d'infrastructure (ni EF Core, ni ASP.NET, ni Npgsql). Il contient :
   - les entités (`TransitCard`, `Organization`, `Terminal`, `ValidationEvent`, `WalletLedgerEntry`…) ;
   - les règles : `ValidationPolicy.Decide`, `CreditPolicy`, `TransitCard.Debit/Credit`, `TerminalAccessPolicy`, `CardOrganizationPolicy`, `TerminalTokenLifetime` ;
   - les formats contractuels : `ValidationPayloadFingerprint`, `LedgerIdempotencyKeys`, `TerminalToken`, `OrganizationDefaults` ;
   - les bornes de schéma partagées : `JanusSchemaLimits`.
3. **`Janus.Api` : orchestration uniquement.** `Program.cs` est une racine de composition de 44 lignes. Chaque fonctionnalité a son dossier `Features/<Nom>/` (endpoints et contrats). L'infrastructure est isolée dans `Infrastructure/Persistence`, `Security`, `Observability` et `Configuration`.
4. **Règle d'équipe :** « règle métier = code dans `Janus.Domain` + test unitaire ; les endpoints ne font qu'orchestrer ». Elle figure dans `CLAUDE.md`.
5. **`TreatWarningsAsErrors`** dans `Directory.Build.props`, pour que la qualité du code soit imposée par le compilateur.

## 3. Alternatives écartées

| Alternative | Pourquoi écartée |
|---|---|
| Microservices (wallet, validation, terminaux séparés) | Une transaction financière unique couvre carte, ledger, validation et audit. Les séparer imposerait des sagas et de la cohérence à terme sur de l'argent, sans bénéfice pour un seul propriétaire. |
| Architecture hexagonale complète (ports et adaptateurs partout) | Cérémonie disproportionnée. Le domaine pur et une seule abstraction transactionnelle (`FinancialTransactionRunner`) suffisent à obtenir la testabilité. |
| Garder `Program.cs` et ajouter des tests | Ne résolvait ni la duplication ni l'impossibilité de réutiliser les règles côté borne. |

## 4. Conséquences

- **Positives**
  - Les règles se testent en 0,1 s sans base (suite `Janus.Domain.Tests`, 85 tests au dernier relevé du README).
  - Un seul endroit pour modifier la décision de validation, ce qui garantit la cohérence entre le chemin en ligne actuel et la future borne autonome (ADR-006 : `Janus.Edge` référencera `Janus.Domain`).
  - Le code des endpoints est devenu court et lisible.
- **Négatives**
  - Il faut discipline et revue pour empêcher que la logique ne « redescende » dans les endpoints. Les endpoints `Cards` en portent encore un peu (pagination, normalisation d'UID), listé dans la dette.
  - Les formats contractuels (empreinte, clés d'idempotence) deviennent intouchables : toute modification doit passer par une nouvelle version, jamais une édition.
