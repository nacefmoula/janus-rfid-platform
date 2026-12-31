# Janus : règles métier et décisions fonctionnelles

> **État :** refonte complète, décembre 2026.
> **Public :** porteurs du produit, exploitants, jury, développeurs. Le texte explique **ce que fait le système, pour qui, et pourquoi** ; l'implémentation est dans [ARCHITECTURE.md](ARCHITECTURE.md) et les ADR.
> **Unité monétaire :** le **millime** (1 TND = 1 000 millimes). Tous les montants sont des entiers.

---

## 1. Acteurs

| Acteur | Ce qu'il fait | Ce qu'il ne peut jamais faire |
|---|---|---|
| **Voyageur** | S'abonner en ligne ou au guichet ; montrer son titre ; voir sa carte, ses trajets, les lignes et ses rappels ; déclarer sa perte | Voir le dossier ou la carte d'un autre, délivrer son titre sans paiement |
| **Contrôleur** | Contrôler une carte ou un titre, dresser un constat, signaler une panne, lire les messages | Lire un nom complet, écrire sur une carte |
| **Agent de guichet** | Vendre un titre ou une carte, étudier les demandes en ligne, renouveler, remplacer, tenir sa caisse | Voir le montant attendu avant d'avoir compté, corriger une caisse fermée |
| **Comptable** | Valider les caisses, rapprocher la banque, fermer un mois, contrôler la preuve des ventes | Vendre, modifier une vente ou une écriture |
| **Responsable** | Suivre l'activité ; gérer cartes, clients, lignes, tarifs, équipements, comptes et messages ; lire la comptabilité | Changer la comptabilité, effacer une trace |
| **Plateforme** | Créer, suspendre et réactiver une société ; créer son premier responsable | Voir une carte, un nom ou un montant d'une société |
| **Borne** | Décider hors réseau, envoyer ses passages, lire ses listes signées | Voir un montant, un nom, ou une carte d'une autre société |
| **Guichet** | Signer et envoyer ses ventes, lire le catalogue du jour | Fabriquer une vente sans sa clé |
| **Prometheus** | Lire les métriques | Rien d'autre |

*Pourquoi une borne ne voit-elle jamais un montant ?* C'est un équipement exposé dans la rue. Volée ou piratée, elle ne doit rien apprendre à personne.

*Pourquoi séparer guichet et comptabilité ?* Celui qui encaisse n'est pas celui qui valide la caisse.

## 2. La carte

- Identifiée par son **UID** (au plus 64 caractères), normalisé en majuscules sans espaces de bord ; `04a1b2…` et `04A1B2…` désignent la même carte.
- **Appartient à une organisation, définitivement** : elle ne change jamais d'organisation (règle de domaine et trigger de base de données). *Raison :* un transfert effacerait la responsabilité comptable et l'historique de l'organisation émettrice.
- **Deux statuts :** `Active` (utilisable) et `Revoked` (opposition). La révocation est **réversible** par le responsable (réactivation), contrairement à celle d'un équipement, sauf si la carte est déclarée perdue ou volée (§8.12). Les écrans disent « En service » et « Bloquée », et la fiche de la carte distingue « Perdue » et « Volée ».
- **Un solde historique figé** en millimes (lot 7.3b) : il ne change plus, reste égal à la somme des écritures du journal comptable (§4) et vaut 0 pour toute nouvelle carte. *Raison :* le porte-monnaie est retiré (ADR-010 §10.4) ; on garde la preuve de ce qui a été payé, sans pouvoir la modifier.
- **Création :** uniquement par une vente `CARD_ISSUE` reçue d'un guichet (§8.10), dans l'organisation du guichet. `PUT /api/cards/{uid}` ne change que le statut et le libellé d'une carte existante (`404 card_not_found` sinon ; tout champ de solde est refusé par `400 wallet_removed`).

## 3. Valider un passage

> **Retiré au lot 7.3b** (ADR-010 §10.4) : la validation en ligne `POST /api/validations` et le tarif unique n'existent plus (`404`). La borne décide hors ligne à partir des abonnements inscrits sur la carte (§8.6), avec un anti-retour de 60 s, puis envoie ses passages par lots. Cette section reste comme historique de conception ; les passages déjà enregistrés restent lisibles dans `Validations`.

### 3.1 Ce que fait une borne

La borne envoie un événement : un identifiant **généré par elle** (`eventId`), l'UID, l'heure déclarée et le type `TRANSPORT_VALIDATION`. Le serveur répond par une décision. **Sa propre identité n'est jamais dans le message :** elle est déduite du jeton authentifié. *Raison :* une borne ne doit pas pouvoir se faire passer pour une autre.

### 3.2 La décision, dans cet ordre

Dès qu'une condition est vraie, l'évaluation s'arrête :

| # | Condition | Décision | Raison | Débit |
|---|---|---|---|---|
| 1 | UID inconnu **de l'organisation de la borne** | Refus | `UNKNOWN_CARD` | 0 |
| 2 | Carte révoquée | Refus | `CARD_REVOKED` | 0 |
| 3 | Même carte déjà **acceptée** sur **cette borne** dans la fenêtre anti-passback | Refus | `PASSBACK_VIOLATION` | 0 |
| 4 | Solde inférieur au tarif | Refus | `INSUFFICIENT_FUNDS` | 0 |
| 5 | Sinon | **Accepté** | `ACTIVE_CARD` | tarif |

*Pourquoi cet ordre ?* Du plus définitif au plus conjoncturel : une carte inexistante ou révoquée n'a pas à être confrontée à son solde. La raison renvoyée reflète la cause la plus fondamentale (une carte révoquée sans solde est rejetée pour `CARD_REVOKED`). Chaque passage, accepté ou refusé, est **enregistré** (preuve et statistiques).

### 3.3 Tarif

Un tarif unique par déploiement (`Fare:AmountMillimes`, 1 500 millimes dans la configuration de démonstration). **Il n'a aucune valeur par défaut dans le code** : s'il manque ou n'est pas strictement positif, l'API refuse de démarrer. *Raison :* un prix implicite serait une décision financière cachée ; on préfère un échec visible au démarrage à une API « vivante » qui répondrait 500 à chaque passage. Les tarifs par produit, ligne, zone ou organisation sont des évolutions futures (voir §9).

### 3.4 Anti-passback

- **But :** empêcher qu'une carte soit débitée plusieurs fois par erreur (double présentation, rebond du lecteur) ou passée à une autre personne juste après.
- **Fenêtre :** 30 secondes par défaut (configurable, activable ou non).
- **Portée :** **la même borne seulement.** Une autre borne accepte la carte dans la fenêtre. *Raison :* passer d'une borne à une autre (correspondance d'une ligne à l'autre) est un usage normal en transport. Le contrôle croisé entre bornes est envisagé a posteriori dans l'ADR-006.
- **Seules les validations acceptées ouvrent la fenêtre** : un refus pour solde insuffisant n'empêche pas de réessayer après une recharge.
- **Horloge du serveur** : l'heure déclarée par la borne ne sert pas à cette règle, pour qu'une borne ne puisse pas contourner le contrôle en antidatant.

### 3.5 Rejeu et conflit

Les réseaux perdent des réponses : une borne **renvoie** donc le même événement. JANUS garantit qu'il est traité **une seule fois**.

| Cas | Réponse | Effet |
|---|---|---|
| Même `eventId`, même contenu | 200, `duplicate = true`, **décision d'origine** | Aucun nouveau débit. |
| Même `eventId`, contenu différent | 409 `idempotency_conflict` | Rien n'est modifié ; incident à examiner (borne défectueuse ou tentative de fraude). |

La décision d'origine est rejouée telle quelle : un refus `INSUFFICIENT_FUNDS` reste un refus même si la carte a été rechargée entre-temps. *Raison :* la réponse doit être déterministe pour que la borne et le serveur ne divergent jamais sur ce qui s'est passé à l'instant du passage.

## 4. Le porte-monnaie et le journal comptable

> **Retiré et figé au lot 7.3b** (ADR-010 §10.4) : plus de débit, de recharge ni de correction de solde (`POST /api/cards/{uid}/credits` en `404`). Le journal `WalletLedgerEntries` et les débits `FareTransactions` restent lisibles (`GET /api/cards/{uid}/ledger`, administrateur) mais ne reçoivent plus aucune écriture : lecture seule pour `janus_runtime` et déclencheurs de gel pour tous les rôles (migration `FreezeLegacyWallet`). L'invariant « solde = somme du journal » reste vrai. Les règles ci-dessous décrivent l'historique.

### 4.1 Principe

Le solde d'une carte n'est jamais « posé » : il résulte de **mouvements**. Chaque mouvement est une ligne d'un journal comptable **qui ne peut qu'être complété** (jamais modifié ni effacé). Le solde courant est stocké pour la rapidité, et un contrôle vérifie à tout moment qu'il égale la somme du journal (`isBalanced`).

| Type de mouvement | Signe | Origine |
|---|---|---|
| `OPENING_BALANCE` | + | Création d'une carte avec un solde initial, ou reprise des soldes existants |
| `FARE_DEBIT` | − | Passage accepté (clé `fare:{borne}:{événement}`) |
| `ADMIN_CREDIT` | + | Recharge (clé `credit:{operationId}`) |
| `ADMIN_ADJUSTMENT` | ± | Correction exceptionnelle par un administrateur |

*Raison :* en cas de litige (« j'ai été débité à tort »), on peut reconstituer pour chaque carte la séquence exacte des mouvements, avec l'acteur, l'heure et le motif.

### 4.2 Recharger

- Une recharge est un **ajout** (`+ montant`), pas une nouvelle valeur du solde. *Raison :* si le client a lu le solde à 5 000 et qu'un passage le ramène à 3 500 avant l'envoi, une affectation « solde = 6 000 » effacerait le passage et recréerait de l'argent. Un ajout ne peut pas effacer un débit.
- L'opération porte un **identifiant d'opération** produit par le client : renvoyer la même recharge ne crédite qu'une fois. L'interface réutilise cet identifiant en cas de nouvel essai.
- **Montant :** de 1 millime à un plafond configurable (défaut 1 000 TND). **Motif obligatoire.**
- **Carte révoquée : recharge refusée.** Réactivez d'abord la carte. *Raison :* aucun mouvement de valeur sur une carte en opposition (éviter de créditer une carte volée).
- Le solde ne peut pas dépasser la capacité de stockage (≈ 2,1 millions de TND), ce qui est vérifié.

### 4.3 Corriger

La correction d'un solde existant est une **exception** (erreur d'exploitation) :

- l'administrateur doit déclarer le solde sur lequel il s'est appuyé (`expectedBalanceMillimes`). Si le solde réel a changé entre-temps, l'opération est **refusée** (409) plutôt que d'écraser un passage ;
- l'écart est écrit au journal en `ADMIN_ADJUSTMENT`, avec le motif et l'acteur ;
- modifier seulement le libellé ou le statut ne touche pas au solde.

### 4.4 Révoquer et réactiver

La révocation d'une carte fait refuser tous ses futurs passages (`CARD_REVOKED`) et ses recharges. Elle est tracée dans l'audit avec le motif. Aucune liste noire n'est diffusée aux bornes aujourd'hui : la borne interroge le serveur à chaque passage (voir §8 pour la validation hors ligne).

Une carte **déclarée perdue ou volée** (lot 7.2b-2, §8.12) est révoquée pour toujours : la réactiver est refusé (`409 card_declared_lost`, et un trigger en base). Le client reçoit une carte de remplacement au guichet.

## 5. Sociétés et équipements

### 5.1 Sociétés

Une société cliente a un **code public** stable (majuscules, chiffres, tirets, 2 à 32 caractères). La plateforme la crée, avec son premier responsable, et peut la **suspendre** ou la réactiver avec un motif. Suspendue, elle voit aussitôt toutes ses sessions coupées et tous ses équipements refusés ; aucune donnée n'est effacée.

*Pourquoi une société possède-t-elle ses cartes ?* Chaque client répond de son argent et de ses voyageurs : la séparation des données est le fondement commercial du produit. Une adresse qui nomme une autre société répond comme si elle n'existait pas.

### 5.2 Bornes et guichets

- **Enrôlement :** par le responsable, avec un code unique sur la plateforme et un libellé. La clé de départ est **affichée une seule fois**.
- **Identité :** l'équipement échange cette clé contre un certificat et un nouveau jeton, valables 90 jours, et les renouvelle seul aux deux tiers. Les deux vont ensemble : en voler un seul ne sert à rien ([ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md)).
- **Nouvelle clé :** en cas de doute, le responsable en donne une autre ; l'ancienne et son certificat sont refusés aussitôt.
- **Révocation :** motif obligatoire, **immédiate** et **définitive**. *Raison :* après un vol, aucune exception ne doit permettre de réactiver l'équipement.
- **Aucune suppression :** un équipement garde son historique.

### 5.3 Ordre des refus d'accès d'un équipement

Révoqué, puis clé remplacée ou expirée, puis certificat absent, étranger ou expiré, puis société suspendue. Chaque cas a son code d'erreur, pour que l'exploitant sache quoi faire sans rien apprendre à un attaquant.

## 6. Audit et traçabilité

| Journal | Contenu | Qui l'alimente |
|---|---|---|
| `Validations` | Chaque passage, avec décision, raison, empreinte, heure serveur | Le serveur |
| `FareTransactions` | Chaque débit effectif (registre billettique) ; figé, plus aucune écriture depuis le lot 7.3b | Le serveur, jusqu'au lot 7.3b |
| `WalletLedgerEntries` | Chaque mouvement de solde (journal comptable) ; figé, plus aucune écriture depuis le lot 7.3b | Le serveur, jusqu'au lot 7.3b |
| `CardAuditLogs` | Création, correction, recharge, révocation d'une carte, avec solde et statut avant/après, motif et acteur | Le serveur à l'occasion d'une action admin |
| `TerminalAuditLogs` | Enrôlement, nouvelle clé, certificat remis et révocation d'un équipement (sans jeton ni empreinte) | Le serveur |
| `AccountAuditLogs` | Création, connexions, attentes après échecs, changements d'accès et désactivation d'un compte | Le serveur |
| `OrganizationStatusChanges` | Suspension et réactivation d'une société, avec leur motif | Le serveur |

**Principes :** l'**acteur** est toujours l'identité authentifiée, jamais une valeur saisie ; l'**horloge** est celle du serveur ; ces journaux ne se **modifient** pas, on corrige par une nouvelle écriture. Depuis la refonte, chaque acte porte le nom d'un compte ; seule l'automatisation signe `ADMIN`.

## 7. Garanties de service et erreurs

| Situation | Ce que voit la borne | Ce qu'elle doit faire |
|---|---|---|
| Succès, accepté ou refusé | 200 avec la décision | Ouvrir ou non le portillon. |
| Réseau coupé ou réponse perdue | Pas de réponse | **Rejouer avec le même `eventId`** : jamais de double débit. |
| Base saturée (verrou ou délai dépassé) | 503 `database_busy` | Rejouer plus tard avec le même `eventId`. |
| Commit non confirmé | 200 si l'opération a été enregistrée, sinon 503 `database_unavailable` | Rejouer avec le même `eventId`. |
| Trop de requêtes | 429 | Ralentir. |
| Jeton refusé | 401 avec la raison | Contacter l'exploitant (révocation, expiration ou suspension). |
| Entrée invalide | 400 explicite | Corriger la requête. Aucune erreur 500 pour une entrée trop longue. |

## 8. Validation hors ligne, ventes et gestion

> Le porte-monnaie décrit dans ce premier tableau a été retiré par l'[ADR-010](adr/ADR-010-abonnements-sans-porte-monnaie.md) : la carte porte des abonnements, pas d'argent. Les règles en vigueur sont celles des §8.1 à §8.19.

Le cahier des charges retient un **porte-monnaie hybride** : les titres et un porte-monnaie plafonné à 50 TND sont sur la carte DESFire EV3, et la plateforme tient un **compte miroir** qui fait référence pour le remboursement et la comptabilité. Le véhicule décide seul, débite la carte, journalise, puis remonte ses passages par lots. Les décisions 4a à 4e de l'ADR-006 sont tranchées par l'[ADR-009](adr/ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md) :

| Décision | Réponse |
|---|---|
| **4a** Dépassement hors ligne | Le cas disparaît : le solde baisse sur la carte, deux bus déconnectés ne peuvent pas dépenser deux fois la même somme. Un écart entre carte et compte miroir donne une écriture d'ajustement tracée et une alerte. Le solde reste jamais négatif. |
| **4b** Horloge | Deux paramètres distincts : **anti-retour de 60 s**, appliqué par la borne et lu sur la carte, donc valable d'une borne à l'autre ; **tolérance d'horloge de 2 min**, contrôlée a posteriori par la plateforme (`CLOCK_SKEW`). Heure GPS recalée à chaque synchronisation. Entre 60 s et 2 min d'écart, l'anti-retour d'un véhicule à l'autre n'est plus garanti (limite connue, ADR-009 §3.2, cas K09). |
| **4c** Délais | Synchronisation toutes les 60 s ; mode dégradé si les listes ont plus de 24 h. |
| **4d** Carte inconnue | Une carte qui réussit l'authentification AES est authentique ; elle est acceptée et contrôlée a posteriori, sauf opposition. La mise en opposition qui suit est proposée à l'administrateur. |
| **4e** Soldes et bornes | La borne lit le solde sur la carte et ne télécharge jamais de solde : « les bornes ne reçoivent jamais de soldes du serveur ». |

Une recharge en ligne devient une **action numérotée** : elle est inscrite sur la carte au passage suivant dans un véhicule synchronisé, jamais deux fois.

### 8.1 Règle de décision hors ligne (lot 6.0a, remplacée au lot 7.0b)

> **Remplacée au lot 7.0b** par la règle en 6 étapes des abonnements (ADR-010 §5, voir §8.6) : `OfflineValidationPolicy`, la grille tarifaire et le porte-monnaie de la carte sont retirés du code. Le tableau ci-dessous décrit les passages v1 encore présents dans l'historique.

La règle à 9 étapes de l'ADR-009 §2.3 était implémentée dans `Janus.Domain/Offline/OfflineValidationPolicy`. C'était une fonction pure : elle recevait l'image de la carte authentifiée, le contexte du passage, les listes et la grille tarifaire, et calculait la décision et les écritures carte, sans les faire. `POST /api/validations` garde la règle en ligne du §3.

Précisions validées par le propriétaire le 7 décembre 2026, en plus de l'ADR :

| Sujet | Règle |
|---|---|
| Étape 1 | Échec d'authentification : `CARD_NOT_AUTHENTICATED`. SAM absent : `SAM_UNAVAILABLE`, raison distincte (incident d'exploitation, pas de fraude). |
| Étape 2 | Équipement en opposition : raison distincte `EQUIPMENT_OPPOSED`. |
| Étape 2 bis (lot 6.0c) | Compteur de transactions lu sur la carte inférieur au dernier compteur connu de la borne : refus `CARD_COUNTER_REWIND`, sans écriture (pas même les actions en attente). Le marqueur `CounterRewind` est posé même si une opposition refuse déjà la carte, pour que l'anomalie remonte. Validé le 8 décembre 2026. |
| Étape 4 | Un passage inscrit sur la carte à moins de 60 s, **avant ou après** l'heure du véhicule (horloges décalées), bloque. La marge vers le futur est la fenêtre anti-retour elle-même (60 s) ; elle ne dépend pas de la tolérance d'horloge de 2 min, qui est un contrôle de la plateforme (§8, décision 4b). |
| Étape 5, ordre | Seules les actions de numéros consécutifs au fichier 05 s'appliquent ; arrêt au premier trou. Une action déjà appliquée est ignorée. |
| Étape 5, plafond | Une action qui ferait dépasser 50 TND sur la carte n'est pas appliquée : elle reste en attente, le passage continue sans elle et porte le marqueur `ActionDeferredByCap`. |
| Étape 5, refus | Les actions sont écrites même si le passage est refusé ensuite (étapes 8 ou 9). La borne doit alors journaliser et remonter un événement **« action appliquée »** (`OfflineEventKind.ActionApplied`) ; sinon la plateforme ignorerait la recharge et le compte miroir dériverait. |
| Étape 6 | Titres v1 : abonnements à période (début inclus, fin exclue) et zones ; pas de carnets de voyages. |
| Étape 7 | Correspondance sur une **autre ligne**, moins de 60 min après le **dernier passage payant** (porte-monnaie) ; une correspondance ne relance pas la fenêtre. |
| Étape 8 | Profils et types de ligne sont des codes opaques de la grille, qui doit être complète. Un code absent (profil inconnu) donne un refus `FARE_NOT_FOUND`, sauf si un titre couvre le passage ; c'est une erreur de configuration, journalisée comme anomalie (marqueur `FareNotFound`). |
| Marqueurs | `ListsStale` au-delà de 24 h (le passage reste décidé normalement), `ZoneDefaulted` si la zone est celle de la ligne par défaut, `ActionDeferredByCap`, `FareNotFound`, `CounterRewind` (lot 6.0c). Leurs valeurs et les codes de raison sont figés par test. |

### 8.2 Passage sur la borne (lot 6.0b, simulé)

Règles de traitement validées par le propriétaire le 7 décembre 2026 :

| Situation | Règle |
|---|---|
| Ordre | Décision, journal, **puis** signal : le signal n'est jamais allumé avant la trace locale. |
| Écriture carte | L'événement est journalisé « en cours » **avant** la validation de la carte, puis confirmé avec la preuve (compteur et sceau). |
| Journal indisponible avant l'écriture | La carte n'est **jamais** écrite : signal rouge `JOURNAL_UNAVAILABLE`, borne en défaut. Un voyageur ne peut pas être débité sans trace. |
| Carte retirée pendant l'écriture | Rien n'est écrit (validation groupée tout ou rien) ; événement `CARD_WRITE_ABORTED` sans valeur financière ; signal rouge, présenter à nouveau la carte. |
| Journal en panne après l'écriture | La carte est débitée et l'événement « en cours » existe déjà : signal selon la décision, borne en défaut. La plateforme rapprochera par le compteur de la carte. |
| Refus avec action appliquée | Lot 6.0b à 7.0a : événement `ActionApplied` confirmé avec la preuve de la carte (§8.1). Retiré au lot 7.0b (plus d'actions de recharge). |
| `FARE_NOT_FOUND` | Lot 6.0b à 7.0a : refus journalisé avec le marqueur `FareNotFound`. Retiré au lot 7.0b (plus de grille tarifaire). |
| Données de carte (lot 7.0b) | Le SAM vérifie le sceau d'environnement et le sceau de chaque contrat avant la décision ; un sceau faux donne `CARD_DATA_INVALID` à l'étape 1, rien n'est écrit, marqueur remonté à la plateforme. |
| Dernier compteur connu par carte | La borne garde, par carte, le plus grand compteur vu (lu ou issu d'une preuve) et le compare au passage suivant (étape 2 bis). Chaque événement journalise le compteur lu et le dernier compteur connu (lot 6.0c). |

### 8.3 Kit de conformité (lot 6.0c, simulé)

Les cas d'erreur volontaires de l'ADR-009 §6 sont écrits une fois, dans `tests/Janus.Edge.Conformance`, contre un banc d'essai abstrait (lecteur, SAM, cartes, injections de panne ou de fraude). Le banc simulé les exécute aujourd'hui ; le banc matériel du lot 6E rejouera les mêmes cas.

| Cas | Situation | Attendu |
|---|---|---|
| K01 | Carte clonée sans les clés | `CARD_NOT_AUTHENTICATED`, rien n'est écrit |
| K02 | Carte remise à un état antérieur, présentée à la borne qui a vu l'état suivant | `CARD_COUNTER_REWIND`, rien n'est écrit, anomalie journalisée. Le SAM seul ne la voit pas : la copie est authentique |
| K03 | Même recul, par rapport à l'écriture d'une autre borne | Accepté par la borne, qui ne connaît pas le compteur suivant. **Seule la plateforme** le détecte (lot 6A.2, livré) : deux écritures confirmées aboutissent au même compteur, critère indépendant de l'ordre d'arrivée des lots ; la seconde n'est pas comptabilisée |
| K04 | Carte retirée pendant l'écriture | Journal « en cours » puis « abandonné », carte inchangée ; la présentation suivante débite une seule fois |
| K05 | Écriture carte normale | « En cours » avant l'écriture (carte encore inchangée), « confirmé » avec une preuve vérifiée par le SAM, signal après la confirmation |
| K06 | Journal indisponible avant l'écriture | Carte jamais débitée, `JOURNAL_UNAVAILABLE` |
| K07 | Journal en panne après l'écriture | Vert, borne en défaut, trace « en cours » |
| K08 | SAM absent | `SAM_UNAVAILABLE`, rien n'est écrit |
| K09 | Horloges décalées de 50 s puis de 90 s entre deux véhicules | 50 s : `ALREADY_VALIDATED`. 90 s : seconde validation débitée (limite connue, §8 décision 4b) |
| K10 | Listes de plus de 24 h | Décision prise, marqueur `ListsStale` |
| K11, K12, K12 bis | Actions de recharge | **Retirés au lot 7.0b** : il n'y a plus d'actions de recharge (ADR-010) |
| K13 | Suite de passages variés | Séquences croissantes, compteur lu sur chaque carte authentifiée, preuves vérifiées et consécutives au compteur lu, aucun signal avant la fin du journal |
| K14 | Redémarrage de la borne | La borne garde sur son disque ses passages, les compteurs des cartes et ses listes signées (lot 6C) : la carte remise à un état antérieur est refusée comme en K02, les passages non envoyés partent au retour du réseau, et la borne reprend le service même sans réseau. Avec une mémoire simulée (essais), tout se perd et la plateforme rattrape comme en K03 |
| K14 bis (lot 7.2b-1) | Redémarrage du guichet simulé | **Limite connue (décision H6) :** le journal du guichet est en mémoire et se perd. Une vente hors ligne pas encore envoyée disparaît avec lui ; la carte porte pourtant son contrat, et la plateforme le relève par `CONTRACT_WITHOUT_SALE` 7 jours après le premier passage qui le cite. Avec la même mémoire durable que la borne, la vente survivra au redémarrage et partira au retour du réseau (suite du lot 6C) |
| K14 ter (lot 7.2b-2) | Redémarrage de l'API qui héberge le guichet de démonstration | **Même limite que K14 bis :** les cartes virtuelles et le journal du guichet `COUNTER-DEMO-01` sont en mémoire et se perdent. Au premier usage, le journal reprend sa chaîne à la dernière vente reçue par la plateforme ; une vente hors ligne pas encore envoyée est perdue et relevée comme en K14 bis. La borne `TERMINAL-DEMO-01`, elle, garde sa mémoire (K14) |
| K15 (lot 7.0b) | Contrat prolongé sur la carte sans la clé des sceaux de données | `CARD_DATA_INVALID`, rien n'est écrit |
| K16 (lot 7.0b) | Profil expiré, prolongé sur la carte sans la clé | `CARD_DATA_INVALID` ; la carte d'origine, au profil expiré, n'est pas bloquée (`PROFILE_EXPIRED`) |
| K17 (lot 7.0b) | Contrat copié depuis une autre carte, avec son sceau | `CARD_DATA_INVALID` : le sceau de contrat est lié à l'UID |
| K18 (lot 7.0b) | Carte émise avec son profil et ses contrats | Compteur à 0 après émission, le premier passage écrit le compteur 1 (pas de faux trou, T11) |
| K19 (lot 7.0b) | Abonnement dont la dernière journée est la veille ; passages à 2 h 30 puis à 3 h, heure de Tunis | 2 h 30 compte pour la veille : accepté ; à 3 h, c'est le lendemain : `SUBSCRIPTION_NOT_IN_PERIOD` |
| K20 (lot 7.0b) | Abonnement « dimanches et fériés » limité à deux sections d'une ligne | Refusé un lundi ordinaire (`DAY_NOT_COVERED`) et sur une autre ligne (`OUTSIDE_PERIMETER`) ; accepté le dimanche et un lundi férié |
| K21 (lot 7.2b-1) | Abonnement écrit au guichet sur une carte émise | L'écriture est une transaction carte (compteur 1) ; la borne accepte l'abonnement, lit 1 et écrit 2 : vente et passages forment une seule suite |
| K22 (lot 7.2b-1) | Copie de la carte prise avant la vente, présentée à la borne qui a vu la carte après la vente | `CARD_COUNTER_REWIND`, rien n'est écrit : une vente ne s'annule pas en restaurant l'ancienne carte |

### 8.4 Réception des lots de passages (lot 6A.1)

La borne remonte ses passages par `POST /api/terminals/me/validation-batches` (ADR-009 §4.1 et §4.3). Le lot 6A.1 **reçoit, contrôle et conserve** ; le lot 6A.2 règle ensuite les passages dans la suite des compteurs de la carte (§8.5). Depuis le lot 7.0b, les événements suivent le **contrat v2** (ADR-010 §7.1) : abonnement utilisé, section, journée de service, aucun montant.

| Règle | Comportement |
|---|---|
| Identité | La borne est celle du jeton authentifié, jamais celle du corps ; elle ne voit que les cartes de son organisation. |
| Taille | Au plus 500 événements et 256 Kio par lot, sinon `413` ; lot vide `400 empty_batch`. |
| Débit | 200 événements par seconde et par borne, rafale de 5 000, sinon `429` avec `Retry-After`. Chaque événement consomme un jeton. |
| SAM central absent | `503 card_security_unavailable` : rien n'est enregistré, la borne rejoue le lot plus tard. |
| Rejeu d'un lot | Même `batchId` et même contenu : les résultats d'origine sont renvoyés (`replayed: true`). Même `batchId`, autre contenu : `409 batch_conflict`. |
| Événement en cours | Un passage « en cours » n'est pas un fait : `INVALID` (`event_in_progress`). Seuls les états final, confirmé ou abandonné sont reçus. |
| Événement déjà reçu | Même charge et même décision : `DUPLICATE`. Charge différente : `CONFLICT` `payload_mismatch` ; décision différente : `CONFLICT` `decision_mismatch` ; `eventId` déjà utilisé en ligne : `CONFLICT` `event_id_used_online`. |
| Pas de seconde décision | La plateforme ne rejoue pas la règle de la borne : la décision de la borne est conservée telle quelle (ADR-009 §2.2). |
| Contrat v2 (lot 7.0b) | Un passage accepté porte l'emplacement du contrat (0 à 3) et sa référence de vente (`contractSaleEquipmentId`, `contractSaleNumber`) ; un refus n'en porte aucune. Section (`sectionId`, `sectionSource` `GPS`, `DRIVER` ou `LINE_DEFAULT`) et journée de service (`serviceDay`, `yyyy-MM-dd`) sont obligatoires. Sinon `INVALID`. |
| Événement v1 (lot 7.0b) | Un événement qui porte encore un champ du porte-monnaie, de la zone ou des actions est `INVALID` (`legacy_format`), sans rien écrire. Un lot v1 enregistré avant la bascule se rejoue toujours à l'identique. |
| Journée de service (lot 7.0b) | La plateforme la recalcule depuis l'heure du passage (fuseau `ServiceDay__TimeZone`, fin `ServiceDay__EndTime`, Africa/Tunis et 3 h par défaut). En cas d'écart avec la borne : anomalie `SERVICE_DAY_MISMATCH`, la plateforme garde sa valeur, le passage n'est pas refusé. |
| Écriture abandonnée | Carte retirée pendant l'écriture : conservée comme refus `CARD_WRITE_ABORTED`, sans écriture carte. |
| Preuve de la carte | Une écriture confirmée porte compteur, sceau et version de clé, sinon `INVALID` (`invalid_proof`). Le sceau est recalculé par le SAM central avec le code de la borne authentifiée : s'il ne correspond pas, `CARD_MAC_INVALID`, et le passage ne sera pas comptabilisé. |
| Horloge | Un écart déclaré de plus de 2 min donne `CLOCK_SKEW` et une heure corrigée ; une heure dans le futur est ramenée à l'heure de réception. Le débit est conservé. |
| Autres anomalies | `STALE_EVENT` (plus de 7 jours), `UNKNOWN_CARD_ACCEPTED` (carte authentifiée acceptée et écrite mais absente de la base), `TERMINAL_SEQUENCE_GAP` (trou dans la séquence de la borne), et les marqueurs de la borne `CARD_COUNTER_REWIND`, `LISTS_STALE`, `CARD_DATA_INVALID` et `SECTION_DEFAULTED` (lot 7.0b ; `ZONE_DEFAULTED` et `FARE_NOT_FOUND` ne sont plus levés, mais restent dans l'historique). Un passage avec anomalie est enregistré (`ANOMALY`), jamais rejeté. |

Chaque événement est traité dans sa propre transaction : un événement invalide n'empêche pas les autres d'être enregistrés.

### 8.5 Règlement des passages : suite des compteurs (lot 6A.2, sans argent depuis le lot 7.0b)

Le règlement suit la suite des compteurs de chaque carte (décisions S1 à S10 du 8 décembre 2026, ADR-009 §4.3). Depuis le lot 7.0b (ADR-010 §8 et §10.1, décision T9), **il ne déplace plus d'argent** : aucune écriture au journal, aucune ligne `FareTransactions`, aucun ajustement.

| Règle | Comportement |
|---|---|
| Moment | Après chaque lot, pour les cartes touchées ; puis toutes les heures, par une tâche périodique qui comble les trous arrivés à échéance et rattrape un règlement interrompu. Le règlement ne change pas la réponse à la borne et ne fait jamais échouer le lot. |
| Ce qui est réglé | Les écritures confirmées, au sceau valide, d'une carte connue. Un refus sans écriture, une écriture abandonnée, un sceau invalide ou une carte inconnue ne sont pas réglés. |
| Ordre | Celui du compteur de la carte, à partir de 0 (une carte émise est au compteur 0, sa première écriture porte le compteur 1), quel que soit l'ordre d'arrivée des lots. |
| Résultat | Une ligne `EdgeSettlements` par pas, sans montant : le solde de la carte est recopié avant et après, inchangé. Elle sert au comptage de la fréquentation et au contrôle de la carte. |
| Trou de compteur | L'écriture suivante attend 7 jours, comptés depuis la réception du premier passage arrivé au-delà du trou. Ensuite le trou est comblé : `CARD_COUNTER_GAP`, sans ajustement. |
| Passage en retard | Un passage dont le trou a déjà été comblé est rattaché à sa place (`LATE_AFTER_GAP`), sans nouvelle anomalie. |
| Compteur en double | Une seconde écriture au même compteur (carte clonée avec ses clés) n'est pas réglée : `CARD_COUNTER_REWIND`, détecté par la plateforme. Le premier passage réglé est retenu. |
| Concurrence | Une transaction par carte, sous verrou de la carte : deux lots de la même carte reçus en même temps se règlent l'un après l'autre ; un crédit en ligne concurrent n'est jamais touché. |
| Historique | Les règlements du lot 6A.2 (débits, crédits, ajustements et leurs motifs, `MIRROR_MISMATCH`) restent en base, intacts ; la somme du journal reste égale au solde. |

**Risque fermé au lot 7.0b.** Au lot 6A.2, le règlement alignait le compte miroir sur la carte et pouvait retirer un crédit en ligne payé (motif `ONLINE_CREDIT_NOT_ON_CARD`). Le règlement ne touchant plus au solde, ce cas disparaît.

### 8.6 Abonnements sur la borne (lot 7.0b)

La borne décide avec la règle en 6 étapes de l'ADR-010 §5 (`Janus.Domain/Subscriptions/SubscriptionValidationPolicy`, lot 7.0a), branchée au lot 7.0b : 1. authentification de la carte et sceaux de données (`CARD_NOT_AUTHENTICATED`, `SAM_UNAVAILABLE`, `CARD_DATA_INVALID`) ; 2. opposition de la carte ou de l'équipement ; 3. compteur qui recule (`CARD_COUNTER_REWIND`) ; 4. carte expirée ; 5. anti-retour de 60 s lu sur la carte ; 6. abonnement valable pour la journée de service, la ligne et la section (sinon le motif le plus précis : `NO_SUBSCRIPTION`, `PROFILE_EXPIRED`, `SUBSCRIPTION_NOT_IN_PERIOD`, `OUTSIDE_PERIMETER`, `DAY_NOT_COVERED`). Un passage accepté inscrit sur la carte un enregistrement de passage (heure, ligne, section, emplacement du contrat ; les 3 derniers sont gardés) et avance le compteur ; le sceau de transaction v2 couvre l'UID, le compteur, l'heure, l'équipement, le contrat utilisé, la ligne et la section. Aucun montant n'est lu ni écrit.

### 8.7 Référentiel du réseau : lignes, sections et jours fériés (lot 7.1a)

Le responsable tient les lignes et les jours fériés de sa société. Les bornes reçoivent les jours fériés et la fin de la journée de service dans leurs listes signées.

| Règle | Détail |
|---|---|
| Codes | Une ligne et une section ont un code de 1 à 16 caractères (`A-Z`, `0-9`, `-`, commençant par une lettre ou un chiffre), par exemple `264` ou `S01`. Un code de ligne est unique dans l'organisation et n'est jamais donné à une autre ligne ; un code de section est unique dans sa ligne. |
| Versions | Une ligne change par une nouvelle version complète (nom, statut, liste ordonnée des sections), jamais par une modification. La version porte un motif et l'acteur authentifié. |
| Prise d'effet | Une version prend effet au plus tôt à la journée de service suivante : la journée en cours et les journées passées ne changent jamais. |
| Version en vigueur | Le jour J, c'est la dernière publiée parmi les versions déjà entrées en vigueur. Une publication remplace donc une version future planifiée avant elle. |
| Publications concurrentes | Le client envoie la dernière version qu'il connaît (`baseVersion`) ; si une autre version a été publiée depuis, la sienne est refusée (`stale_version`). |
| Section par défaut | La première section de la ligne : celle que la borne applique quand elle ne connaît pas la section (`SECTION_DEFAULTED`). |
| Retrait d'une section | Il n'invalide aucun abonnement déjà vendu : le contrat garde le code ; aucune borne ne le verra plus sur la ligne. |
| Ligne désactivée | Une version au statut `INACTIVE`, sans section. |
| Jours fériés | Tenus en journal (ajout, retrait, déplacement) avec un nom et un motif. Les fêtes religieuses tunisiennes suivent le calendrier lunaire et ne sont confirmées que quelques jours avant : un jour férié futur peut être ajouté, déplacé ou retiré **jusqu'à la veille**. Le jour même, il ne change plus. |
| Organisation suspendue | Son référentiel ne peut plus changer. |

**Données de démonstration.** En `Development`, `DEMO-TRANSIT` reçoit douze lignes réelles du Grand Tunis (métro léger, TGM et bus) avec leurs arrêts dans l'ordre, tirées d'OpenStreetMap ([`lignes-demo-grand-tunis.json`](data/lignes-demo-grand-tunis.json)). Les sections (une par arrêt), les couleurs et les tarifs sont des choix de démonstration.

### 8.8 Catalogue : profils, produits et grilles de prix (lot 7.1b)

Le responsable tient les tarifs de sa société selon le même principe que le réseau : versions datées, au plus tôt le lendemain, jamais de réécriture.

| Règle | Détail |
|---|---|
| Profil | Un code et une nature qui ne changent jamais : `CIVIL`, `SCHOOL` (scolaire), `UNIVERSITY` (universitaire) ou `FREE` (gratuité). Le nom, le statut et la fin d'année changent par versions datées. |
| Fin d'année | Jour et mois (`MM-dd`) réglés par la société pour chaque profil scolaire ou universitaire, par exemple `06-30`. Le 29 février est refusé : la date doit exister chaque année. |
| Fin d'un profil scolaire ou universitaire | La **première fin d'année strictement après le jour d'attribution**. Exemples avec une fin d'année au 30 juin : attribution le 29 juin, fin le 30 juin ; attribution le 30 juin, fin le 30 juin **de l'année suivante**. |
| Fin d'une gratuité | La fin du justificatif, au plus la veille du premier anniversaire de l'attribution (un an). Attribution un 29 février : anniversaire le 1er mars, fin au plus tard le 28 février suivant. |
| Profil civil | Sans fin. |
| Produit | Une durée (7, 30, 182 ou 365 journées de service), une variante (tous les jours, ou dimanches et jours fériés) et un périmètre (tout le réseau, ou des sections de lignes). Un produit ne change jamais : pour une autre offre, on crée un autre produit. Un code n'est jamais réutilisé. |
| Périmètre | Les lignes et sections citées doivent exister dans la **dernière version publiée** de chaque ligne, et cette ligne doit être active. Une ligne citée sans section couvre toutes ses sections. Une section retirée plus tard n'invalide aucun produit ni abonnement vendu. |
| Grille de prix | Un prix pour chaque couple produit et profil vendu, et les frais de nouvelle carte, publiés ensemble en une version. Un couple absent de la grille en vigueur n'est pas vendu. |
| Prix | En millimes, de 0 à 1 000 000 (1 000 TND, plafond de contrôle contre la faute de frappe). Un profil à gratuité est toujours à 0. Le profil doit être actif à la date d'effet de la grille. |
| Pas de rétroactivité | Une grille prend effet au plus tôt le lendemain : un prix ne change jamais sur une journée commencée. La grille en vigueur le jour J est la dernière publiée parmi celles déjà entrées en vigueur. |
| Publications concurrentes | Comme pour le réseau : `baseVersion` (0 pour la première grille), sinon `stale_version`. |

**Données de démonstration.** En `Development`, `DEMO-TRANSIT` reçoit un catalogue **entièrement fictif** (profils, produits, prix et frais de carte) et les jours fériés fixes officiels de Tunisie de l'année en cours et de la suivante : 1er janvier, 20 mars, 9 avril, 1er mai, 25 juillet, 13 août, 15 octobre et 17 décembre (décret présidentiel n° 2021-223 du 7 décembre 2021 ; le 14 janvier n'est plus férié). Les fêtes religieuses, à date lunaire, sont ajoutées chaque année par l'administrateur.

### 8.9 Porteurs et justificatifs (lot 7.1c)

L'agent de guichet et le responsable tiennent les clients et leurs justificatifs ; l'effacement est réservé au responsable. Le lien entre une carte et son porteur est posé par une vente (§8.10). Ce sont des **données personnelles** : elles n'apparaissent ni dans une adresse, ni dans un journal, ni dans une métrique (loi organique n° 2004-63 du 27 juillet 2004, INPDP).

| Règle | Détail |
|---|---|
| Identité minimale | Nom, prénom et date de naissance, et rien d'autre : ni numéro de CIN (un mineur n'en a pas), ni adresse, ni téléphone, ni photo. Nom et prénom : lettres latines ou arabes, espace, trait d'union et apostrophe, 64 caractères au plus. Date de naissance du 1er janvier 1900 à aujourd'hui. |
| Création | Idempotente par un `requestId` choisi par le client : un rejeu identique renvoie le même porteur, un contenu différent est refusé (`request_id_conflict`). |
| Rectification | Avec la révision lue par le client (`stale_holder` sinon) et un code motif. L'audit garde le **nom** des champs modifiés, jamais leurs valeurs. |
| Justificatif | Une **référence** au document contrôlé au guichet, **jamais une copie** : profil justifié, référence du document, émetteur facultatif, journée du contrôle. Un profil civil n'a pas de justificatif. Le profil doit être actif le jour du contrôle. |
| Durée d'un justificatif | Gratuité : jusqu'à la fin du document, donnée au guichet et pas encore passée. Scolaire et universitaire : jusqu'à la **première fin d'année du profil strictement après le contrôle** (même règle que la fin du profil). Cette dernière journée est calculée une fois, à l'ajout. |
| Retrait | Un justificatif peut être retiré une fois, avec un code motif : à partir de ce jour, il ne justifie plus rien. Il reste listé, à l'état `WITHDRAWN`. |
| Effacement | Irréversible, avec un code motif. Nom, prénom, date de naissance, références et émetteurs des justificatifs sont effacés. L'identifiant du porteur reste, pour l'historique des ventes du lot 7.2, et chaque justificatif garde son profil, sans identité associée. Un porteur effacé n'est plus rectifié, ne reçoit plus de justificatif et n'apparaît plus dans la recherche. |
| Motifs | Codes fermés, jamais de texte libre : `HOLDER_REQUEST`, `DATA_ENTRY_ERROR`, `DOCUMENT_INVALID`, `FRAUD_SUSPECTED`, `PURPOSE_ENDED`. Un texte libre pourrait contenir des données personnelles qui resteraient dans un journal en ajout seul, hors d'atteinte de l'effacement. |
| Recherche | Par préfixe du nom (2 caractères au moins, sans distinction de casse) et, au choix, date de naissance. Le nom voyage dans le corps de la requête, jamais dans l'URL, que les journaux d'accès enregistrent. |
| Confidentialité | Guichet et responsable seulement. Aucun message d'erreur ne reprend une valeur saisie ; aucune valeur personnelle dans les journaux applicatifs ni dans les métriques. |

### 8.10 Vente au guichet (lot 7.2a)

Le guichet est un équipement enrôlé comme une borne, avec un type distinct et la clé publique de son journal ([ADR-010 §6 et §10.3](adr/ADR-010-abonnements-sans-porte-monnaie.md)). Il vend hors réseau et envoie ses ventes plus tard.

| Règle | Détail |
|---|---|
| Journal signé | Chaque vente est une ligne chaînée à la précédente par son empreinte et signée par le guichet. La plateforme vérifie la signature avec la clé publique enregistrée à l'enrôlement : elle ne peut pas fabriquer une vente. |
| Numérotation | Continue par guichet, à partir de 1. Un numéro manquant lève `SALE_SEQUENCE_GAP` ; une ligne réécrite ou un journal bifurqué est refusé (`SALE_CHAIN_BROKEN`) ; deux ventes différentes sous le même numéro lèvent `SALE_NUMBER_CONFLICT`. Rejouer un lot renvoie les mêmes résultats. |
| Refus | Seules les ventes mal formées, mal signées, à la chaîne rompue ou qui citent une carte, un porteur ou un justificatif d'une autre organisation sont refusées. Elles ne comptent pas dans la recette. |
| Vente avec anomalie | Une vente bien signée n'est jamais refusée pour une raison métier : l'argent a été encaissé. Elle est enregistrée, compte dans la recette, et l'anomalie est levée pour le responsable (prix différent de la grille, produit absent, justificatif qui ne couvre pas le jour, début hors délai, emplacement occupé…). |
| Prix | Celui de la grille en vigueur le jour de la vente pour le couple produit et profil ; 0 pour une gratuité. L'émission d'une carte est gratuite ; les frais de nouvelle carte ne s'appliquent qu'au remplacement d'une carte déclarée perdue ou volée (§8.12). Une reconstitution est à 0. |
| Début et fin | Début entre le jour de la vente et 30 journées après. Dernière journée : début plus la durée du produit, tronquée à la fin du profil. Une reconstitution garde la dernière journée de la vente d'origine. |
| Emplacements | Quatre par carte ; un emplacement n'est réutilisé qu'une fois son contrat terminé. |
| Profil | Un profil scolaire, universitaire ou de gratuité demande un justificatif du porteur qui couvre le jour de la vente ; sa fin suit `ProfileEndRule`. Un profil civil n'a ni justificatif ni fin. |
| Lien carte-porteur | Posé une fois, jamais changé. Obligatoire pour un profil non civil ; une carte civile peut rester anonyme. Une carte de remplacement reçoit le porteur de la carte remplacée. Une vente qui cite un autre porteur lève `SALE_HOLDER_MISMATCH`, sans changer le lien. |
| Carte émise | Créée à solde 0, sans écriture au journal du porte-monnaie (retiré au lot 7.3b ; un déclencheur refuse toute nouvelle carte à solde non nul). |
| Suite des compteurs | Une vente qui écrit la carte porte le compteur et le sceau de cette écriture ; elle est réglée avec les passages, dans l'ordre du compteur. Un sceau faux lève `SALE_CARD_SEAL_INVALID` et n'entre pas dans la suite. |
| Contrat sans vente | Un passage qui cite une vente encore inconnue 7 jours après sa réception lève `CONTRACT_WITHOUT_SALE` (guichet perdu, vente non envoyée ou carte falsifiée). |
| Carte bloquée | Un abonnement ou un renouvellement vendu sur une carte déjà déclarée perdue ou volée, ou en opposition, **à l'heure de la vente** lève `SALE_CARD_BLOCKED` : il est enregistré et compte dans la recette (le guichet était hors réseau). Une vente faite avant la déclaration reste normale, même reçue après. La reconstitution n'est jamais concernée. |
| Confidentialité | Le guichet ne lit que le catalogue en vigueur ; les ventes et la recette sont réservées au responsable et au comptable ; un porteur n'apparaît dans une vente que par son identifiant. |

### 8.11 Guichet simulé (lot 7.2b-1)

Le logiciel du guichet vit dans `Janus.Edge.Core` (`Counter/`), à côté de celui de la borne, avec un SAM de guichet, un journal local et un encodeur de cartes vierges simulés ([ADR-010 §10.3](adr/ADR-010-abonnements-sans-porte-monnaie.md), décisions H1 à H6). Il joint la plateforme par les routes réelles du guichet, avec son jeton.

| Règle | Détail |
|---|---|
| Journal avant la carte | La vente est construite entière, signée et inscrite « en attente » avant d'écrire la carte : numéro suivant la dernière vente confirmée, chaînage sur elle, compteur de la carte lu + 1, sceau d'écriture calculé d'avance par le SAM du guichet. La carte est ensuite écrite en tout ou rien, puis la vente est confirmée. |
| Carte retirée | La vente reste en attente et bloque la suivante. À la présentation suivante : carte écrite, la vente est confirmée sans réécrire ; carte intacte, la même écriture est rejouée (même ligne, même numéro, même sceau) ; carte modifiée entre-temps (passage à une borne), la vente est abandonnée. L'agent peut aussi l'abandonner (client parti). |
| Vente abandonnée | Jamais envoyée ; son numéro est réutilisé par la vente suivante, chaînée sur la dernière vente confirmée : la plateforme ne voit aucun trou. |
| Contrôles avant écriture | Ceux que la plateforme relèverait : catalogue d'une journée future, carte expirée, produit ou couple produit et profil absent de la grille, début au-delà de 30 journées ou avant la vente, carte pleine, emplacement occupé, profil inactif, justificatif absent pour un profil non civil, fin de justificatif passée pour une gratuité. Le prix et la fin réelle affichés avant le paiement doivent être ceux de la vente (`QUOTE_CHANGED`). |
| Carte présentée | Authentifiée et ses sceaux de données vérifiés par le SAM du guichet : une carte clonée, modifiée sans la clé ou d'une autre version de clés est refusée avant toute écriture. |
| Reconstitution | Même produit et même dernière journée que le contrat d'origine, au même emplacement s'il est libre, sinon au premier libre (carte pleine : `CARD_FULL`, l'abonnement reste dû) ; première journée = journée de la reconstitution, ou début d'origine s'il est encore à venir (`SaleRules.ReconstitutionFirstDay`) ; un contrat terminé n'est pas reconstitué. Les frais de nouvelle carte sont une vente sans écriture carte, au montant de la grille. |
| Contrôle de la carte | En ligne, avant un devis, une vente ou un renouvellement, le guichet lit l'état de la carte à la plateforme (`card-checks`) et refuse sans rien écrire : `CARD_DECLARED_LOST` (perdue ou volée) ou `CARD_BLOCKED` (opposition). `REPLACEMENT_INCOMPLETE` refuse un abonnement, jamais un renouvellement, sur une carte de remplacement à qui il manque un abonnement reçu ou les frais : le nouvel abonnement prendrait une place due. Carte inconnue de la plateforme (émise ici, pas encore envoyée) : vente permise. Hors réseau, il ne peut pas savoir et vend ; la plateforme le relèvera (§8.10). |
| Envoi | Les ventes confirmées partent dans l'ordre du journal, jamais une vente en attente ou abandonnée. Une vente déjà reçue (`DUPLICATE`) compte comme acceptée ; un refus (`INVALID`) ou un conflit (`CONFLICT`) arrête la file jusqu'à l'intervention du responsable. Sans réseau, rien ne change et le guichet continue de vendre. |
| Redémarrage | Journal en mémoire : voir K14 bis (§8.3). |

### 8.12 Perte, vol et reconstitution (lot 7.2b-2)

Une carte perdue ou volée ne fait perdre aucun argent (il n'y en a plus sur la carte), mais ses abonnements en cours doivent être rendus au client sur une nouvelle carte, sans pouvoir servir deux fois ([ADR-010 §2.7 et §10.3](adr/ADR-010-abonnements-sans-porte-monnaie.md), décisions H7 à H19).

| Règle | Détail |
|---|---|
| Déclaration | Par l'agent, le responsable, ou le voyageur pour sa propre carte ; motif « perdue » ou « volée ». La carte passe en opposition dans la même transaction, avec une ligne d'audit ; son solde historique n'est pas touché. Rejouer la même déclaration renvoie la même réponse ; une seconde déclaration de la même carte est refusée. |
| Où déclarer | Au guichet, avec le client, pour une carte en service ; ou dans la fiche de la carte, par le responsable, pour une carte en service ou bloquée (lot 2a). L'avertissement et la confirmation sont les mêmes. Le guichet ne déclare pas une carte bloquée : il adresse le client au responsable, puis fait le remplacement. Une carte déjà déclarée ailleurs n'est pas une erreur : la fiche montre son état. |
| Irréversible | Une carte déclarée ne redevient jamais active, même retrouvée : le client garde la carte de remplacement. |
| Plan de reconstitution | Calculé à la demande à partir des ventes **reçues** de la carte perdue : pour chaque emplacement, le dernier contrat écrit, s'il n'est ni terminé ni déjà reconstitué. Il est rendu avec le même produit et la même dernière journée, à son emplacement d'origine s'il est libre sur la nouvelle carte, sinon au premier libre, à partir du jour de la reconstitution, ou de son début d'origine s'il est encore à venir. Le profil est celui de la dernière attribution ; le justificatif n'est repris que s'il justifie encore le profil ce jour-là, sinon l'agent en contrôle un nouveau. |
| Vente pas encore reçue | Un contrat vu dans un passage dont la vente n'est pas encore arrivée n'est pas reconstitué : le plan affiche combien il y en a, pour que l'agent attende l'envoi du guichet concerné. |
| Passage au guichet | Une visite : carte de remplacement qui cite la carte perdue (même porteur, profil du plan), puis une reconstitution par contrat, puis les frais de nouvelle carte de la grille, avec des numéros de vente consécutifs. Interrompue, la visite reprend où elle s'était arrêtée ; rien n'est vendu deux fois. |
| Remplacement à terminer | Une carte de remplacement est émise, mais il manque un abonnement reçu ou les frais (`READY`) : la liste du guichet le propose. Il manque seulement une vente d'un autre guichet, pas encore reçue (`WAITING`) : rien à faire et rien n'est bloqué ; il redevient `READY` à la réception. Une carte perdue sans carte de remplacement n'est pas dans la liste : elle est dans la fiche du client. |
| Nouvelle carte pleine | Quatre abonnements déjà en cours ou à venir : l'abonnement dû ne peut pas être remis (`CARD_FULL`). Il reste dû et le remplacement reste à terminer, jusqu'à ce qu'un abonnement de la carte prenne fin. |
| Document qui n'est plus valable | Sans document valable, la carte de remplacement n'est pas émise et aucun frais n'est encaissé. L'ancienne carte reste bloquée et ses abonnements restent dus. |
| Contrôles de la plateforme | Jamais de refus (l'argent a été encaissé), mais une anomalie : carte de remplacement ou frais sans déclaration de la carte remplacée, vente d'origine déjà reconstituée, reconstitution sur une carte qui ne remplace pas celle de la vente d'origine. |
| Carte utilisée après la déclaration | Une borne pas encore à jour peut accepter la carte : la plateforme lève `OPPOSED_AT_EVENT_TIME` si le passage a eu lieu à l'heure de la déclaration ou après (heure du passage corrigée du décalage de la borne). Un passage antérieur reçu plus tard n'est pas signalé. |
| Guichet de démonstration | `COUNTER-DEMO-01`, hébergé par l'API en `Development` seulement : sa clé de journal est publique (dérivée d'un libellé), elle est refusée hors `Development`. Limite au redémarrage : K14 ter (§8.3). |

### 8.13 Conservation et purge des porteurs (lot 7.2c)

Les données d'un porteur ne sont gardées que le temps du but : vendre et contrôler ses abonnements et ses profils, puis une durée de conservation ([ADR-010 §10.3](adr/ADR-010-abonnements-sans-porte-monnaie.md), décisions G9 et G10, plan P1 à P8).

| Règle | Détail |
|---|---|
| Fin du but | La plus tardive de ces journées : création du porteur ; chaque vente reçue qui le cite ou cite une de ses cartes ; la dernière journée de chaque contrat de ces ventes ; la fin de profil de chaque attribution ; la fin de chaque justificatif, ou sa journée de retrait si elle est plus tôt. La fin de vie de la carte (5 ans) ne compte pas. |
| Durée de conservation | 365 journées après la fin du but (réglable de 30 à 3650 par `Holders__RetentionDays` ; une valeur hors bornes empêche l'API de démarrer). Le porteur est gardé jusqu'à la dernière de ces journées incluse et purgé le lendemain. La fiche du porteur affiche cette dernière journée (`retentionEndsOn`), qui recule à chaque nouvelle vente ou nouveau justificatif. |
| Purge | Automatique, une fois par jour (et au démarrage), par l'acteur `SYSTEM` avec le motif `PURPOSE_ENDED` : c'est l'effacement du §8.9, avec son audit sans valeur. Au plus 200 porteurs par passage ; le reste au passage suivant. Ventes, recettes et lien carte-porteur restent : le lien ne relie plus la carte qu'à un identifiant sans identité. |
| Voir avant de purger | Le responsable lit le nombre de porteurs dus et leurs identifiants (jamais leurs noms) : `GET /api/organizations/{code}/holders/purge-preview`. |
| Effacement manuel bloqué | Refusé (`holder_has_running_contracts`) tant qu'une carte du porteur a un contrat en cours (dernière journée aujourd'hui ou plus tard), quel que soit le motif. Une carte déclarée perdue ou volée ne compte plus : ses contrats passent sur la carte de remplacement, qui compte. Un porteur mal saisi qui a un contrat en cours se corrige par rectification. |
| Vente pendant une purge | Une purge attend une vente en cours qui cite le porteur, puis la voit et garde le porteur. Une vente qui arrive pendant une purge attend, voit le porteur effacé et reste enregistrée avec l'anomalie `SALE_PROOF_MISSING` : l'argent a été encaissé. |
| Limites | Les sauvegardes et les journaux de la base gardent les anciennes valeurs jusqu'à leur rotation. Remplacer la carte d'un porteur purgé demande un nouveau porteur. |

### 8.14 Comptes et connexion

| Règle | Détail |
|---|---|
| Un compte, une personne, un rôle | Le rôle, la société et l'identifiant ne changent jamais. Une personne qui change de métier reçoit un autre compte : le journal reste lisible. |
| Mot de passe | 15 à 128 caractères, sans règle de composition ni changement périodique. Les mots de passe courants, les suites et l'identifiant sont refusés : il doit rester au moins six autres caractères. |
| Premier accès | Le responsable remet un mot de passe provisoire, montré une fois. La personne le change à la première connexion. |
| Double vérification | Obligatoire hors Development pour le responsable, le comptable et la plateforme. Un code ne sert qu'une fois. |
| Échecs | Cinq échecs : une minute d'attente, doublée ensuite, quinze minutes au plus. Jamais de blocage définitif. |
| Session du site | Trente minutes sans activité, dix heures au plus. Désactiver un compte ou suspendre sa société la coupe aussitôt. |
| Session d'un téléphone | Dix heures pour un contrôleur, trente jours pour un voyageur, liée à la clé du téléphone ([ADR-014](adr/ADR-014-applications-mobiles.md)). Cinq téléphones au plus : le sixième remplace le plus ancien. |
| Appareils connectés | Chacun voit les siens dans « Mon compte » et en déconnecte un tout de suite. |
| Son propre compte | Un responsable ne peut ni se désactiver ni remettre son accès à zéro lui-même. |

### 8.15 Caisse du guichet

| Règle | Détail |
|---|---|
| Ouverture | Avec un fond compté. Une seule caisse ouverte par guichet. |
| Vendre | À l'écran, il faut une caisse ouverte. Seule la déclaration d'une perte reste possible sans caisse : bloquer une carte n'attend pas. |
| Moyen de paiement | Espèces ou carte bancaire. Une vente sans moyen déclaré compte en espèces. Un paiement par carte pas encore enregistré reste sur le poste et repart seul ; la caisse ne se ferme pas avant. |
| Fermeture à l'aveugle | L'agent compte billets, pièces et total du terminal de paiement, puis voit le montant attendu. *Raison :* un écart montré avant le comptage serait caché, pas expliqué. |
| Une fermeture ne change plus | Les fermetures d'un guichet couvrent ses numéros de vente sans trou ni recouvrement. Une vente faite caisse fermée compte dans la caisse suivante. |

### 8.16 Comptabilité

| Règle | Détail |
|---|---|
| Source | Les ventes signées des guichets de cartes ([ADR-013](adr/ADR-013-comptabilite-calculee-des-ventes-signees.md)) et les titres numériques vendus en ligne ou au guichet ([ADR-018](adr/ADR-018-abonnement-en-ligne-et-paiement.md), [ADR-020](adr/ADR-020-titre-numerique-vendu-au-guichet.md)). Rien n'est saisi à la main. |
| Validation d'une caisse | Par le comptable. Une explication est obligatoire s'il reste un écart. |
| Banque | Une remise contient des caisses validées entières. Le relevé s'importe en entier ou pas du tout ; une ligne déjà connue n'est pas ajoutée deux fois. Un écart avec la banque demande une explication. |
| Recette gagnée | Un abonnement se gagne jour après jour, du premier au dernier jour. Les frais de carte sont gagnés tout de suite. |
| Part des lignes | La recette gagnée du mois, en deux partages : celle des cartes selon les passages acceptés aux bornes, celle des titres numériques selon les autocollants scannés. Une recette sans aucun trajet suit ceux de l'autre. La somme des parts est toujours égale au total. Indicateur interne, jamais un paiement ([ADR-021](adr/ADR-021-trajets-comptes-par-autocollant.md)). |
| Compensation | Pour les titres à tarif réduit avec justificatif : prix plein moins prix payé. Un titre sans justificatif est compté à part. |
| Fermeture d'un mois | Mois terminé, mois précédent fermé, toutes les ventes dans une caisse, toutes les caisses fermées et validées. Ensuite, rien n'y change ; une vente reçue plus tard va dans le premier mois ouvert. |
| Preuve | Le journal signé d'un guichet peut être relu en entier : empreintes refaites, signatures vérifiées. |

### 8.17 Contrôle à bord

| Règle | Détail |
|---|---|
| Même règle que la borne | Le contrôleur obtient la même réponse, avec le même motif. La carte n'est jamais écrite. |
| Aucun nom | Ni nom ni date de naissance. Une carte inconnue et celle d'une autre société donnent la même réponse. |
| Sans réseau | Une carte bloquée est refusée tout de suite ; toute autre est « à vérifier », jamais « en règle ». *Raison :* le téléphone ne connaît pas les ventes de la dernière heure. |
| Envoi plus tard | Le contrôle part avec son heure réelle, 72 heures au plus, et reçoit la réponse de cette heure-là. Un titre acheté après le contrôle ne le rend pas valable. L'heure d'arrivée est gardée à côté. |
| Constat | Après un contrôle négatif, avec un motif d'une liste fermée. |
| Panne | Signalée au responsable avec sa ligne et, au besoin, une note courte. |
| Messages | Du responsable à tous les contrôleurs, 160 caractères. |

### 8.18 Espace du voyageur

L'accès est remis au guichet, après contrôle de l'identité ; l'identifiant est le numéro du dossier, sans donnée personnelle. Le voyageur voit ses cartes, ses derniers trajets, les lignes et les jours fériés. Il peut déclarer sa carte perdue ou volée : elle est bloquée pour de bon, et le remplacement se fait au guichet. Il s'abonne en ligne (§8.20) ; une carte, elle, se vend au guichet.

### 8.19 Listes signées des bornes

Cartes et titres numériques bloqués, clés publiques des titres, équipements révoqués, jours fériés et fin de la journée de service, en une seule liste signée. Une borne refuse une liste falsifiée, d'une autre société, ou plus ancienne que la sienne. Au-delà de 24 heures sans liste neuve, elle passe en mode dégradé et ses passages le disent.

### 8.20 Abonnement en ligne (prototype)
Le voyageur s'inscrit avec son nom, sa date de naissance et un mot de passe, puis reçoit un identifiant. Il choisit un tarif, un abonnement et un premier jour (dans les trente jours), donne son accord et envoie sa photo.

1. **La photo est analysée avant d'être acceptée** : un seul visage, entier, droit, net et bien éclairé, sans contenu explicite. Refusée, elle est effacée et la raison est dite. Douteuse, un agent la regarde. Dix essais par jour.
2. **Un tarif réduit demande un document**, photographié : certificat scolaire, attestation ou carte d'étudiant, carte militaire ou carte de handicap. Trois images au plus.
3. **Plein tarif et photo claire : accord automatique.** Sinon un agent (guichet ou responsable) accorde, demande une correction ou refuse, toujours avec un motif. En accordant, il saisit la référence du document, qui est aussitôt effacé.
4. **On paie après l'accord**, chez le prestataire. Un tarif gratuit ne paie rien. Sans suite pendant trente jours, le dossier se ferme.
5. Un paiement reçu deux fois, ou pour un dossier annulé, est marqué « à rembourser » et ne délivre rien.
6. L'agent rend l'argent chez le prestataire puis le note : la liste « À rembourser » se vide.

Une personne de moins de 18 ans indique le nom d'un parent ou du tuteur, et son dossier passe toujours par un agent. Raisons : [ADR-018](adr/ADR-018-abonnement-en-ligne-et-paiement.md) et [ADR-019](adr/ADR-019-photo-et-justificatifs.md).

### 8.21 Titre numérique et bus à autocollant (prototype)
Le titre s'installe sur **un seul téléphone** ; il peut en changer trois fois en trente jours. Son code change toutes les quinze secondes et vaut 45 secondes. Il se renouvelle seul avec du réseau, et vaut 48 heures sans.

Le contrôleur le scanne avec ou sans réseau. L'application dit oui ou non, montre la photo si le réseau est là, et prévient si elle vient de voir le même titre. Le serveur refait la décision à l'heure du contrôle. Un constat se fait comme pour une carte.

Sans téléphone Android, le guichet imprime le titre avec la photo ; la feuille précédente ne vaut plus rien. Un titre bloqué l'est définitivement ; un contrôleur sans réseau peut encore l'accepter pendant 48 heures au plus.

Chaque bus porte un autocollant avec son numéro. Le voyageur le scanne en montant : cela compte les montées, sans rien payer ni autoriser. Raisons : [ADR-017](adr/ADR-017-titre-numerique-et-bus-sans-machine.md).

### 8.22 Titre numérique vendu au guichet (prototype)
L'agent cherche la personne, ou crée sa fiche. Il choisit le tarif, l'abonnement et le premier jour, regarde le document d'un tarif réduit et recopie sa référence, puis prend la photo. Il encaisse et remet le titre : une feuille avec la photo, ou un accès à l'application.

1. **Il faut une caisse ouverte.** La vente y est rattachée, et la clôture compte son argent avec le reste.
2. L'accord, le titre et l'encaissement se font ensemble ou pas du tout. Une demande répétée ne vend pas deux fois.
3. Le prix, l'abonnement, les dates et la photo montrés sont vérifiés : si l'un a changé, rien n'est vendu.
4. La photo passe par la même analyse qu'en ligne, sans limite d'essais. L'agent peut garder une photo douteuse, jamais une photo refusée.
5. Un mineur vient avec un parent ou son tuteur, dont le nom est noté.
6. Un document périmé n'ouvre plus le tarif, et un document de cette année n'ouvre pas l'année suivante.
7. Une demande accordée en ligne peut être payée ici. Une demande envoyée et pas encore étudiée se décide d'abord.
8. Au renouvellement, la photo du titre précédent se reprend si elle a moins de deux ans.
9. Si la personne renonce, sa photo est effacée tout de suite.

Raisons et limites : [ADR-020](adr/ADR-020-titre-numerique-vendu-au-guichet.md).

### 8.23 Trajets comptés
« En direct », « Fréquentation » et « Lignes » additionnent les cartes et les titres QR lus par les bornes, et les autocollants scannés, et gardent l'origine visible.

1. Un scan à moins de dix minutes du précédent, avec le même titre dans le même bus, ne compte pas.
2. Un scan ne compte que si le titre couvrait la journée (dates, dimanches et jours fériés) et n'était pas bloqué.
3. Un contrôle n'ajoute jamais un trajet. Il sert à dire quelle part des voyageurs avait scanné, à partir de 30 contrôles sur la période.
4. Un autocollant ne refuse jamais : la part des refus se lit sur les bornes seules. Quand il y a les deux, la comparaison avec une autre période aussi.
5. L'arrêt d'un scan n'est pas connu, et aucun numéro de titre n'est montré.
6. Un titre lu par une borne compte avec son arrêt. L'autocollant scanné par le même titre à moins de dix minutes, sur la même ligne ou dans un bus sans ligne, ne compte plus.

Un scan est volontaire : le total est un minimum. Raisons et limites : [ADR-021](adr/ADR-021-trajets-comptes-par-autocollant.md).

### 8.24 Titre QR à la montée (prototype)
Le voyageur montre son code au lecteur du bus. La borne décide sans réseau et allume un feu vert ou rouge.

1. La règle est celle du contrôleur (§8.21).
2. Un titre accepté est refusé pendant dix minutes dans le même bus. Un refus ne prolonge pas cette attente.
3. Un téléphone laissé devant le lecteur compte une seule fois.
4. Le feu ne montre ni nom ni tarif. Pour un titre papier, il demande de regarder la photo.
5. Si le disque de la borne ne répond pas, le feu est rouge.
6. La plateforme garde toutes les réponses, les bonnes et les mauvaises. Elle marque un titre inconnu, un titre bloqué accepté et une heure dans le futur.

Le lecteur et le feu sont simulés. Raisons et limites : [ADR-022](adr/ADR-022-lecteur-de-codes-a-la-montee.md).

## 9. Hors périmètre actuel

- Vrai encaissement en ligne (le paiement est simulé), carnets de trajets, tarif selon la distance ou l'heure.
- Vraies cartes DESFire EV3, vrais lecteurs et modules de sécurité : le protocole est simulé derrière les mêmes interfaces.
- Taux de remboursement des tarifs réduits par l'État et plan de comptes officiel : la société saisit les siens.
- Isolation des sociétés par la base elle-même (Row-Level Security, [ADR-007](adr/ADR-007-isolation-multi-organisation-rls.md)) : suspendue.
