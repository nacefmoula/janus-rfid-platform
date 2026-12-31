# Décisions d'architecture (ADR)

Un ADR (*Architecture Decision Record*) consigne **une décision structurante, son contexte, les alternatives écartées et ses conséquences**. Il se lit avant de modifier la zone concernée.

| ADR | Titre | Statut |
|---|---|---|
| [001](ADR-001-monolithe-modulaire-et-domaine-pur.md) | Monolithe modulaire et domaine pur | Accepté, implémenté (lots 4.1, 4.2) |
| [002](ADR-002-ecritures-financieres-transactionnelles.md) | Écritures financières : verrou pessimiste, idempotence, réconciliation | Accepté, implémenté |
| [003](ADR-003-journal-comptable-append-only.md) | Journal comptable append-only et recharge par crédit delta | Accepté, implémenté (lots 3B, 3D) |
| [004](ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md) | Moindre privilège PostgreSQL, migrateur isolé, triggers | Accepté, implémenté (lots 2B à 2C.1, 4.2, 5A) |
| [005](ADR-005-organisations-et-bornes-enrolees.md) | Organisations et bornes enrôlées en base | Accepté, implémenté (lot 5A) |
| [006](ADR-006-validation-autonome.md) | Validation autonome des bornes et synchronisation différée | Remplacé en partie par l'ADR-009 (modèle, listes, décisions 4a à 4e) et l'ADR-010 (débit au règlement) |
| [007](ADR-007-isolation-multi-organisation-rls.md) | Isolation par Row-Level Security et opérateurs (lot 5B) | Décisions de principe prises, mise en œuvre **suspendue** |
| [008](ADR-008-contrats-de-pagination-uniques.md) | Un seul contrat par liste : suppression de `/api/demo/cards` et du contrat d'audit historique | Proposé (lot qualité) |
| [009](ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md) | Porte-monnaie hybride et actions de recharge (aligné sur le cahier des charges) | Accepté (7 décembre 2026), lots 6.0 et 6A (6A.1 et 6A.2) mis en œuvre ; remplacé en partie par l'ADR-010 (porte-monnaie, compte miroir en argent, actions, lot 6B) |
| [010](ADR-010-abonnements-sans-porte-monnaie.md) | Abonnements sans porte-monnaie (vente au guichet, journée de service, profils) | Accepté (9 décembre 2026) ; lots 7.0 à 7.3 et partie borne du 6C mis en œuvre ; listes signées du 7.4 reprises par l'ADR-012 |
| [011](ADR-011-comptes-nominatifs-et-sessions.md) | Comptes nominatifs, sessions et droits par rôle | Accepté (22 décembre 2026), implémenté (lot R1) |
| [012](ADR-012-transport-et-identite-des-equipements.md) | Transport chiffré et identité des équipements | Accepté (22 décembre 2026), implémenté (lot R10) |
| [013](ADR-013-comptabilite-calculee-des-ventes-signees.md) | Comptabilité calculée des ventes signées | Accepté (22 décembre 2026), implémenté (lots R6 et R7) |
| [014](ADR-014-applications-mobiles.md) | Applications mobiles : session liée au téléphone, contrôle sans réseau | Accepté (23 décembre 2026), implémenté ; précisé le 24 décembre après audits |
| [015](ADR-015-noms-en-arabe.md) | Noms en arabe : un glossaire à côté du référentiel | Accepté (24 décembre 2026), implémenté |
| [016](ADR-016-programme-de-la-borne.md) | Programme de la borne et matériel interchangeable | Accepté (24 décembre 2026), implémenté ; pilote des vraies cartes à écrire avec le matériel |
| [017](ADR-017-titre-numerique-et-bus-sans-machine.md) | Titre numérique : QR dynamique, contrôle hors ligne et bus sans machine | Proposé (25 décembre 2026) ; prototype en simulation, à valider par l'encadrant |
| [018](ADR-018-abonnement-en-ligne-et-paiement.md) | Abonnement en ligne : dossier, décision et paiement | Proposé (25 décembre 2026) ; prototype, paiement simulé |
| [019](ADR-019-photo-et-justificatifs.md) | Photo analysée et justificatifs | Proposé (25 décembre 2026) ; prototype, à relire par un juriste |
| [020](ADR-020-titre-numerique-vendu-au-guichet.md) | Titre numérique vendu au guichet | Proposé (25 décembre 2026) ; prototype |
| [021](ADR-021-trajets-comptes-par-autocollant.md) | Trajets comptés par l'autocollant du bus | Proposé (26 décembre 2026) ; prototype |
| [022](ADR-022-lecteur-de-codes-a-la-montee.md) | Lecteur de codes QR à la montée | Proposé (31 décembre 2026) ; prototype |

Les ADR 001 à 005 et 007 ont été rédigés **a posteriori** (décembre 2026) à partir du code, de l'historique des lots et des décisions du propriétaire ; ils documentent des choix réellement appliqués. L'ADR 006 a été écrit avant tout code. Le numéro 007 vient de l'ordre de rédaction, pas de l'ordre des décisions.

Les renvois « README §… » des ADR 001 à 010 visent l'ancien README, gardé tel quel dans [HISTORIQUE_TECHNIQUE.md](../HISTORIQUE_TECHNIQUE.md).

## Convention

- Un ADR n'est **jamais réécrit** pour changer d'avis : on en crée un nouveau qui remplace l'ancien (champ « Statut » mis à jour : *Remplacé par ADR-xxx*).
- Format : contexte, décision, alternatives écartées, conséquences et limites.
- Une décision de contrat d'API ou de règle métier est **annoncée avant le code** et consignée ici.

## Documents liés

- [ARCHITECTURE.md](../ARCHITECTURE.md) : structure technique et flux.
- [REGLES_METIER.md](../REGLES_METIER.md) : règles fonctionnelles et leurs raisons.
- [ANALYSE_PROJET.md](../ANALYSE_PROJET.md) : état du projet, risques, feuille de route.
