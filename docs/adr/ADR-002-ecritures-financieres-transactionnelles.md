# ADR-002 — Écritures financières : verrou pessimiste, idempotence et réconciliation après commit ambigu

- **Statut :** Accepté et implémenté (lots P1 à P5, 2C, 3B, 4.2). ADR rétrospectif, rédigé en décembre 2026.
- **Voir aussi :** [ADR-003](ADR-003-journal-comptable-append-only.md), [ADR-001](ADR-001-monolithe-modulaire-et-domaine-pur.md), [ADR-006](ADR-006-validation-autonome.md).
- **Code :** `Infrastructure/Persistence/FinancialTransactionRunner.cs`, `Features/Validations/ValidationEndpoints.cs`, `Features/Wallet/WalletEndpoints.cs`, `Domain/Validations/*`.

## 1. Contexte et exigences

Un passage de carte débite de l'argent. Les contraintes sont :

1. **Jamais de solde négatif**, même avec deux bornes qui présentent la même carte au même instant.
2. **Jamais de double débit** quand une borne rejoue sa requête (timeout réseau, redémarrage, réponse perdue).
3. **Jamais de débit perdu ni dupliqué** quand la connexion saute pendant le `COMMIT` : le client ne sait pas si l'opération a été enregistrée (« commit ambigu »).
4. **Une réponse déterministe** : rejouer un événement doit rendre la décision d'origine, pas une nouvelle décision calculée sur un état modifié depuis.

## 2. Décision

### 2.1 Verrou pessimiste par carte

Chaque opération financière lit la carte avec `SELECT * FROM "Cards" WHERE "Uid" = @uid [AND "OrganizationId" = @org] FOR UPDATE` dans une transaction `READ COMMITTED`. Les opérations concurrentes sur une même carte sont donc sérialisées par la base ; la décision (solde suffisant ? anti-passback ?) est évaluée **sous verrou**, sur l'état réel.

*Pourquoi pas SERIALIZABLE ?* Cela provoquerait des échecs de sérialisation (40001) fréquents sous charge, avec des retries à gérer partout. Le verrou de ligne cible exactement la ressource en conflit (la carte) et reste simple à raisonner. Les erreurs 40001 et 40P01 sont quand même gérées par le runner, par défense.

### 2.2 Idempotence par clé métier unique

- Une validation est identifiée par `(TerminalId, EventId)` : index unique sur `Validations` et sur `FareTransactions`.
- Le `PayloadHash` (SHA-256 du payload canonique : `eventId`, `cardUid` normalisé, `occurredAt` en UTC, `eventType`) distingue :
  - **rejeu exact** (même empreinte) : 200 avec `duplicate = true` et la décision d'origine, **sans nouveau débit** ;
  - **conflit** (même `eventId`, contenu différent) : 409 `idempotency_conflict`.
- Un crédit est identifié par `credit:{operationId}` (voir ADR-003), dans l'index unique du journal comptable.
- Les formats de l'empreinte et des clés sont **contractuels** et figés par des tests (voir §5).

### 2.3 Un seul exécuteur transactionnel : `FinancialTransactionRunner`

Toute écriture financière déclare une `FinancialOperation` ; la boucle de résilience n'existe qu'une seule fois :

| Situation | Comportement |
|---|---|
| Opération déjà engagée (pré-contrôle `FindCommittedAsync`, hors transaction) | Réponse de rejeu ou de conflit, sans ouvrir de transaction. |
| Timeouts | `set_config('lock_timeout', …)` et `statement_timeout` locaux à la transaction (défauts 5 s et 10 s, bornés par configuration). |
| 23505 sur l'index d'idempotence (course entre deux requêtes identiques) | Relecture du gagnant dans un **scope neuf**, puis rejeu ou 409. |
| 23505 sur la création d'une carte (`RetryOnceOnUniqueViolation`) | Une seule reprise complète, qui verrouille la carte créée par le concurrent. |
| 55P03 (verrou) ou 57014 (instruction annulée) | 503 `database_busy`, **sans retry automatique** : on ne retente pas en aveugle sur une base saturée. |
| 40001 ou 40P01 | Jusqu'à 2 reprises, avec un délai croissant de 15 ms × n, chacune dans un nouveau scope. |
| Erreur pendant ou après `COMMIT` | **Réconciliation** : un scope DI neuf relit l'opération par sa clé d'idempotence. Trouvée : réponse de rejeu. Introuvable : une seule reprise, puis 503 `database_unavailable`. |
| Autre erreur | Journalisée, puis levée (500 masqué par le gestionnaire global). |

*Pourquoi un scope DI neuf pour la réconciliation ?* Après une erreur de commit, le `DbContext` et sa connexion peuvent être dans un état indéterminé. Réutiliser ce contexte pour vérifier le résultat pourrait donner une réponse fausse. On ne rejoue jamais l'écriture à l'aveugle : on **vérifie d'abord** si elle a été engagée.

### 2.4 Ordre normatif de la décision de validation

`ValidationPolicy.Decide` évalue, dans cet ordre : carte inconnue, carte révoquée, anti-passback, solde insuffisant, puis acceptation (raison `ACTIVE_CARD`). L'ordre est testé. Il détermine la raison affichée lorsque plusieurs conditions sont vraies (une carte révoquée sans solde est rejetée pour `CARD_REVOKED`, pas pour `INSUFFICIENT_FUNDS`).

### 2.5 Anti-passback

Une validation est refusée s'il existe une validation **acceptée** de la même carte sur la **même borne** dans la fenêtre (`AntiPassback:WindowSeconds`, 30 s par défaut). L'horloge utilisée est celle du serveur (`ReceivedAt`), et non `OccurredAt` déclaré par la borne : une borne ne peut pas contourner la règle en antidatant ses événements. L'évaluation a lieu sous le verrou de la carte, donc deux passages simultanés sont bien sérialisés. L'idempotence prime sur l'anti-passback (un rejeu n'est pas un second passage).

## 3. Alternatives écartées

| Alternative | Raison du rejet |
|---|---|
| Verrouillage optimiste (colonne de version) | Plus de conflits et de reprises côté client sur une carte très sollicitée ; le verrou de ligne est plus simple et le coût est faible (une ligne, transaction courte). |
| Idempotence uniquement applicative (cache mémoire) | Perdue au redémarrage et non partagée entre instances. Une contrainte d'unicité en base est la seule garantie fiable. |
| Retry automatique après timeout de verrou | Amplifie la charge au pire moment ; on préfère un 503 explicite, que la borne rejoue avec le même `eventId`. |
| « Fire and forget » du ledger après la transaction | Briserait l'invariant `SUM(ledger) = solde` en cas de crash entre les deux. Le ledger est écrit dans la même transaction (ADR-003). |

## 4. Conséquences

- **Positives**
  - Les invariants financiers reposent sur des mécanismes de la base (verrou, unicité, `CHECK`), pas sur l'exactitude de la logique applicative.
  - Une seule boucle de résilience à auditer et à tester ; l'ADR-006 la réutilise pour régler les lots d'événements des bornes.
  - Les tests de concurrence couvrent les doubles débits, les rejeux, le commit ambigu, la course 23505 et le `lock_timeout`.
- **Négatives et limites**
  - Le verrou de ligne fait de la carte un point de sérialisation : le débit sur une même carte est séquentiel (acceptable : une carte ne passe pas mille fois par seconde).
  - Chaque passage coûte une requête serveur et un verrou : c'est la motivation de l'ADR-006 (validation autonome).
  - La réconciliation après commit ambigu n'est testée que par **injection d'exception applicative** (`Test09`), pas par une vraie coupure TCP. Un test `toxiproxy` ou `tc netem` reste à écrire (README §16, risque 6).
  - La forme de la réponse de rejeu varie légèrement : le solde et le montant débité sont présents seulement dans le cas réconcilié.

## 5. Garde-fous associés (règles du dépôt)

- Ne jamais réécrire une boucle de transaction à la main : déclarer une `FinancialOperation`.
- Ne jamais modifier `ValidationPayloadFingerprint` ni `LedgerIdempotencyKeys` : un test compare des valeurs figées.
- Ne jamais affaiblir les index uniques `Validations (TerminalId, EventId)` et `WalletLedgerEntries.IdempotencyKey`.
- Utiliser le `TimeProvider` injecté, pas `DateTimeOffset.UtcNow` (les tests d'anti-passback pilotent l'horloge avec `SimulatedTimeProvider`).
