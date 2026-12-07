# JANUS — Règles métier et décisions fonctionnelles

> **État :** `main` au commit `e301a0b`, décembre 2026.
> **Public :** porteurs du produit, exploitants, jury, développeurs. Le texte explique **ce que fait le système, pour qui, et pourquoi** ; l'implémentation est dans [ARCHITECTURE.md](ARCHITECTURE.md) et les ADR.
> **Unité monétaire :** le **millime** (1 TND = 1 000 millimes). Tous les montants sont des entiers.

---

## 1. Acteurs

| Acteur | Qui | Ce qu'il peut faire | Ce qu'il ne peut jamais faire |
|---|---|---|---|
| **Porteur** | Usager qui présente sa carte | Passer sur une borne | N'interagit pas avec JANUS directement. |
| **Borne** (terminal) | Valideur d'une organisation | Envoyer des passages ; consulter la présence et le statut des cartes **de son organisation** | Voir un solde, un agrégat financier, ou une carte d'une autre organisation. |
| **Administrateur de plateforme** | Exploitant JANUS (un seul compte pour l'instant) | Créer des organisations, enrôler et révoquer des bornes, créer des cartes, recharger, corriger, révoquer, consulter l'audit et le ledger | Modifier ou supprimer une écriture de ledger ou d'audit. |
| **Collecteur de métriques** | Prometheus | Lire `/metrics` | Rien d'autre. |
| **Organisation** | Client (réseau de transport, campus…) | Possède ses cartes et ses bornes | — Les opérateurs par organisation sont prévus au lot 5B. |

*Pourquoi les bornes ne voient-elles jamais de soldes ?* Une borne est un équipement exposé physiquement. Si elle est volée ou piratée, elle ne doit pas permettre de lire des données financières. La borne reçoit seulement une décision (`ACCEPTED` ou `REJECTED`, avec une raison). Cette règle est remise en question par l'ADR-006 pour la validation hors ligne (§8).

## 2. La carte

- Identifiée par son **UID** (au plus 64 caractères), normalisé en majuscules sans espaces de bord ; `04a1b2…` et `04A1B2…` désignent la même carte.
- **Appartient à une organisation, définitivement** : elle ne change jamais d'organisation (règle de domaine et trigger de base de données). *Raison :* un transfert effacerait la responsabilité comptable et l'historique de l'organisation émettrice.
- **Deux statuts :** `Active` (utilisable) et `Revoked` (opposition). La révocation est **réversible** par un administrateur (réactivation), contrairement à celle d'une borne.
- **Un solde courant** en millimes, jamais négatif, toujours égal à la somme des écritures du journal comptable (§4).
- **Création :** par l'administrateur, avec l'organisation émettrice obligatoire. En développement seulement, l'organisation de démonstration `DEMO-TRANSIT` est utilisée par défaut. *Raison :* en production, une carte créée sans organisation serait un risque de rattachement silencieux au mauvais client.

## 3. Valider un passage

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

## 5. Organisations et bornes

### 5.1 Organisations

Une organisation est un client avec un **code public** stable (majuscules, chiffres, tirets, 2 à 32 caractères). Elle est `Active` ou `Suspended` ; une organisation suspendue voit **toutes ses bornes refusées**, même avec un jeton valide. Une organisation de reprise `DEMO-TRANSIT` regroupe les données antérieures au multi-organisation.

*Pourquoi une organisation possède-t-elle ses cartes ?* Chaque client est responsable de son argent et de ses usagers : l'isolation des cartes, du ledger, de l'audit et des validations entre organisations est le fondement commercial du produit.

### 5.2 Bornes

- **Enrôlement :** par l'administrateur, avec un code unique sur toute la plateforme (3 à 80 caractères) et un libellé. Le **jeton est affiché une seule fois** à l'enrôlement : s'il est perdu, on enrôle une nouvelle borne. *Raison :* le système n'en conserve qu'une empreinte et ne peut donc pas le redonner.
- **Durée de vie du jeton :** 365 jours par défaut (1 à 3 650). Une borne dont le jeton a expiré est refusée.
- **Révocation :** motif obligatoire, **effective immédiatement** (dès l'enregistrement), **définitive**, et tracée. *Raison :* après un vol ou une compromission, aucune exception ne doit permettre de réactiver l'équipement.
- **Aucune suppression :** une borne n'est jamais effacée (on conserve son historique d'audit et de validations).

### 5.3 Ordre des refus d'accès d'une borne

Révoquée, puis expirée, puis organisation suspendue. Chaque cas a un code d'erreur distinct (`revoked_token`, `expired_token`, `organization_suspended`) pour que l'exploitant sache quoi faire, sans que ce code ne révèle de données sensibles.

## 6. Audit et traçabilité

| Journal | Contenu | Qui l'alimente |
|---|---|---|
| `Validations` | Chaque passage, avec décision, raison, empreinte, heure serveur | Le serveur |
| `FareTransactions` | Chaque débit effectif (registre billettique) | Le serveur |
| `WalletLedgerEntries` | Chaque mouvement de solde (journal comptable) | Le serveur |
| `CardAuditLogs` | Création, correction, recharge, révocation d'une carte, avec solde et statut avant/après, motif et acteur | Le serveur à l'occasion d'une action admin |
| `TerminalAuditLogs` | Enrôlement et révocation d'une borne (sans jeton ni empreinte) | Le serveur |

**Principes :** l'**acteur** est toujours l'identité authentifiée, jamais une valeur saisie ; l'**horloge** est celle du serveur ; ces journaux ne se **modifient** pas, on corrige par une nouvelle écriture. *Limite :* aujourd'hui, tous les actes d'administration sont signés `ADMIN` (un seul compte). Les opérateurs nominatifs du lot 5B règleront ce point.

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

## 8. Ce qui change avec la validation hors ligne (ADR-006, en attente de décision)

La direction souhaite que les bornes de transport **ne contactent plus le serveur à chaque passage**. La borne déciderait localement à partir de listes synchronisées, enregistrerait chaque passage durablement avant d'ouvrir le portillon, puis enverrait ses passages par lots. Conséquences fonctionnelles à trancher par le propriétaire :

| Décision | Question | Piste recommandée |
|---|---|---|
| **4a** | Un passage accepté hors ligne alors que le solde réel est insuffisant (la même carte à 1 trajet passe sur deux bornes déconnectées) : on autorise une dette, on met en quarantaine, ou on crée une créance séparée ? | **Créance séparée** : le débit va jusqu'à 0, le reste est tracé comme créance soldée par la prochaine recharge. Elle préserve la règle « solde jamais négatif ». |
| **4b** | Faut-il se fier à l'heure déclarée par la borne ? Seuils de dérive ? | Recaler l'horloge à chaque synchronisation ; marquer en anomalie les dérives de plus de quelques minutes. |
| **4c** | Délai de propagation d'une révocation et comportement quand les listes sont trop vieilles ? | Valeurs de synchronisation et d'âge maximal à fixer ; mode dégradé à choisir (refuser tout, n'accepter que les cartes connues avec allocation, ou tout accepter en anomalie). |
| **4d** | Carte inconnue de la borne (liste pas à jour) : refus, acceptation avec contrôle a posteriori, ou intermédiaire ? | À arbitrer selon la tolérance à la fraude. |
| **4e** | Les bornes connaîtraient des soldes, ce qui contredit §1 : descendre une **allocation hors ligne bornée** plutôt que le solde exact ? | Allocation bornée (par exemple le minimum entre le solde et 3 tarifs), qui limite l'exposition par carte. |

L'exposition au risque est mesurée : retard d'envoi, âge des listes au passage, anomalies par type et montants exposés.

## 9. Hors périmètre actuel

- Produits et titres (carnet de 10 trajets), tarifs par ligne, zone ou heure.
- Modules « accès » (hôtels, campus, événementiel) et « paiement » : le modèle sait déjà rattacher des cartes à des organisations, mais seul le transport est livré.
- Vraies cartes DESFire EV3 et lecteurs : l'UID seul est clonable ; l'authentification cryptographique de la carte (clés diversifiées, SAM) est prévue avec le matériel (ADR-006, option A).
- Opérateurs par organisation, suspension et réactivation d'organisation, rotation de jeton de borne (lot 5B).
