# ADR-006 — Validation autonome des bornes (edge) et synchronisation différée

- **Statut :** **Remplacé en partie par l'[ADR-009](ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md)** (7 décembre 2026), qui aligne la validation autonome sur le cahier des charges (porte-monnaie hybride, §9.1). Remplacés : le modèle de l'option B et sa fenêtre de double dépense (§1.2 à §1.4), le contenu des listes (§3), les choix 4a à 4e (§4) et le découpage en lots (§7). Restent valables, avec les adaptations de l'ADR-009 §4 : le contrat de lot (§2), ce qui reste valable dans l'existant (§5) et le composant borne (§6). **Remplacé aussi en partie par l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md)** (9 décembre 2026) : au §5, la clé `fare:{terminal}:{eventId}` comme garantie d'un débit de règlement et `FinancialTransactionRunner` pour régler chaque événement (plus d'argent au règlement).
- **Date :** 28 novembre 2026
- **Contexte de décision :** la direction demande que les bornes de transport ne contactent plus le serveur à chaque passage. Le lot 5B (Row-Level Security, opérateurs) et le lot qualité sont mis en pause.
- **Remplace partiellement :** le modèle « en ligne » actuel (`POST /api/validations`, une décision serveur par passage sous verrou de ligne), qui reste disponible pour les bornes connectées (§5).

---

## 1. Contexte et modèle retenu

### 1.1 Aujourd'hui (vérifié dans le code)
- La borne envoie chaque passage à `POST /api/validations` ([`ValidationEndpoints.cs`](../../src/Janus.Api/Features/Validations/ValidationEndpoints.cs)). Le serveur décide **sous verrou de ligne** (`SELECT … FOR UPDATE` sur `Cards`) avec [`ValidationPolicy.Decide`](../../src/Janus.Domain/Validations/ValidationPolicy.cs) (ordre : carte inconnue, révoquée, anti-repassage, solde insuffisant, acceptation), débite et écrit `Validations`, `FareTransactions` et `WalletLedgerEntries` (`fare:{terminal}:{eventId}`) dans la même transaction.
- L'anti-repassage compare l'horloge **serveur** (`ReceivedAt`) sur la **même borne** (fenêtre de 30 s par défaut).
- Le solde ne peut jamais être négatif : `CK_Cards_BalanceMillimes_NonNegative`, `CK_WalletLedgerEntries_BalanceAfterNonNegative` et `TransitCard.Debit` (exception si solde insuffisant).
- Sans réseau, aucune validation n'est possible : c'est ce que la direction veut changer.

### 1.2 Option B — version 1 (retenue)
La borne **décide localement** à partir de listes synchronisées, **enregistre chaque passage localement de façon durable avant d'ouvrir le portillon**, puis envoie les passages par lots quand le réseau le permet.

```mermaid
sequenceDiagram
    participant C as Carte
    participant E as Borne (Janus.Edge)
    participant S as Serveur (Janus.Api)
    S-->>E: Listes versionnées et signées (révocations, droits, tarifs, config)
    C->>E: Présentation (UID)
    E->>E: Décision locale (ValidationPolicy partagée) + écriture SQLite (fsync)
    E-->>C: Portillon ouvert / refus
    Note over E: Hors ligne : la file d'envoi grossit, rien n'est perdu
    E->>S: Lot d'événements (idempotent : TerminalId + EventId)
    S->>S: Règlement par événement (FinancialTransactionRunner) + détection d'anomalies
    S-->>E: Résultat par événement + version de listes la plus récente
```

**Principe clé :** côté serveur, un événement de lot n'est plus une *demande de décision* mais un **fait déjà accompli** (le portillon s'est ouvert ou non). Le serveur ne « refuse » pas un passage déjà effectué : il **l'enregistre, le règle financièrement et signale une anomalie** s'il n'aurait pas pris la même décision. La décision de la borne et l'évaluation du serveur sont conservées toutes les deux.

**Atout architectural :** la règle de décision reste **une seule implémentation**, `Janus.Domain` (`ValidationPolicy`, `TransitCard`, `LedgerIdempotencyKeys`), référencée à la fois par l'API et par la borne. Les deux côtés ne peuvent pas diverger sur la règle, seulement sur les données (listes plus ou moins fraîches).

### 1.3 Fenêtre de risque entre deux synchronisations
**Définition :** pendant l'intervalle entre deux synchronisations réussies d'une borne, ses listes peuvent être en retard sur le serveur. Toute décision prise pendant ce retard peut contredire l'état réel.

**Exemple (double dépense) :** une carte possède exactement 1 trajet (solde = 1 tarif). Les bornes B1 et B2 sont hors ligne et ont la même liste. La carte passe sur B1 puis sur B2 : **les deux acceptent**. Au règlement, le second débit dépasse le solde. Plus généralement, une carte peut être acceptée sur `k` bornes déconnectées, pour une exposition maximale de `k × allocation hors ligne` par carte.

**Bornes de l'exposition (leviers configurables) :**
1. **Âge maximal des listes** `MaxListAge` : au-delà, la borne passe en mode dégradé (§4c) au lieu de continuer à décider sur des données trop anciennes.
2. **Allocation hors ligne par carte** (§4e) : la borne ne connaît pas un solde exact mais un plafond local, par exemple au plus N trajets ou au plus X millimes depuis la dernière synchronisation, décrémenté localement à chaque passage accepté.
3. **Intervalle de synchronisation** `SyncInterval` (cible : 1 à 5 min quand le réseau est disponible).

**Mesure (sans label à cardinalité non bornée) :**
| Indicateur | Source | Forme |
|---|---|---|
| Retard d'envoi `ReceivedAt − OccurredAt` | serveur, à chaque événement de lot | histogramme Prometheus `janus_edge_upload_delay_seconds` |
| Âge des listes au moment du passage (`OccurredAt − ListIssuedAt`) | champ `listVersion` de l'événement | histogramme `janus_edge_list_age_seconds` |
| Anomalies par type (`OFFLINE_OVERDRAFT`, `REVOKED_AT_EVENT_TIME`, `UNKNOWN_CARD_ACCEPTED`, `CLOCK_SKEW`, `SEQUENCE_GAP`, `CROSS_TERMINAL_PASSBACK`) | règlement serveur | compteur `janus_edge_anomalies_total{type}` |
| Montant exposé (dette ou quarantaine) | somme en base | compteur `janus_edge_anomaly_amount_millimes_total{type}` + requête SQL par organisation et par borne (jamais de code de borne en label) |
| Dernière synchronisation par borne | `Terminals.LastSyncAt`, `LastListVersion` | requête SQL / tableau de bord admin |

### 1.4 Option A — droits sur la carte (prévue avec le matériel DESFire EV3)
La carte porte elle-même son porte-monnaie ou ses titres (fichier valeur DESFire, compteur de transactions, MAC de transaction calculé avec une clé diversifiée gardée par un SAM dans la borne). La double dépense entre bornes disparaît, car l'état est sur la carte.

**Ce que la v1 prépare déjà pour l'option A :**
- **Abstractions côté borne :** `ICardReader` (lecteur simulé en v1, DESFire ensuite) et `IEntitlementSource` (v1 : `ListEntitlementSource` ; option A : `CardEntitlementSource`). Le moteur de décision ne dépend que de ces interfaces.
- **Contrat de montée extensible :** champs optionnels réservés `decisionSource` (`LIST` | `CARD`), `cardTransactionCounter`, `cardTransactionMac`, `keyVersion`, ignorés en v1 mais déjà acceptés et stockés. Ils restent **hors de** `ValidationPayloadFingerprint`, qui ne change pas.
- **Serveur toujours maître du règlement :** même avec l'option A, le serveur reste le registre comptable (`WalletLedgerEntries`) et vérifie a posteriori la cohérence (compteur carte strictement croissant, MAC valide) au lieu de décider.
- **Identité de borne prête pour une clé matérielle :** le jeton opaque actuel (lot 5A) authentifie la session ; un champ `edgeSignature` (signature du lot par une clé de borne, idéalement dans un élément sécurisé) est prévu et reste optionnel en v1.
- **Hors périmètre v1 :** gestion des clés SAM, personnalisation des cartes, diversification des clés.

---

## 2. Contrat de montée (borne → serveur)

### 2.1 Point d'entrée
Proposition : **`POST /api/terminals/me/validation-batches`**. Je propose ce nom plutôt que `/validations/batch` parce que le lot devient une ressource identifiée (`batchId`), ce qui rend la répétition idempotente au niveau du lot comme de l'événement. `me` signifie que l'identité de la borne vient **uniquement** du jeton (règle existante).

```jsonc
{
  "batchId": "9c1d…",                // UUID généré par la borne ; rejouer le même lot est sans effet
  "edgeSoftwareVersion": "6.0.0",
  "listVersion": 1842,               // version des listes appliquée par la borne au moment de l'envoi
  "clockOffsetMs": -350,             // décalage estimé à la dernière synchronisation (§4b)
  "events": [
    {
      "eventId": "3f2504e0-…",       // \
      "cardUid": "04A1B2C3D4E5F6",   //  | contenu IDENTIQUE à ValidationRequest :
      "occurredAt": "2026-11-28T08:01:12.120Z", //  | ValidationPayloadFingerprint inchangé
      "eventType": "TRANSPORT_VALIDATION",      // /
      "sequence": 120455,            // compteur monotone de la borne (détection de trous)
      "edgeDecision": "ACCEPTED",    // décision prise localement
      "edgeReason": "ACTIVE_CARD",
      "fareMillimes": 1500,          // tarif appliqué localement
      "tariffVersion": 7,
      "listVersion": 1840,           // version des listes au moment du passage
      "decisionSource": "LIST"       // réservé option A : LIST | CARD (+ champs carte optionnels)
    }
  ]
}
```

- **Empreinte :** `ValidationPayloadFingerprint` continue de porter sur `(eventId, cardUid, occurredAt, eventType)` uniquement. Les champs de décision de la borne sont couverts par une **seconde empreinte**, `EdgeDecisionFingerprint`, stockée à côté. Un même `eventId` renvoyé avec une décision différente est un `CONFLICT`, même si l'empreinte du payload est identique.
- **Bornes de taille :** au plus **500 événements** et **256 Kio** par lot (`413 batch_too_large` sinon ; ces valeurs seront à confirmer par mesure). La borne découpe sa file.
- **Limitation de débit par événement :** un limiteur par borne dont le **coût est le nombre d'événements du lot** (`AcquireAsync(permitCount: events.Count)`). Valeurs proposées : 200 événements/s, rafale de 5 000, pour absorber le rattrapage après une longue coupure (8 h à 1 passage toutes les 5 s ≈ 5 800 événements). Au-delà : `429` avec `Retry-After`, et la borne réessaie le **même** `batchId`. Le limiteur par requête existant (`ValidationsPolicy`, 30 req/s) reste en place pour l'endpoint en ligne.

### 2.2 Traitement serveur
- **Règlement événement par événement, dans l'ordre de `sequence`**, chacun dans sa transaction via `FinancialTransactionRunner` : même verrou de carte, mêmes reprises 40001/40P01, même réconciliation après commit ambigu. Un événement en échec n'annule pas les autres.
- Pour chaque événement, le serveur calcule **sa propre évaluation** avec `ValidationPolicy` sur l'état serveur à `occurredAt`, et la compare à `edgeDecision`.
- Un lot rejoué (même `batchId`) renvoie les mêmes résultats, relus depuis la base sans nouveau traitement.

### 2.3 Réponse : un résultat par événement
`200 OK` dès que l'enveloppe est valide, y compris avec des résultats partiels :

| `result` | Sens | Effet en base |
|---|---|---|
| `RECORDED` | Nouvel événement, borne et serveur d'accord | `Validations` + éventuel débit (`fare:{terminal}:{eventId}`) |
| `DUPLICATE` | Même `(TerminalId, EventId)` et mêmes deux empreintes | aucun |
| `CONFLICT` | Même `eventId`, mais payload ou décision différents | aucun ; incident de sécurité journalisé |
| `ANOMALY` | Enregistré, mais le serveur n'aurait pas pris la même décision (`anomalyType`) | `Validations` + `EdgeAnomalies` ; règlement selon §4a |
| `INVALID` | Événement mal formé (ex. `eventType` inconnu, UID trop long) | aucun ; la borne le met de côté sans bloquer la file |

La réponse renvoie aussi `latestListVersion` et `serverTime`, pour que la borne sache s'il faut télécharger une mise à jour et recaler son horloge.

---

## 3. Contrat de descente (serveur → borne)

**`GET /api/terminals/me/lists?since={version}`**, toujours limité à l'organisation de la borne (isolation du lot 5A) :

- **Versionnement :** un compteur de version monotone **par organisation**, incrémenté à chaque changement pertinent (révocation, crédit, nouvelle carte, changement de tarif).
- **Delta ou instantané :** si `since` est connu et assez récent, le serveur renvoie le **différentiel** (`added`, `changed`, `removed` par liste) ; sinon un **instantané complet** (`"kind": "snapshot"`). `304 Not Modified` si la borne est à jour (`ETag` = version).
- **Contenu :**
  - `revocations` : UID révoqués (liste noire) ;
  - `entitlements` : droits hors ligne par carte active (§4e), jamais le solde exact par défaut ;
  - `tariffs` : tarifs versionnés avec date d'effet ;
  - `config` : `maxListAge`, fenêtre d'anti-repassage, plafonds hors ligne, `minEdgeSoftwareVersion` ;
  - `issuedAt`, `expiresAt` (au-delà, la borne passe en mode dégradé).
- **Vérifiabilité :** chaque réponse est **signée par le serveur** (ECDSA P-256, disponible nativement en .NET 10 ; `keyId` pour la rotation) sur un encodage canonique du contenu. La borne vérifie la signature avant d'appliquer la mise à jour (remplacement atomique dans SQLite), puis conserve la signature : les listes restent vérifiables au repos, et elles pourront être relayées d'une borne à l'autre plus tard. La clé publique est remise à l'enrôlement (lot 5A étendu).
- **Suivi :** la version appliquée par la borne est remontée (`listVersion` du lot) et enregistrée dans `Terminals.LastListVersion` et `LastSyncAt`, ce qui demandera un droit `UPDATE` par colonne et un test de privilèges, selon la règle existante.

---

## 4. Ce qui casse — choix soumis au propriétaire (non tranchés)

### 4a. Passage accepté hors ligne avec un solde serveur insuffisant
| Option | Description | Impact contraintes / code | Risque |
|---|---|---|---|
| **a1. Dette autorisée** | Le débit est appliqué, le solde devient négatif ; la carte passe à l'état « en anomalie » | `CK_Cards_BalanceMillimes_NonNegative` → `>= -PlafondDette` ; `CK_WalletLedgerEntries_BalanceAfterNonNegative` idem ; `TransitCard.Debit` accepte un débit de règlement hors ligne ; adapter `FinancialConcurrencyTests.Test08`, `PostgresSecurityTests` (ligne ~468), `WalletRulesTests` | Simple et comptablement exact, mais remet en cause un invariant fort documenté |
| **a2. Quarantaine** | Événement enregistré mais **non débité** ; ligne `EdgeAnomalies` « à régler » par un admin | Aucune contrainte modifiée ; le journal reste juste | Recette perdue tant que personne ne règle ; charge administrative |
| **a3. Créance séparée** *(piste)* | Débit jusqu'à 0, le reste en écriture `OFFLINE_RECEIVABLE` sur un compte de créance ; le prochain crédit solde d'abord la créance | Nouveau type de journal (migration `CK_WalletLedgerEntries_EntryType`) ; `Cards.BalanceMillimes >= 0` conservé ; nouvelle colonne ou vue de créance | Plus de code, mais garde l'invariant et la trace comptable |

### 4b. Horloge de la borne et anti-repassage
- **Confiance dans `OccurredAt` :** la borne recale son horloge sur `serverTime` à chaque synchronisation et envoie `clockOffsetMs`. Règles proposées :
  - futur de plus de 2 min par rapport à `ReceivedAt` → `ANOMALY CLOCK_SKEW` ;
  - antérieur au dernier `OccurredAt` accepté de la borne d'au moins 5 min → anomalie (horloge recalée en arrière) ;
  - plus vieux que `MaxOfflineDuration` (ex. 72 h) → anomalie `STALE_EVENT`.

  **À décider :** les seuils, et si une anomalie d'horloge entraîne quand même le débit.
- **Anti-repassage :** exécuté **par la borne**, sur son horloge locale, pour elle-même (même règle qu'aujourd'hui). Le serveur ne peut faire qu'un contrôle **a posteriori** entre bornes (`CROSS_TERMINAL_PASSBACK`, informatif). **Changement de sémantique :** l'anti-repassage serveur actuel utilise `ReceivedAt` ; pour les événements de lot, il doit utiliser `OccurredAt`. Les tests `AntiPassbackTests` restent valables pour l'endpoint en ligne ; de nouveaux tests couvriront le lot. **À décider :** l'anomalie entre bornes doit-elle seulement informer ou aussi bloquer la carte ?

### 4c. Délai de révocation (carte et jeton de borne)
- **Carte :** une révocation n'atteint une borne hors ligne qu'à sa prochaine synchronisation. Délai borné par `SyncInterval` quand le réseau fonctionne et par `MaxListAge` sinon. Au-delà de `MaxListAge`, mode dégradé à choisir :
  - (i) refuser tout passage ;
  - (ii) n'accepter que les cartes présentes dans la liste et avec une allocation restante ;
  - (iii) tout accepter et marquer en anomalie.
- **Jeton de borne :** une borne volée hors ligne continue de valider localement ; c'est inévitable sans élément sécurisé. À sa reconnexion, ses lots reçoivent `401 revoked_token` (lot 5A). **À décider :** que faire des événements antérieurs à `RevokedAt` encore stockés sur la borne — perdus, ou importables par un administrateur après contrôle ?
- **À décider :** les valeurs de `SyncInterval` et `MaxListAge`, et le mode dégradé.

### 4d. Carte inconnue de la borne (liste pas encore à jour)
- **d1. Refus :** sûr, mais une carte vendue ou rechargée depuis la dernière synchronisation ne passe pas.
- **d2. Acceptation avec contrôle a posteriori** (`UNKNOWN_CARD_ACCEPTED`) : fluide, mais tout UID inventé ou cloné passe.
- **d3. Intermédiaire :** acceptation seulement si le format de l'UID est plausible et dans la limite d'un budget de N cartes inconnues par borne et par période.

### 4e. *(nouveau, conflit avec une règle existante)* Les bornes connaîtraient des soldes
La règle actuelle « *les terminaux ne voient jamais de soldes* » (CLAUDE.md, lot 3C) contredit l'option B si l'on descend des soldes. Options :
- **e1.** descendre une **allocation hors ligne** calculée par le serveur (ex. `min(solde, 3 tarifs)` exprimée en nombre de trajets) et non le solde : la règle est presque respectée et l'exposition par carte reste bornée ;
- **e2.** descendre le solde exact : la règle est assouplie, avec un risque si une borne est volée (données financières de toute l'organisation) ;
- **e3.** liste noire seule (révocations) + acceptation de toute carte connue : l'exposition est maximale.

---

## 5. Ce qui reste valable dans l'existant
- **Idempotence `(TerminalId, EventId)`** (index unique `IX_Validations_TerminalId_EventId`) : clé de déduplication des événements de lot, sans modification.
- **`ValidationPayloadFingerprint`** : inchangé, car le contenu d'un événement de lot reprend exactement `ValidationRequest`.
- **Clé de journal `fare:{terminal}:{eventId}`** (`LedgerIdempotencyKeys.FareDebit`) : un débit de règlement reste unique, même si le lot est rejoué ou passe en concurrence avec l'endpoint en ligne.
- **`FinancialTransactionRunner`** : réutilisé tel quel pour le règlement de chaque événement.
- **Enrôlement et révocation des bornes (lot 5A)** : jetons hachés, expiration, `organization_suspended`, isolation par organisation (une borne ne reçoit que les listes de son organisation et ne règle que ses cartes).
- **`POST /api/validations`** : conservé pour les bornes connectées ou en mode mixte, avec un comportement inchangé.
- **Lot 5B (en pause) :** les nouvelles tables portent `OrganizationId` dès leur création, prêtes pour la RLS.

## 6. Composant borne : `src/Janus.Edge`
- **Forme :** application .NET 10 (`Worker Service`), déployable sur Linux embarqué (x64/ARM64), qui référence `Janus.Domain`.
- **Stockage local :** SQLite (`Microsoft.Data.Sqlite`, mode WAL, `synchronous=FULL`). Tables `Lists` (versionnées et signées), `Entitlements` (allocations restantes), `Events` (file d'envoi : `pending`, `sent`, `acknowledged`), `SyncState` (version, décalage d'horloge, dernier lot). **Un passage accepté est écrit et commité avant que le portillon ne s'ouvre.**
- **Moteur de décision :** `ValidationPolicy` partagée + anti-repassage local + allocation locale.
- **File d'envoi et rejeu :**
  - découpage en lots de taille maximale, `batchId` stable par lot ;
  - backoff exponentiel avec gigue, en respectant `Retry-After` ;
  - un lot n'est retiré de la file qu'à réception d'un résultat pour **chacun** de ses événements ;
  - après un crash, la borne reprend les lots `sent` non acquittés avec le même `batchId`.
- **Synchronisation des listes :** périodique ou déclenchée par `latestListVersion` ; vérification de signature puis remplacement atomique.
- **Lecteur :** `ICardReader` avec un lecteur simulé (CLI ou HTTP local) en v1.
- **Simulateur de coupure réseau :** un `FaultInjectingHttpHandler` piloté par scénario, pour :
  - le réseau coupé ;
  - la latence ;
  - la **perte de la réponse après traitement serveur** (acquittement perdu) ;
  - la coupure au milieu du corps ;
  - les erreurs 5xx/429.

  Il est complété par `toxiproxy` en option pour les tests de bout en bout avec Docker.

## 7. Découpage en lots et tests

### Lots
| Lot | Contenu | Prérequis (décisions) |
|---|---|---|
| **6A** | Serveur : `POST /api/terminals/me/validation-batches`, règlement par événement, résultats par événement, `EdgeAnomalies`, empreinte de décision, limiteur par événement, métriques §1.3 | 4a, 4b |
| **6B** | Serveur : versionnement des listes par organisation, tarifs versionnés (aujourd'hui un seul `Fare:AmountMillimes`), `GET /api/terminals/me/lists` (delta, instantané, ETag), signature ECDSA, `Terminals.LastSyncAt/LastListVersion` | 4c, 4d, 4e |
| **6C** | Borne : projet `Janus.Edge` (SQLite, moteur partagé, file, envoi, synchronisation, lecteur simulé) + `Janus.Edge.Tests` + simulateur de coupure | 6A, 6B |
| **6D** | Bout en bout : scénarios hors ligne avec Docker, panneaux Grafana (fenêtre de risque), `demo_scenario` hors ligne, README | 6C |
| **6E** *(avec le matériel)* | Option A : `CardEntitlementSource` DESFire EV3, SAM, vérification des compteurs et MAC carte côté serveur | matériel disponible |

### Tests (liste initiale)
**Serveur (6A/6B, PostgreSQL réel) :**
- **Rejeu d'un même lot deux fois :** résultats identiques, aucun double débit, invariant `SUM(ledger) == solde`.
- **Même `eventId` avec une décision différente :** `CONFLICT`, sans effet.
- **Même événement par l'endpoint en ligne et par un lot :** un seul débit (`fare:` unique).
- **Lot partiellement invalide :** les événements valides sont enregistrés, les autres reçoivent `INVALID`.
- **Taille maximale :** `413` au-delà de 500 événements ou 256 Kio.
- **Limitation par événement :** `429` + `Retry-After`, puis le rejeu du même `batchId` réussit.
- **Commit ambigu au milieu d'un lot :** réconciliation et reprise sans double débit.
- **Deux bornes hors ligne, même carte à 1 trajet :** les deux sont acceptées localement ; au règlement, une seule passe en `RECORDED`, l'autre en `ANOMALY OFFLINE_OVERDRAFT`, avec l'effet de l'option choisie en §4a.
- **Horloge :** borne en avance de 10 min → `CLOCK_SKEW` ; borne recalée en arrière → anomalie ; événement de plus de 72 h → `STALE_EVENT`.
- **Révocation pendant une coupure :** passage accepté par la borne après `RevokedAt` → `ANOMALY REVOKED_AT_EVENT_TIME`.
- **Borne révoquée qui se reconnecte :** `401 revoked_token`, aucun événement enregistré.
- **Isolation :** une borne de l'organisation B ne reçoit et ne règle aucune carte de l'organisation A.
- **Listes :** le delta appliqué à l'instantané N donne l'instantané N+k ; `304` si à jour ; signature valide, et refus d'une signature altérée par la borne.
- **Trou de séquence** (événements perdus) → `SEQUENCE_GAP`.
- **Métriques :** aucun code de borne, UID ou `eventId` dans les labels.

**Borne (6C, `Janus.Edge.Tests`) :**
- **Coupure au milieu d'un envoi (acquittement perdu) :** rejeu du même `batchId`, résultats `DUPLICATE`, file vidée exactement une fois.
- **Crash entre décision et écriture :** aucun portillon ouvert sans événement durable.
- **Reprise après redémarrage :** les lots `sent` non acquittés sont renvoyés.
- **Anti-repassage local :** dans la fenêtre → refus ; après → acceptation.
- **Allocation locale épuisée :** refus local.
- **Liste trop vieille** (`MaxListAge` dépassé) : mode dégradé choisi en §4c.
- **Signature de liste invalide :** la mise à jour est rejetée et l'ancienne liste conservée.
- **Horloge :** recalage sur `serverTime` et calcul de `clockOffsetMs`.

**Bout en bout (6D) :**
- **Borne hors ligne 1 h** avec trafic simulé, puis reconnexion : tous les événements réglés, anomalies attendues seulement.
- **Deux bornes hors ligne avec la même carte :** exposition mesurée sur le tableau de bord.
- **Révocation pendant une coupure :** délai effectif ≤ `MaxListAge`.

---

## 8. Conséquences
- **Positives :** les bornes fonctionnent sans réseau ; la règle de décision reste partagée et testée une seule fois ; l'idempotence et le journal comptable existants absorbent les rejeux ; l'architecture est prête pour l'option A.
- **Négatives :** acceptation d'un risque de double dépense borné et mesuré ; complexité nouvelle (versionnement des listes, signature, logiciel embarqué) ; un invariant ou une règle existante est assoupli selon les choix §4a et §4e.
- **Documentation à mettre à jour lors de l'implémentation :** README §1.3, §6.1, §7, §8, §9, §16 ; CLAUDE.md, pour la règle sur les soldes vus par les bornes et les contraintes de solde.
