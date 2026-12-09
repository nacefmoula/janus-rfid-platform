# ADR-009 — Porte-monnaie hybride et actions de recharge

- **Statut :** **Remplacé en partie par l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md)** (9 décembre 2026) : pas de porte-monnaie, la carte ne porte que des abonnements. Remplacés : le porte-monnaie (fichier 03), le compte miroir en argent, les actions de recharge et le fichier 05, les étapes 5, 7, 8 et 9 de la règle, la grille tarifaire, les montants du règlement 6A.2 (S3 à S5), le risque n° 13 et le lot 6B (détail : ADR-010 §3.1). Restent valables : authentification et SAM, sceau et compteur, anti-retour, oppositions, contrat de lot et règlement dans l'ordre des compteurs. Historique : accepté par le propriétaire le 7 décembre 2026. Les décisions 4a, 4b, 4c et 4e reprennent le cahier des charges et le dossier technique ; la décision 4d (§3.4) a été validée par le propriétaire le même jour. Mise en œuvre : lot 6.0 (6.0a à 6.0c) livré ; lot 6A.1 (réception des lots, §4.3) livré ; lot 6A.2 (règlement et rapprochement, §4.3) livré.
- **Remplace :** l'[ADR-006](ADR-006-validation-autonome.md) pour le modèle de données de la borne (§1.2 à §1.4), le contenu des listes (§3) et les choix soumis au propriétaire (§4). Le reste de l'ADR-006 (contrat de lot, idempotence, file d'envoi, simulateur de coupure) reste valable, avec les adaptations du §4 ci-dessous.
- **Sources :** cahier des charges SIH-JANUS-CDC v1.0 (§6.1 à §6.4, §9.1 « Décision 1 », §9.3, §10.1, annexe des paramètres) et dossier technique SIH-JANUS-DT (§9.3, §10.1, §11, §15, §17.2, annexe B).
- **Voir aussi :** [ADR-002](ADR-002-ecritures-financieres-transactionnelles.md), [ADR-003](ADR-003-journal-comptable-append-only.md), [ADR-007](ADR-007-isolation-multi-organisation-rls.md).

---

## 1. Contexte

L'ADR-006 a été rédigé le 28 novembre 2026, avant le cahier des charges. Il retenait une **option B** : la borne décide à partir de **listes** téléchargées (révocations, allocations hors ligne par carte), et la valeur reste uniquement sur le serveur. La carte n'était qu'un UID. L'option A (valeur sur la carte) était repoussée à l'arrivée du matériel.

Le cahier des charges tranche autrement (§9.1, **Décision 1, modèle hybride**) :

> Les titres et un porte-monnaie plafonné sont sur la carte ; la plateforme tient un compte miroir qui fait référence pour le remboursement et la comptabilité. […] La carte empêche à elle seule toute double dépense entre deux bus déconnectés, car son solde baisse à chaque débit. […] Il faut une liste d'actions pour appliquer les recharges en ligne et un rapprochement continu entre cartes et comptes.

Ce n'est pas un réglage de l'ADR-006 mais un **changement de modèle** : l'option A devient la cible dès la v1, et l'essentiel des questions 4a à 4e change de nature. D'où un nouvel ADR, conformément à la convention (un ADR n'est jamais réécrit pour changer d'avis).

**Le matériel n'est pas disponible.** Ce n'est pas bloquant : le dossier technique (§9.3) prévoit cinq interfaces (`ICardReader`, `ISecureModule`, `IPassengerSignal`, `IEventJournal`, `IPlatformLink`), chacune avec une implémentation simulée utilisée avant l'arrivée du matériel et dans les tests. La carte DESFire et le SAM sont donc d'abord simulés (§6), puis remplacés par les adaptateurs réels sans toucher à la règle de décision.

## 2. Décision : le modèle hybride

### 2.1 Où se trouve l'argent
| Élément | Porteur | Rôle |
|---|---|---|
| Titres (jusqu'à 4) | Carte, fichier 02 « Contrats » | Droits de voyager, zones et période de validité |
| Porte-monnaie | Carte, fichier 03 « Valeur », plafonné à **50 TND** (F-TIT-06) | Valeur débitée au passage, **jamais négative** (contrainte du fichier valeur DESFire) |
| Derniers passages | Carte, fichier 04 « Événements » (cyclique) | Anti-retour et correspondance, d'un véhicule à l'autre |
| Dernière action appliquée | Carte, fichier 05 | Interdit d'appliquer deux fois une recharge |
| Preuve de transaction | Carte, fichier 06 (Transaction MAC) | Sceau et compteur calculés par la carte, vérifiables par le SAM central |
| **Compte miroir** | Plateforme (`Cards.BalanceMillimes` + `WalletLedgerEntries`) | Copie centrale du contenu de la carte, tenue à jour par les passages remontés ; **référence pour le remboursement et la comptabilité** |

Le compte miroir réutilise ce qui existe : le solde de la table `Cards` et le journal append-only ([ADR-003](ADR-003-journal-comptable-append-only.md)). L'invariant `SUM(ledger) == solde` reste vrai ; il décrit désormais **le contenu de la carte tel que la plateforme le connaît**.

### 2.2 Un passage est un fait accompli
Le principe déjà posé par l'ADR-006 §1.2 devient central : la borne décide, débite la carte, écrit le passage, journalise, **puis** allume le signal. La plateforme ne refuse jamais un passage remonté. Elle l'enregistre, met à jour le compte miroir, contrôle la preuve de la carte et signale toute incohérence (§5).

Conséquence : le verrou de carte et `FinancialTransactionRunner` ([ADR-002](ADR-002-ecritures-financieres-transactionnelles.md)) servent toujours, mais pour **régler** un passage, plus pour **le décider**.

### 2.3 La règle de décision prend la carte en entrée
`Janus.Domain` reste l'unique implémentation de la règle, partagée par la borne et la plateforme ([ADR-001](ADR-001-monolithe-modulaire-et-domaine-pur.md)). Son entrée change :

- **Avant :** statut et solde lus en base, tarif unique de 1 500 millimes, anti-repassage sur l'horloge serveur et la même borne.
- **Après :** une **image de la carte** (environnement, contrats, porte-monnaie, derniers événements, numéro de la dernière action), le **contexte du passage** (heure, ligne, type de ligne, zone de montée), les **listes signées** (opposition, actions en attente) et la **grille tarifaire** versionnée.

Ordre de décision, repris du dossier technique (§11.1, tableau 20), arrêté à la première condition remplie :

| Ordre | Condition | Résultat |
|---|---|---|
| 1 | Authentification de la carte impossible | Refus, carte non reconnue |
| 2 | Carte ou équipement en liste d'opposition | Refus, carte en opposition |
| 2 bis | Compteur de transactions de la carte inférieur au dernier compteur connu de la borne (ajout du lot 6.0c, décision du propriétaire du 8 décembre 2026) | Refus, sans écriture ; anomalie `CARD_COUNTER_REWIND` |
| 3 | Carte ou profil expiré | Refus, carte expirée |
| 4 | Passage déjà accepté dans la fenêtre anti-retour (60 s) | Refus, passage déjà validé |
| 5 | Action de recharge en attente pour cette carte | Application de l'action, puis suite |
| 6 | Titre valable pour la zone de montée | Acceptation sans débit |
| 7 | Correspondance dans la fenêtre (60 min, F-TAR-05) | Acceptation sans débit |
| 8 | Porte-monnaie suffisant pour le tarif calculé | Acceptation, débit du tarif |
| 9 | Sinon | Refus, solde insuffisant |

Le tarif est calculé à partir de la **zone de montée, du type de ligne et du profil** (F-TAR-02, Décision 4 du cahier des charges). La zone vient du GPS, sinon du pupitre conducteur ; si aucune zone n'est connue, la borne applique la zone de départ de la ligne et marque le passage (DT §11.4). Le plafond journalier (F-TAR-06, priorité C) est hors périmètre de la v1. L'ordre « titre d'abord, porte-monnaie ensuite » reste une décision ouverte de l'opérateur (DT §17.2) ; c'est la valeur proposée.

### 2.4 Les actions de recharge
Une recharge ou un titre acheté en ligne (F-VEN-02, F-VAL-07) ne peut pas être écrit immédiatement sur une carte qui est dans la poche du voyageur. Il devient une **action** :

1. **Création.** Le paiement confirmé crée une action numérotée pour la carte (numéro strictement croissant **par carte**), idempotente par `operationId` comme le crédit actuel (F-VEN-04). La création est refusée si `solde miroir + actions en attente + montant` dépasse le plafond de 50 TND.
2. **Diffusion.** Les actions en attente partent dans le paquet descendant signé (§4.2).
3. **Application.** Le premier véhicule qui voit la carte applique les actions en attente dans l'ordre (étape 5 de la règle) : crédit du fichier 03 et inscription du numéro dans le fichier 05, **dans la même transaction carte que le passage** (validation groupée DESFire : si la carte quitte le champ, rien n'est appliqué). Une action dont le numéro est inférieur ou égal à celui du fichier 05 est ignorée : **une action ne peut jamais être appliquée deux fois** (invariant 4 du DT §15.1).
4. **Accusé.** Le passage remonté porte le numéro de la dernière action appliquée. La plateforme marque l'action appliquée et écrit alors le crédit au journal. Le compte miroir ne bouge donc **qu'une fois la valeur réellement inscrite sur la carte**. *Modification du 8 décembre 2026 (lot 6A.2, décision S5) :* le crédit est écrit **une fois par écriture carte**, type `ACTION_CREDIT`, clé `edge-credit:{cardId}:{compteur}`, pour le montant garanti par le sceau (solde après − solde avant + débit), et non plus une fois par action (`action:{cardId}:{actionNumber}`) : la carte ne garantit que le total d'une écriture. Au lot 6B, chaque action sera marquée « appliquée au compteur n » et la somme des actions sera contrôlée contre ce crédit.
5. **Expiration.** Une action non appliquée après 90 jours (annexe B) sort des paquets et passe en traitement manuel : remboursement (F-TIT-08) ou réémission.

**Affichage pour le voyageur :** l'application montre le solde de la carte connu de la plateforme et, à part, les recharges « en attente d'inscription ». C'est le parcours 4.1.2 du cahier des charges (« visible sur son compte, inscrite sur la carte au prochain passage, puis confirmée »).

**Point à confirmer :** appliquer une action exige la clé de crédit K3 dans le SAM du véhicule, alors que le dossier technique (§10.1) dit qu'« un valideur peut débiter mais pas créditer ». Il faut soit nuancer cette règle (le véhicule crédite **uniquement** le montant d'une action signée par la plateforme, la clé restant non extractible dans le SAM), soit réserver une clé de crédit distincte aux actions. À trancher avant la personnalisation des vraies cartes ; sans effet sur la simulation.

## 3. Réponses aux décisions 4a à 4e de l'ADR-006

### 3.1 — 4a. Dépassement hors ligne : **le cas disparaît**
Le solde baisse **sur la carte** à chaque passage. Deux bus déconnectés lisent la même carte l'un après l'autre : le second voit le solde déjà débité. La double dépense de l'ADR-006 §1.3 n'existe plus.

- Les options a1 (dette), a2 (quarantaine) et a3 (créance séparée) sont **abandonnées**. Les contraintes `CK_Cards_BalanceMillimes_NonNegative` et `CK_WalletLedgerEntries_BalanceAfterNonNegative` sont **conservées** (invariant 1 du DT §15.1 : aucun solde négatif, ni sur une carte, ni sur un compte miroir).
- **Il reste un écart possible entre la carte et le compte miroir** (passage perdu avant remontée, recharge au guichet hors ligne, défaut logiciel). Il est traité par le **rapprochement après chaque lot** (DT §11.3) :
  - les passages d'une carte sont rapprochés **dans l'ordre du compteur de transactions de la carte**, pas dans l'ordre d'arrivée des lots (deux bus peuvent remonter dans le désordre) ;
  - chaque passage porte le solde de la carte avant et après ; si le solde avant ne correspond pas au compte miroir et que le compteur n'a pas de trou, la plateforme écrit une **écriture d'ajustement tracée** (`RECONCILIATION_ADJUSTMENT`) qui aligne le miroir sur la carte, et lève une alerte ;
  - s'il y a un trou dans le compteur, l'ajustement attend le passage manquant ; au-delà d'un délai (proposé : 7 jours, l'autonomie exigée par F-VAL-06), il est fait avec une anomalie `CARD_COUNTER_GAP` ;
  - un passage dont le sceau (Transaction MAC) est invalide n'entre **pas** en comptabilité : anomalie `CARD_MAC_INVALID` et alerte.

### 3.2 — 4b. Horloge et anti-retour
- **Source de l'heure :** GPS du calculateur, recalée sur `serverTime` à chaque synchronisation (DT §11.4).
- **Écart d'horloge toléré : 2 minutes** (annexe B), entre l'horloge d'un véhicule et celle de la plateforme. C'est un seuil de **contrôle a posteriori**, appliqué par la plateforme ; la borne ne l'utilise pas pour décider. Un passage daté de plus de 2 minutes dans le futur par rapport à sa réception, ou envoyé par une borne dont le décalage mesuré à la synchronisation (`clockOffsetMs`) dépasse 2 minutes, reçoit l'anomalie `CLOCK_SKEW` : il est **marqué et son heure corrigée** (DT §11.3), et **son débit est conservé**, puisque la carte a déjà été débitée.
- Un passage plus vieux que l'autonomie exigée (7 jours, F-VAL-06) est enregistré avec l'anomalie `STALE_EVENT` (le seuil de 72 h de l'ADR-006 est abandonné).
- **Anti-retour : 60 secondes** (annexe B ; le code actuel utilise 30 s). Il se lit dans le **dernier passage inscrit sur la carte** (fichier 04), donc il fonctionne **d'une borne à l'autre**, sans réseau. La fenêtre vaut dans les deux sens : un passage inscrit jusqu'à 60 s **après** l'heure du véhicule (écrit par un véhicule en avance) bloque aussi. La règle actuelle « même borne seulement » disparaît : la correspondance, qui la justifiait, est désormais traitée explicitement (étape 7, gratuite pendant 60 minutes). L'anomalie serveur `CROSS_TERMINAL_PASSBACK` de l'ADR-006 devient inutile.
- **Deux chiffres, deux rôles :** 60 s est la **fenêtre anti-retour**, appliquée par la borne ; 2 min est la **tolérance d'horloge**, contrôlée par la plateforme (`CLOCK_SKEW`). Ils ne se contredisent pas, mais leur écart crée une limite connue, vérifiée par le cas K09 du kit de conformité (lot 6.0c) :
  - écart de moins de 60 s entre deux véhicules : l'anti-retour tient d'un véhicule à l'autre ;
  - écart de 60 s à 2 min par rapport à la plateforme (donc jusqu'à 4 min entre deux véhicules décalés en sens contraires) : l'anti-retour d'un véhicule à l'autre n'est plus garanti et aucune anomalie n'est levée. Une seconde validation sur un autre véhicule peut être débitée, ou un passage refusé à tort ; la correspondance de 60 min peut être raccourcie ou allongée d'autant ;
  - au-delà de 2 min, la plateforme marque le passage `CLOCK_SKEW`.

  L'effet financier se limite à un tarif en bord de fenêtre (débit ou gratuité), jamais à une double dépense de la même valeur, puisque le solde est sur la carte. *Correction du 8 décembre 2026 : la version précédente annonçait « sans effet financier », ce qui oubliait la correspondance raccourcie.*

### 3.3 — 4c. Délais de synchronisation et mode dégradé
- **Synchronisation : toutes les 60 secondes** si le réseau le permet (annexe B). C'est le délai de propagation d'une opposition quand le réseau fonctionne.
- **Âge maximal des listes : 24 heures** (annexe B). Au-delà, la borne passe en **mode dégradé**.
- **Mode dégradé proposé** (DT §17.2 : « refus des cartes inconnues, acceptation des titres valides », décision de l'opérateur) : la borne continue d'appliquer la règle complète, car la valeur est sur la carte et la double dépense reste impossible. Une carte qui ne s'authentifie pas est refusée, comme toujours. Les passages acceptés sont marqués `LISTS_STALE`, et le pupitre conducteur affiche l'alarme. Refuser tout passage est exclu : F-VAL-06 exige 7 jours de fonctionnement sans réseau.
- **Passage accepté malgré une opposition récente** (liste du véhicule antérieure à l'opposition) : anomalie `OPPOSED_AT_EVENT_TIME`, qui sert à **mesurer la fenêtre de risque** (DT §11.3). C'est le seul risque financier résiduel du hors ligne : au plus le solde de la carte (≤ 50 TND) et ses titres, pendant au plus 24 h.
- **Équipement volé ou révoqué :** le cahier des charges ajoute les **équipements** à la liste d'opposition et prévoit un certificat propre à chaque calculateur (TLS mutuel, §10.1). Les passages d'une borne révoquée restent vérifiables par leur sceau carte ; un administrateur peut importer ceux dont le sceau est valide, après contrôle. Le jeton opaque actuel (lot 5A) reste en place jusqu'au TLS mutuel.

### 3.4 — 4d. Carte inconnue : **acceptation après authentification (validée par le propriétaire)**
Avec le modèle hybride, la borne ne télécharge plus de liste blanche : elle ne « connaît » aucune carte à l'avance. La question devient : **que fait-on d'une carte qui s'authentifie mais que la plateforme ne connaît pas encore** (vendue ou personnalisée depuis la dernière synchronisation) ?

**Décision :** si l'authentification AES réussit, la carte a été personnalisée avec des clés dérivées de la clé maître JANUS, donc elle est **authentique**. La borne l'accepte selon la règle normale, sauf si elle figure en liste d'opposition. La plateforme la contrôle **a posteriori** : si la carte est absente de sa base au moment du règlement, anomalie `UNKNOWN_CARD_ACCEPTED`, alerte, et mise en opposition **proposée** à l'administrateur.

| Option | Effet | Risque |
|---|---|---|
| **d-auth (retenue)** | Authentification réussie ⇒ acceptée, contrôle a posteriori | Ne protège plus si la clé maître fuit ; la clé reste dans le SAM (DT §10.2), et une carte de test est refusée en production |
| d1. Liste blanche | Refus de toute carte absente de la liste téléchargée | Carte neuve refusée jusqu'à la synchronisation ; liste de ~1 million de cartes à diffuser ; contredit l'esprit du modèle hybride |
| d3. Budget de cartes inconnues | Acceptation dans la limite de N cartes inconnues par véhicule et par jour | Complexité sans gain réel une fois l'authentification AES en place |

**Validé par le propriétaire le 7 décembre 2026 :** l'option d-auth, avec une mise en opposition **proposée** à l'administrateur (validation humaine) plutôt qu'automatique.

### 3.5 — 4e. Les bornes ne reçoivent jamais de soldes du serveur
La borne **lit le solde sur la carte** ; elle ne télécharge jamais de solde. La liste `entitlements` et les options e1, e2 et e3 de l'ADR-006 sont abandonnées.

La règle « les bornes ne voient jamais de soldes » ([REGLES_METIER §1](../REGLES_METIER.md)) devient : **« les bornes ne reçoivent jamais de soldes du serveur »**. Le valideur affiche le solde de la carte présentée, sur demande (F-VAL-04) ; c'est le voyageur qui le lui montre. Une borne volée ne livre aucune donnée financière de l'organisation. Les actions de recharge descendues portent un **montant à créditer**, pas un solde : c'est conforme à la règle.

## 4. Contrats borne ↔ plateforme (adaptation de l'ADR-006 §2 et §3)

### 4.1 Montée : `POST /api/terminals/me/validation-batches`
Inchangé : `batchId` idempotent, `(TerminalId, EventId)` unique, `ValidationPayloadFingerprint` sur `(eventId, cardUid, occurredAt, eventType)`, seconde empreinte de décision, au plus 500 événements et 256 Kio, limiteur par événement, résultats `RECORDED`, `DUPLICATE`, `CONFLICT`, `ANOMALY`, `INVALID`.

Les champs « réservés option A » de l'ADR-006 deviennent **obligatoires**, et d'autres s'ajoutent. Tous restent **hors** de `ValidationPayloadFingerprint` et sont couverts par l'empreinte de décision :

| Champ | Contenu |
|---|---|
| `decisionSource` | Toujours `CARD` |
| `sequence` | Compteur monotone du calculateur (le DT identifie un passage par calculateur et numéro de séquence) |
| `cardTransactionCounter`, `cardTransactionMac`, `keyVersion` | Preuve de la carte (fichier 06) |
| `usage` | `CONTRACT` (titre), `TRANSFER` (correspondance), `WALLET` (porte-monnaie) ou `NONE` (refus) |
| `contractIndex` | Titre utilisé, le cas échéant |
| `fareMillimes`, `fareGridVersion` | Tarif calculé et grille appliquée |
| `walletBeforeMillimes`, `walletAfterMillimes` | Solde de la carte avant et après, crédits d'actions compris |
| `appliedActionNumber` | Numéro inscrit dans le fichier 05 après ce passage |
| `lineId`, `zoneId`, `zoneSource` | Ligne et zone de montée ; `zoneSource` = `GPS`, `DRIVER` ou `LINE_DEFAULT` |
| `listVersion` | Version du paquet descendant appliqué au moment du passage |

### 4.2 Descente : `GET /api/terminals/me/lists?since={version}`
Versionnement, delta ou instantané, `ETag` et signature ECDSA P-256 inchangés. Le contenu devient (cahier des charges §10.1) :

- `oppositions` : cartes **et équipements** en opposition ;
- `actions` : actions de recharge et titres en attente, par carte, avec leur numéro et leur montant ou produit ;
- `fareGrids`, `zones`, `stops`, `lines` : référentiel tarifaire versionné, avec date d'effet et sans modification rétroactive (F-TAR-04) ;
- `config` : anti-retour, fenêtre de correspondance, âge maximal des listes, écart d'horloge toléré, version logicielle minimale ;
- `issuedAt`, `expiresAt`.

La liste `entitlements` disparaît (§3.5). Les mises à jour logicielles signées sont hors périmètre de ce lot.

### 4.3 Mise en œuvre du lot 6A (décisions D1 à D7, validées par le propriétaire le 8 décembre 2026)

Le lot 6A est livré en deux PR : **6A.1** (réception, stockage, anomalies de réception) puis **6A.2** (règlement sur le compte miroir et rapprochement).

- **D1 — Stockage.** Chaque événement d'un lot écrit une ligne `Validations` : il partage donc l'index `(TerminalId, EventId)` et la clé `fare:{terminal}:{eventId}` avec l'endpoint en ligne, et un même `eventId` ne peut pas être reçu des deux côtés (`CONFLICT` `event_id_used_online`). Les détails propres à la borne vont dans des tables *append-only* : `EdgePassages` (un passage par validation), `EdgeAnomalies`, `EdgeBatches` (résultats d'un lot, pour le rejeu) et, au 6A.2, `EdgeSettlements`. Aucune nouvelle colonne modifiable par `janus_runtime` ; toutes ces tables portent `OrganizationId`.
- **D2 — Pas de seconde décision.** La plateforme ne rejoue pas la règle à 9 étapes : la décision de la borne, scellée par la carte, est un fait accompli (§2.2). Elle contrôle la forme, la preuve et la cohérence, et signale les écarts en anomalies.
- **D3 — SAM central.** La cryptographie de carte (CMAC, diversification, Transaction MAC) est partagée dans le projet `Janus.CardSecurity`, utilisé par la borne simulée et par la plateforme derrière `ICentralSecureModule`. Les clés de test publiques ne sont acceptées qu'en `Development` (`CardSecurity__Mode=Simulation`) : l'API refuse de démarrer avec elles ailleurs, et sans SAM l'endpoint répond `503 card_security_unavailable`. Le MAC est recalculé avec le **code de la borne authentifiée** comme identifiant d'équipement : un passage remonté par une autre borne échoue (`CARD_MAC_INVALID`).
- **D4 — Contrat.** Seuls les événements finaux, confirmés ou abandonnés sont acceptés ; un événement `IN_PROGRESS` est `INVALID` (`event_in_progress`). Chaque résultat porte une liste `anomalies[]`. Un lot rejoué (même `batchId`, même contenu) renvoie les résultats stockés avec `replayed: true` ; un `batchId` réutilisé avec un autre contenu renvoie `409 batch_conflict`. Un `eventId` déjà reçu avec la même décision est `DUPLICATE` ; avec une autre charge ou une autre décision, `CONFLICT` (`payload_mismatch`, `decision_mismatch`). L'empreinte de décision `EdgeDecisionFingerprint` (JSON canonique, SHA-256) est contractuelle et figée par test.
- **D5 — Règlement (6A.2).** Les passages d'une carte se règlent dans l'ordre de son compteur, à partir de 0. Un compteur manquant attend 7 jours, puis produit `CARD_COUNTER_GAP` et une écriture `RECONCILIATION_ADJUSTMENT` (tâche périodique). Deux écritures confirmées au même compteur produisent `CARD_COUNTER_REWIND`, et la seconde n'est pas comptabilisée. Le solde miroir n'est jamais négatif. **Précision du propriétaire :** un passage refusé mais sur lequel une action a été appliquée (cas K12) fait avancer le compteur ; il se règle donc dans la suite des compteurs, avec son crédit et sans débit, sinon la plateforme verrait un faux trou.
- **D6 — Anomalies de réception (6A.1).** `CARD_MAC_INVALID`, `CARD_COUNTER_REWIND` (signalé par la borne), `CLOCK_SKEW`, `STALE_EVENT`, `UNKNOWN_CARD_ACCEPTED`, `TERMINAL_SEQUENCE_GAP` et les marqueurs de la borne (`LISTS_STALE`, `ZONE_DEFAULTED`, `FARE_NOT_FOUND`). `CARD_COUNTER_GAP`, la détection de `CARD_COUNTER_REWIND` entre bornes et `MIRROR_MISMATCH` viennent au 6A.2 ; `OPPOSED_AT_EVENT_TIME` au 6B, avec les listes d'opposition.
- **D7 — Limites.** Au plus 500 événements et 256 Kio par lot (`413`) ; limiteur par borne qui consomme un jeton par événement, 200 par seconde avec une rafale de 5 000 (`429` et `Retry-After`).

**Mise en œuvre du 6A.2 (décisions S1 à S10, validées par le propriétaire le 8 décembre 2026).** Le calcul est une fonction pure de `Janus.Domain` (`EdgeSettlementPlanner`) ; l'API charge l'état sous le verrou de la carte et écrit le plan.

- **S1 — Moment.** Règlement à la fin de chaque lot, une transaction par carte touchée ; un échec ne fait pas échouer le lot, une tâche périodique rattrape. La réponse à la borne ne change pas.
- **S2 — Périmètre.** Seules les écritures confirmées, au sceau valide, d'une carte connue entrent dans la suite des compteurs.
- **S3 — Montants.** Débit déclaré par la borne ; crédit = solde après − solde avant + débit (soldes scellés). Ordre : ajustement, crédit, débit. Une ventilation incohérente (crédit négatif, ou crédit sans action appliquée) n'écrit que le montant net, avec `MIRROR_MISMATCH`.
- **S4 — Types de journal.** `RECONCILIATION_ADJUSTMENT` et, avancé du lot 6B pour le cas K12, `ACTION_CREDIT`.
- **S5 — Clés.** Une clé par écriture carte : `edge-credit:{cardId}:{compteur}`, `edge-adjust:{cardId}:{compteur}`, `edge-gap:{cardId}:{de}-{à}`, `edge-late:{cardId}:{compteur}` (et `fare:{borne}:{eventId}` pour le débit, D1). Formats figés par test.
- **S6 — Table `EdgeSettlements`.** *Append-only* : `POSTED`, `REWIND_NOT_POSTED`, `GAP_CLOSED` (avec sa plage), `LATE_AFTER_GAP`.
- **S7 — Trou.** 7 jours comptés depuis la réception du premier passage arrivé au-delà du trou ; tâche périodique toutes les 60 minutes par défaut.
- **S8 — Passage en retard.** Un passage dont le trou a déjà été comblé est écrit avec son débit (ou son crédit) et un ajustement inverse : la recette reste rattachée au vrai passage, le miroir ne bouge pas.
- **S9 — Compteur en double.** Le premier passage réglé est retenu ; le second donne `CARD_COUNTER_REWIND` et n'est pas comptabilisé.
- **S10 — Consultation.** `GET /api/edge-anomalies`, administrateur uniquement, pagination par `afterId`.

**Risque accepté jusqu'au lot 6B (condition du propriétaire).** Le crédit en ligne écrit encore directement le miroir. Si la carte passe ensuite sur une borne, l'ajustement retire ce crédit du miroir. Il porte alors le motif explicite `ONLINE_CREDIT_NOT_ON_CARD` (et pas seulement `MIRROR_MISMATCH`), dans le journal, dans `EdgeSettlements` et dans le détail de l'anomalie. Les données de démonstration n'utilisent jamais la même carte en ligne et sur les bornes, et le README liste ce risque (§16).

Hors périmètre du lot 6A : l'interface Angular (le 6A.2 n'ajoute qu'un `GET /api/edge-anomalies` réservé à l'administrateur) et l'endpoint en ligne, inchangé.

## 5. Anomalies détectées par la plateforme

Table `EdgeAnomalies` (avec `OrganizationId` dès sa création, prête pour la RLS de l'ADR-007) et compteur Prometheus `janus_edge_anomalies_total{type}` (aucun UID, code de borne ni `eventId` en label).

| Type | Détection | Traitement |
|---|---|---|
| `CARD_COUNTER_GAP` | Trou dans le compteur de transactions de la carte | Signalement ; enquête si répété ; ajustement différé (§3.1) |
| `CARD_COUNTER_REWIND` | Compteur inférieur au dernier connu. La borne le voit pour les cartes qu'elle a déjà vues et refuse le passage (étape 2 bis) ; la plateforme le voit pour toutes les bornes : deux écritures confirmées aboutissent au même compteur | Suspicion de clone ; **opposition proposée** |
| `CARD_MAC_INVALID` | Sceau de transaction refusé par le SAM central | Passage exclu de la comptabilité ; alerte |
| `MIRROR_MISMATCH` | Solde carte avant passage différent du compte miroir | Écriture `RECONCILIATION_ADJUSTMENT` tracée ; alerte |
| `CLOCK_SKEW` | Écart d'horloge au-delà de 2 minutes | Passage marqué, heure corrigée, débit conservé |
| `STALE_EVENT` | Passage plus vieux que 7 jours | Enregistré et marqué |
| `OPPOSED_AT_EVENT_TIME` | Passage accepté avec une liste antérieure à l'opposition | Mesure de la fenêtre de risque |
| `UNKNOWN_CARD_ACCEPTED` | Carte authentifiée absente de la base | Alerte ; opposition proposée (§3.4) |
| `LISTS_STALE` | Passage décidé en mode dégradé | Mesure ; alarme du véhicule |
| `TERMINAL_SEQUENCE_GAP` | Trou dans la séquence du calculateur | Signalement (passages possiblement perdus) |
| `ZONE_DEFAULTED` | Zone de montée par défaut de la ligne | Mesure ; contrôle du référentiel GPS |
| `FARE_NOT_FOUND` | La borne n'a trouvé aucun tarif dans sa grille et a refusé le passage (marqueur de la borne) | Mesure ; contrôle du référentiel tarifaire |

## 6. Simulation avant le matériel

Le matériel n'est pas réceptionné ; la v1 tourne sur des adaptateurs simulés, derrière les interfaces du DT §9.3 :

- **Carte DESFire virtuelle :** une application JANUS avec ses 6 fichiers, un fichier valeur plafonné à 50 TND, la validation groupée (tout ou rien), un compteur de transactions et un Transaction MAC.
- **SAM logiciel** (`ISecureModule`) : diversification des clés par carte à partir de clés de test, calcul et vérification des sceaux. Les clés de test sont distinctes des futures clés de production.
- **Cas d'erreur volontaires :** carte clonée, compteur qui recule, carte retirée pendant l'écriture, SAM absent, horloge décalée, liste périmée, action de recharge en attente. C'est le **kit de conformité** du DT §15.2, exécuté d'abord en simulation, puis rejoué tel quel contre le lecteur et le SAM réels.

## 7. Impact sur le code existant (à réaliser dans les lots suivants)

| Zone | Changement |
|---|---|
| `Janus.Domain` | Nouvelle règle à 9 étapes sur une image de carte ; grille tarifaire par zone, type de ligne et profil ; correspondance de 60 min ; anti-retour de 60 s lu sur la carte. L'actuel `ValidationPolicy.Decide` reste pour l'endpoint en ligne tant qu'il existe. |
| Base de données | `Cards.BalanceMillimes` devient le compte miroir (contraintes `>= 0` conservées) ; nouvelles tables `RechargeActions`, `EdgeAnomalies`, dernier compteur connu par carte, référentiel tarifaire versionné ; nouveaux types de journal `ACTION_CREDIT` et `RECONCILIATION_ADJUSTMENT` (migration de `CK_WalletLedgerEntries_EntryType`). Toutes les nouvelles tables portent `OrganizationId` et des clés étrangères composites. |
| Crédit en ligne | `POST /api/cards/{uid}/credits` crée une **action** au lieu de créditer directement le solde. |
| `POST /api/validations` | Incompatible avec une valeur portée par la carte : conservé pour le simulateur actuel jusqu'à l'arrivée de `Janus.Edge`, puis retiré (ADR dédié le moment venu). |
| Inchangé | Idempotence `(TerminalId, EventId)`, `ValidationPayloadFingerprint`, clé `fare:{terminal}:{eventId}`, `FinancialTransactionRunner`, enrôlement et révocation des bornes (lot 5A). |

## 8. Découpage en lots (remplace le tableau de l'ADR-006 §7)

| Ordre | Lot | Contenu |
|---|---|---|
| 1 | **Carte et SAM simulés** | Ports matériels, carte DESFire virtuelle, SAM logiciel, nouvelle règle de `Janus.Domain`, kit de conformité en simulation |
| 2 | **6A** (adapté) | Endpoint de lots, compte miroir, rapprochement après chaque lot, `EdgeAnomalies` (6A.1 : réception ; 6A.2 : règlement, §4.3) |
| 2 | **6B** (adapté) | Paquets signés : oppositions, actions de recharge, grilles tarifaires et référentiel ; crédit en ligne transformé en action |
| 3 | **6C** | `Janus.Edge` : service .NET sous Linux, journal SQLite écrit avant le signal, file d'envoi, synchronisation, reprise après coupure. Prérequis : TLS sur la passerelle |
| 4 | **6D** | Bout en bout : coupure de service (`kill -9`) et de réseau (`toxiproxy`), aucun passage perdu, aucun millime d'écart (porte 3) |
| Matériel | **6E** | Adaptateurs réels (ACR1552U en PC/SC, puis µFR selon la réponse du fabricant, SAM AV3) et même kit de conformité |

## 9. Alternatives écartées

- **Garder l'option B de l'ADR-006** (valeur sur le serveur, allocations hors ligne) : contredit la Décision 1 du cahier des charges et laisse une double dépense entre bus déconnectés.
- **Valeur sur la carte seule** (option A du cahier des charges) : carte perdue, valeur perdue ; recharge en ligne difficile ; fraude détectée tard.
- **Compte central seul** (option B du cahier des charges) : réseau exigé à chaque passage, contraire à F-VAL-01 et F-VAL-06.
- **Créditer le compte miroir dès le paiement** : le miroir ne décrirait plus la carte, et le rapprochement produirait un faux écart à chaque recharge en attente.

## 10. Conséquences

- **Positives :** plus de double dépense hors ligne ; plus de dette ni de créance à gérer ; les contraintes de solde positif sont conservées ; anti-retour et correspondance fonctionnent d'un véhicule à l'autre sans réseau ; la règle « pas de solde envoyé aux bornes » est respectée à la lettre ; le kit de conformité est démontrable avant le matériel.
- **Négatives :** la règle de décision et le tarif sont réécrits (zones, profils, correspondance) ; la recharge en ligne n'est plus instantanée sur la carte ; le rapprochement par compteur de carte est une nouvelle mécanique à tester ; la sécurité repose désormais sur les clés AES et le SAM.
- **Décisions encore ouvertes :**
  - clé de crédit dans le SAM du véhicule (§2.4) ;
  - valeurs opérateur (plafond de 50 TND, ordre titre puis porte-monnaie, mode dégradé), proposées par le DT §17.2 ;
  - documentation complète de la DESFire EV3, diffusée par NXP sous accord de confidentialité : à demander au fournisseur pendant l'attente du matériel.
- **Documentation à mettre à jour lors de l'implémentation :** README (contrats de validation et de crédit), [REGLES_METIER](../REGLES_METIER.md) §1 (soldes et bornes), §3 (anti-repassage de 60 s, toutes bornes) et §8, [ARCHITECTURE](../ARCHITECTURE.md) (flux de validation).
