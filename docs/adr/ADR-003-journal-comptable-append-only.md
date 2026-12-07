# ADR-003 — Journal comptable unique, append-only, et recharge par crédit delta

- **Statut :** Accepté et implémenté (lots 3B et 3D, PR #27 et #29). ADR rétrospectif, rédigé en décembre 2026.
- **Voir aussi :** [ADR-002](ADR-002-ecritures-financieres-transactionnelles.md), [REGLES_METIER.md](../REGLES_METIER.md).
- **Code :** `Domain/Wallet/*`, `Features/Wallet/WalletEndpoints.cs`, `Features/Cards/CardsEndpoints.cs`, migration `AddWalletLedger`.

## 1. Contexte : le défaut qu'il fallait corriger

Avant le lot 3, la « recharge » était un `PUT /api/cards/{uid}` qui **affectait un solde absolu**. L'interface lisait le solde à l'ouverture de la modale, ajoutait localement le montant, puis envoyait la valeur finale. Conséquences :

- **Perte de mise à jour.** Un débit de borne survenu entre la lecture et l'envoi était écrasé : de l'argent était recréé. Le verrou `FOR UPDATE` ne protège pas d'une valeur périmée envoyée par le client. C'était le risque n° 1 de l'analyse.
- **Aucune preuve comptable.** Les débits allaient dans `FareTransactions`, mais les crédits n'étaient tracés que dans l'audit administratif. Impossible de reconstituer ou de réconcilier un solde.
- **Révoquer réécrivait aussi le solde**, puisque `balanceMillimes` était obligatoire dans le `PUT`.

## 2. Décision

### 2.1 Une seule table de vérité : `WalletLedgerEntries`

**Tout mouvement de solde écrit une ligne du journal dans la même transaction que la modification de `Cards.BalanceMillimes`.** Chaque ligne porte :

- un `EntryType` pris dans une liste fermée : `OPENING_BALANCE`, `FARE_DEBIT`, `ADMIN_CREDIT`, `ADMIN_ADJUSTMENT` ;
- un `AmountMillimes` signé et non nul (positif = crédit, négatif = débit) ;
- un `BalanceAfterMillimes` jamais négatif ;
- une `IdempotencyKey` unique, un `Actor` (identité authentifiée) et un `Reason` ;
- l'`OrganizationId` de la carte.

**Invariant :** pour chaque carte, `SUM(AmountMillimes) == Cards.BalanceMillimes`. Il est exposé par `GET /api/cards/{uid}/ledger` (`ledgerSumMillimes`, `isBalanced`) et vérifié par les tests.

### 2.2 Immuabilité

- Triggers `BEFORE UPDATE OR DELETE` et `BEFORE TRUNCATE` : toute modification lève `integrity_constraint_violation`. Une erreur se corrige par une **nouvelle écriture** (par exemple `ADMIN_ADJUSTMENT`), jamais par une réécriture.
- Le rôle runtime n'a que `SELECT` et `INSERT` sur la table (ADR-004).
- Un nouveau type d'écriture exige une migration de `CK_WalletLedgerEntries_EntryType` : la liste n'est pas extensible par accident.

*Limite assumée :* un propriétaire de table ou un superutilisateur peut désactiver un trigger. Les triggers protègent contre l'erreur et l'accident, pas contre un administrateur de base malveillant. La réponse à ce risque est l'export vers un stockage non modifiable (WORM/SIEM), planifié (README §15.2).

### 2.3 Recharge = crédit delta idempotent

`POST /api/cards/{uid}/credits` avec `{ operationId, amountMillimes, reason }` :

- `operationId` : UUID **généré par le client**, obligatoire. La clé du journal est `credit:{operationId}`.
- Le crédit est un **delta appliqué sous verrou de ligne** : il ne peut pas écraser un débit concurrent.
- Rejeu identique : 200 `duplicate = true`. Même `operationId` avec une carte ou un montant différents : 409 `idempotency_conflict`.
- Montant entre 1 et un plafond (`Wallet:MaxCreditMillimes`, défaut 1 000 000 millimes = 1 000 TND), motif obligatoire de 256 caractères au plus.
- Refus d'une carte révoquée (409 `card_revoked`) et d'un solde qui dépasserait `int.MaxValue` (422).
- Chaque crédit écrit aussi une ligne de `CardAuditLogs` (`ADMIN_CARD_CREDITED`).
- L'interface **réutilise le même `operationId`** lors d'un nouvel essai après une erreur réseau : un double clic ou un timeout ne peut donc pas créditer deux fois.

### 2.4 Le `PUT` absolu devient un outil de correction

Il reste disponible pour créer une carte ou corriger un solde, mais :

- toute modification du solde d'une carte existante **exige** `expectedBalanceMillimes` (sinon 428 `expected_balance_required`, avec le solde courant en réponse) ;
- si le solde réel a changé depuis la lecture, 409 `stale_balance` : on refuse au lieu d'écraser ;
- le delta est écrit dans le ledger (`ADMIN_ADJUSTMENT`, ou `OPENING_BALANCE` à la création), avec une clé `admin-set:{guid}` unique par écriture ;
- changer uniquement le statut ou le libellé n'écrit aucune ligne de ledger (delta nul).

### 2.5 Reprise de l'existant

La migration `AddWalletLedger` crée une écriture `OPENING_BALANCE` (acteur `MIGRATION`) pour chaque carte au solde non nul. L'invariant est donc vrai dès l'application de la migration, sans réécrire l'historique.

## 3. Alternatives écartées

| Alternative | Raison du rejet |
|---|---|
| Garder `FareTransactions` comme seul historique | Ne couvre pas les crédits. `FareTransactions` reste utile comme registre billettique des débits, mais n'est pas un journal comptable complet. |
| Comptabilité en partie double (comptes de contrepartie) | Sur-dimensionné pour un porte-monnaie à une seule jambe. À reconsidérer si une créance hors ligne est introduite (ADR-006 §4a, option a3). |
| Solde calculé à la volée (`SUM`) sans colonne `BalanceMillimes` | Rendrait chaque validation proportionnelle à l'historique de la carte et empêcherait un `CHECK (solde >= 0)` simple. On garde les deux, liés par l'invariant et par le verrou. |
| Supprimer le `PUT` absolu | Perd la possibilité de corriger une erreur d'exploitation. Il est gardé, mais protégé et tracé. |

## 4. Conséquences

- **Positives :** plus de perte de mise à jour ; solde réconciliable à tout moment ; preuve comptable de chaque mouvement ; idempotence des recharges ; piste d'audit horodatée avec l'identité de l'acteur.
- **Négatives :** chaque mouvement écrit trois choses (carte, ledger, éventuellement audit), d'où une transaction un peu plus lourde ; l'ajout d'un type d'écriture exige une migration et une mise à jour du domaine ; la contrainte `solde >= 0` est une hypothèse forte que l'ADR-006 pourrait remettre en cause (dette hors ligne).
- **Changement de contrat d'API :** le `PUT` renvoie désormais 428 ou 409 là où il écrasait silencieusement ; les clients doivent envoyer `expectedBalanceMillimes`.
