# ADR-010 — Abonnements sans porte-monnaie

- **Statut :** Accepté par le propriétaire le 9 décembre 2026, après confirmation de l'encadrant. Mise en œuvre par les lots 7.0 à 7.4 (§10) : lot 7.0a livré (modèle, règle et sceaux, §10.1) ; lot 7.0b livré (bascule de la borne et de la plateforme : carte v2, kit, contrat de lot v2, règlement sans argent, §10.1) ; lot 7.1a livré (lignes, sections et jours fériés, §10.2) ; lot 7.1b livré (profils, produits, grilles de prix, §10.2) ; lots 7.1c, 7.2a à 7.2c, 7.3a et 7.3b livrés (§10.2 à §10.4) ; lot 7.2d livré (écran du référentiel, §10.3) ; lot 7.2e-1 livré (écran du guichet : vendre, §10.3) ; guichet guidé, première partie, livré (§10.3) ; refus de vendre sur une carte bloquée livré (§10.3) ; perte, vol et remplacement au guichet guidé livrés (§10.3).
- **Remplacé en partie, si ces décisions sont acceptées :** par l'[ADR-017](ADR-017-titre-numerique-et-bus-sans-machine.md) (l'abonnement peut vivre sur un téléphone ou sur papier) et l'[ADR-018](ADR-018-abonnement-en-ligne-et-paiement.md) (§2.6, vente au guichet uniquement).
- **Remplace :** dans l'[ADR-009](ADR-009-porte-monnaie-hybride-et-actions-de-recharge.md), tout ce qui porte de l'argent : le porte-monnaie (fichier 03), le compte miroir en argent, les actions de recharge et le fichier 05, les étapes 5, 7, 8 et 9 de la règle de décision, la grille tarifaire par zone, le risque n° 13 et le lot 6B (détail au §3). Dans l'[ADR-006](ADR-006-validation-autonome.md), ce qui restait sur l'argent dans son §5. Le reste de ces deux ADR reste valable (§4).
- **Source :** étude « Janus : modèle de titres sans porte-monnaie », dont toutes les décisions ont été tranchées par le propriétaire ; confirmation de l'encadrant qu'il n'y a pas de porte-monnaie électronique.
- **Voir aussi :** [ADR-005](ADR-005-organisations-et-bornes-enrolees.md), [ADR-007](ADR-007-isolation-multi-organisation-rls.md).

---

## 1. Contexte

L'ADR-009 a aligné la validation autonome sur le cahier des charges : la carte porte des titres **et** un porte-monnaie plafonné à 50 TND, et la plateforme tient un compte miroir en argent. Les lots 6.0 et 6A l'ont mis en œuvre (carte et SAM simulés, réception des lots, règlement dans l'ordre des compteurs).

L'encadrant a confirmé qu'il n'y a **pas de porte-monnaie électronique** : la carte ne porte que des **abonnements**. Les voyageurs occasionnels gardent le ticket papier, qui reste hors du système. Ce n'est pas un réglage de l'ADR-009 mais un changement de modèle : toute la partie « argent sur la carte » disparaît. D'où un nouvel ADR, conformément à la convention (un ADR n'est jamais réécrit pour changer d'avis).

L'ADR-010 s'écarte donc du cahier des charges sur ces exigences : porte-monnaie plafonné (F-TIT-06), vente et recharge en ligne (F-VEN-02, F-VAL-07), tarif par zone, type de ligne et profil (F-TAR-02), correspondance gratuite (F-TAR-05) et plafond journalier (F-TAR-06).

Le premier déploiement visé est un **réseau de bus régional (Kairouan)**.

## 2. Décisions

### 2.1 Ce que la carte porte
- **Pas de porte-monnaie, pas de titre à unités** (carnets de voyages). Le post-paiement est exclu.
- **Uniquement des abonnements illimités** : aucune limite de voyages par jour. Seul l'anti-retour de 60 s (§5, étape 5) empêche de passer la carte à quelqu'un d'autre juste derrière soi.
- Les voyageurs occasionnels restent au **ticket papier**, hors système.

### 2.2 Abonnements
| Élément | Décision |
|---|---|
| Durées | **7, 30, 182 et 365 jours** de service fixes, à période glissante : l'abonnement commence le jour de la vente ou à une date choisie au guichet, jamais avant le jour de la vente |
| Périmètre | **Tout le réseau**, ou une liste de **lignes avec leurs sections** couvertes |
| Variante | **Tous les jours**, ou **dimanches et jours fériés** seulement |
| Prix | Fixé par la société, par produit (durée, périmètre, variante) et par profil, dans un catalogue versionné, sans modification rétroactive |
| Capacité | Au plus 4 abonnements sur une carte (fichier 02, inchangé) |

### 2.3 Journée de service
Toutes les dates (début et fin d'abonnement, fin de profil, dimanche ou jour férié) se comptent en **journées de service**, pas en jours calendaires.

- Une journée de service va de **3 h à 3 h le lendemain**, heure de Tunis (`Africa/Tunis`). L'heure de fin est **réglable par société** ; 3 h est la valeur par défaut.
- La journée de service d'un passage est la date locale de l'instant du passage moins l'heure de fin. Un bus de 0 h 30 dans la nuit du samedi au dimanche compte donc pour le **samedi**, comme dans la plupart des réseaux.
- Un abonnement de N jours qui commence la journée D couvre les journées D à D+N−1 : il est valable de D à 3 h jusqu'à D+N à 3 h (fin exclue). Il ne s'arrête donc jamais au milieu d'un service de nuit.
- La carte porte des **journées de service** (dates), pas des instants. La borne convertit l'heure du passage en journée de service avec l'heure de fin et le fuseau reçus dans ses paramètres (§7.2). Aucune date inscrite sur une carte ne dépend d'un changement d'heure.

### 2.4 Variante « dimanches et jours fériés »
Un abonnement de cette variante n'est valable que les journées de service qui tombent un dimanche ou un jour férié. Le **calendrier des fériés** est tenu par la société (les fêtes religieuses changent de date chaque année) et **descend vers les bornes** dans le paquet signé (§7.2). Un jour férié ajouté après la vente s'applique : la carte ne porte que la variante, la borne lit le calendrier.

### 2.5 Profils
| Profil | Validité | Renouvellement |
|---|---|---|
| **Scolaire, universitaire** | Jusqu'à une **date de fin d'année réglable par société et par profil** (par exemple 30 juin pour le scolaire, 31 juillet pour l'universitaire) | Chaque année, sur justificatif |
| **Gratuité** (militaires, personnes handicapées) | Jusqu'à la fin du justificatif, **au plus un an** | Sur nouveau justificatif |
| **Civil** | Sans date de fin | Aucun |

- **Un abonnement ne finit jamais après son profil.** À la vente, sa fin est tronquée à la dernière journée de service du profil. Le prix reste le **plein tarif** du produit ; la **date de fin réelle est affichée au guichet avant le paiement** (choix assumé pour la v1).
- **Un profil expiré invalide les abonnements sans bloquer la carte** : la carte reste authentique et utilisable dès que le profil est renouvelé au guichet. Seule l'expiration de la **carte** (fichier 01) la bloque.
- Les profils à gratuité reçoivent des abonnements au **prix 0**. La vente est enregistrée comme les autres (§6), avec la référence du justificatif.

### 2.6 Vente au guichet uniquement
- Seul le **guichet** vend. Il n'existe ni vente en ligne, ni recharge à distance, ni action en attente.
- Le contrat est **écrit tout de suite sur la carte** présentée au guichet.
- **Sans réseau, le guichet vend quand même.** Il garde la vente dans un **journal local signé** et l'envoie à la plateforme au retour du réseau. Une vente n'est jamais perdue ni annulée faute de réseau.
- Un contrat vu sur une carte sans vente reçue au bout de **7 jours** lève l'anomalie `CONTRACT_WITHOUT_SALE` (§6.3).

### 2.7 Perte et vol
- L'ancienne carte est mise en **opposition**.
- Ses abonnements sont **reconstitués au prorata des jours restants** sur la nouvelle carte : même produit, même périmètre, même variante, même profil, **même dernière journée de service**, à partir du jour de la reconstitution. La reconstitution est rattachée à la vente d'origine ; elle n'est pas une nouvelle vente d'abonnement.
- Des **frais fixes de nouvelle carte**, réglables par société, sont dus. Ils sont **enregistrés comme une vente**.

### 2.8 Un déploiement par société de transport
- Chaque société de transport a **son propre déploiement**, avec ses données isolées. Il n'y a **pas de répartition de recettes entre opérateurs**.
- Le code multi-organisation existant (lot 5A : `Organizations`, `OrganizationId` partout, clés étrangères composites) **reste en place** ; en pratique, un déploiement porte une organisation. Il n'est pas étendu.
- L'isolation par Row-Level Security de l'[ADR-007](ADR-007-isolation-multi-organisation-rls.md) **reste suspendue** : l'isolation entre sociétés est assurée par le déploiement.

## 3. Ce que l'ADR-010 remplace

### 3.1 Dans l'ADR-009
| Élément de l'ADR-009 | Devenir |
|---|---|
| Fichier 03 « Valeur » et plafond de 50 TND (§2.1, F-TIT-06) | **Supprimé** de l'application carte |
| Compte miroir en argent (`Cards.BalanceMillimes` + `WalletLedgerEntries`, §2.1) | **Supprimé** comme mécanisme ; les données existantes restent en lecture seule (§9). La plateforme tient à la place un **journal des ventes** (§6.2). |
| Actions de recharge (§2.4) et fichier 05 « Dernière action appliquée » | **Supprimés** : tout contrat est écrit au guichet, carte en main |
| Étape 5 (actions), 7 (correspondance), 8 (porte-monnaie suffisant), 9 (solde insuffisant) de la règle (§2.3) | **Supprimées** ; nouvelle règle en 6 étapes (§5) |
| Grille tarifaire par zone, type de ligne et profil (§2.3, F-TAR-02) | **Remplacée** par le catalogue de produits et de prix (§2.2), appliqué au guichet ; la borne ne calcule plus de tarif |
| Correspondance gratuite de 60 min (§3.2, F-TAR-05) | **Supprimée** : sans objet avec des abonnements illimités |
| Champs de lot liés à l'argent (§4.1) : `fareMillimes`, `fareGridVersion`, `walletBeforeMillimes`, `walletAfterMillimes`, `appliedActionNumber`, `usage` `TRANSFER` et `WALLET` | **Supprimés** au lot 7.0 (§7.1) |
| Contenu `actions` et `fareGrids` du paquet descendant (§4.2) | **Supprimé** ; le paquet porte à la place le référentiel des lignes et sections, le calendrier des fériés et les paramètres de la journée de service (§7.2) |
| Décisions S3, S4 et S5 du lot 6A.2 (§4.3) : montants, types `ACTION_CREDIT` et `RECONCILIATION_ADJUSTMENT`, clés `edge-credit`, `edge-adjust`, `edge-gap`, `edge-late` | **Retirées au lot 7.3** : le règlement ne bouge plus d'argent (§8) |
| Anomalies `MIRROR_MISMATCH`, `FARE_NOT_FOUND` (§5) | **Supprimées** ; `ZONE_DEFAULTED` devient `SECTION_DEFAULTED` |
| **Risque n° 13** du README (§16) : crédit en ligne retiré du compte miroir | **Disparaît** avec le crédit en ligne, retiré au lot 7.3 |
| Lot **6B** (§8) | **Remplacé** par le lot 7.4 (§10) |
| Question de la clé de crédit K3 dans le SAM du véhicule (§2.4, §10) | **Sans objet** : le véhicule ne crédite plus rien. Elle devient : **seul le guichet détient la clé d'écriture des contrats** (fichier 02) ; le SAM du véhicule n'écrit que le fichier 04 et le sceau |

### 3.2 Dans l'ADR-006
L'ADR-006 est déjà remplacé en grande partie par l'ADR-009. Dans ce qui en restait, l'ADR-010 remplace, au §5 :

- la **clé de journal `fare:{terminal}:{eventId}`** comme garantie d'unicité d'un débit de règlement : il n'y a plus de débit ;
- **`FinancialTransactionRunner` pour régler chaque événement** : le règlement d'un passage ne fait plus d'écriture financière. Le runner reste l'outil de toute écriture du journal des ventes (§6.2).

Le contrat de lot (§2), le reste du §5 et le composant borne `Janus.Edge` (§6) restent valables.

## 4. Ce qui reste valable

Le modèle « la carte porte les droits, la borne décide seule » ne change pas. Restent, sans changement de principe :

- **Authentification AES** de la carte par clés diversifiées, et **SAM** (logiciel en simulation, SAM AV3 plus tard) ; acceptation d'une carte authentifiée inconnue avec contrôle a posteriori (ADR-009 §3.4, `UNKNOWN_CARD_ACCEPTED`).
- **Sceau (Transaction MAC) et compteur de transactions** calculés par la carte, vérifiés par le SAM central. Seules les données couvertes changent (§7.1).
- **Anti-retour de 60 s** lu sur le dernier passage inscrit sur la carte (fichier 04), donc d'une borne à l'autre sans réseau, dans les deux sens (ADR-009 §3.2), avec la même limite connue face à la tolérance d'horloge de 2 min.
- **Liste d'opposition** des cartes et des équipements, synchronisation toutes les 60 s, âge maximal des listes de 24 h et mode dégradé (ADR-009 §3.3).
- **Contrat de lot** `POST /api/terminals/me/validation-batches` : `batchId` idempotent, `(TerminalId, EventId)` unique, `ValidationPayloadFingerprint`, empreinte de décision, limites de 500 événements et 256 Kio, limiteur par événement, rejeu et conflits (ADR-009 §4.1 et §4.3, D1, D3, D4, D6, D7).
- **Règlement dans l'ordre des compteurs** du lot 6A.2 : tri par compteur de la carte, trou comblé après 7 jours (`CARD_COUNTER_GAP`), même compteur deux fois (`CARD_COUNTER_REWIND`, le premier retenu), passage en retard après un trou comblé, tâche périodique, table *append-only* `EdgeSettlements`, verrou `FOR NO KEY UPDATE`. Ces mécanismes sont conservés ; seuls les montants disparaissent (§8).
- **Anomalies** sans lien avec l'argent : `CARD_MAC_INVALID`, `CLOCK_SKEW`, `STALE_EVENT`, `OPPOSED_AT_EVENT_TIME`, `LISTS_STALE`, `TERMINAL_SEQUENCE_GAP`, `UNKNOWN_CARD_ACCEPTED`, et la route `GET /api/edge-anomalies`.
- **Enrôlement et révocation des équipements** (lot 5A), étendus aux guichets (§6.1).

## 5. Nouvelle règle de validation en 6 étapes

La règle reste une fonction pure de `Janus.Domain`, partagée par la borne et la plateforme ([ADR-001](ADR-001-monolithe-modulaire-et-domaine-pur.md)). Son entrée : l'**image de la carte** (environnement, profil, abonnements, derniers passages), le **contexte du passage** (heure, ligne, section de montée), les **listes signées** (oppositions) et les **paramètres** (calendrier des fériés, heure de fin de la journée de service, fuseau, anti-retour). Arrêt à la première condition remplie :

| Étape | Condition | Résultat |
|---|---|---|
| 1 | Authentification de la carte impossible, ou SAM absent | Refus, carte non reconnue |
| 2 | Carte ou équipement en liste d'opposition | Refus, carte en opposition |
| 3 | Compteur de transactions de la carte inférieur au dernier compteur connu de la borne | Refus sans écriture ; anomalie `CARD_COUNTER_REWIND` |
| 4 | Carte expirée (fichier 01). **Un profil expiré ne bloque pas la carte.** | Refus, carte expirée |
| 5 | Passage déjà accepté depuis moins de 60 s, dans un sens ou dans l'autre | Refus, passage déjà validé |
| 6 | Il existe un abonnement dont le **profil est valide**, dont la **période couvre** la journée de service du passage, dont le **périmètre couvre** la ligne et la section de montée, et dont la **variante couvre** ce jour (tous les jours, ou dimanche ou jour férié) | **Acceptation sans débit**, avec l'emplacement de l'abonnement utilisé. Sinon **refus**, avec le motif le plus précis : profil expiré, aucun abonnement en cours, hors périmètre, jour non couvert |

- **Section de montée :** elle vient du GPS, sinon du pupitre conducteur. Si aucune n'est connue, la borne applique la section de départ de la ligne et marque le passage `SECTION_DEFAULTED` (comme `ZONE_DEFAULTED` aujourd'hui).
- **Écriture carte :** un passage accepté inscrit un enregistrement dans le fichier 04 (heure, ligne, emplacement de l'abonnement) et fait avancer le compteur, sous sceau. Un refus n'écrit rien sur la carte.
- La règle ne calcule plus aucun tarif : le prix est appliqué une seule fois, au guichet.

## 6. Guichet, ventes et recettes

### 6.1 Le guichet est un équipement enrôlé
Le guichet s'enrôle comme une borne (lot 5A : jeton haché, expiration, révocation, opposition d'équipement), avec un type d'équipement distinct. Son SAM détient la clé d'écriture des contrats (fichier 02) et des profils (fichier 01) ; celui d'une borne ne la détient pas.

### 6.2 Journal des ventes
- Chaque vente (abonnement, abonnement à gratuité au prix 0, reconstitution après perte ou vol, frais de nouvelle carte, renouvellement de profil) produit une **ligne de vente** identifiée par le guichet et un **numéro de vente continu par guichet**. Elle porte la référence du justificatif pour un profil scolaire, universitaire ou à gratuité.
- Une vente qui écrit sur la carte est aussi une **écriture carte** : elle porte le compteur et le sceau de cette écriture. Elle entre donc dans la **suite des compteurs** de la carte au règlement, comme un passage ; sans cela, chaque vente laisserait un faux trou.
- Le contrat inscrit sur la carte porte la **référence de sa vente** (guichet et numéro de vente). Chaque passage remonté porte la référence de l'abonnement utilisé.
- La plateforme tient un **journal des ventes** *append-only*, idempotent par `(guichet, numéro de vente)` : c'est la recette de la société. Il remplace le journal du porte-monnaie (`WalletLedgerEntries`) pour toute nouvelle écriture. Les montants restent en millimes entiers.
- **Pas de répartition de recettes** entre opérateurs (§2.8).

### 6.3 Guichet hors réseau
- Le guichet vend sans réseau. Il écrit chaque vente dans un **journal local signé** par sa clé d'équipement, **avant** de rendre la carte, et l'envoie au retour du réseau (même principe que le journal de la borne : écrit avant le signal, file d'envoi, rejeu idempotent).
- La plateforme contrôle la signature et la continuité des numéros de vente de chaque guichet. Un trou de numérotation lève une anomalie (`SALE_SEQUENCE_GAP`, figée au lot 7.2a, §10.3).
- Un contrat vu dans un passage remonté dont la vente n'est pas reçue **7 jours** après ce premier passage lève **`CONTRACT_WITHOUT_SALE`** : guichet perdu ou volé, vente non envoyée, ou carte falsifiée. Opposition proposée à l'administrateur, comme pour `UNKNOWN_CARD_ACCEPTED`.

### 6.4 Perte et vol
1. Le guichet ou l'administrateur met l'ancienne carte en opposition.
2. Le guichet émet une nouvelle carte et y écrit les abonnements reconstitués (§2.7), à partir des ventes d'origine connues de la plateforme. Une vente d'origine pas encore reçue (guichet d'origine encore hors réseau) ne peut pas être reconstituée tant qu'elle n'est pas arrivée.
3. Les frais de nouvelle carte sont enregistrés comme une vente.

Les passages de l'ancienne carte acceptés avant que l'opposition atteigne les bornes sont mesurés par `OPPOSED_AT_EVENT_TIME`. Le risque résiduel se limite à des voyages gratuits pendant au plus 24 h, jamais à de l'argent.

## 7. Contrats borne ↔ plateforme (adaptation de l'ADR-009 §4)

### 7.1 Montée
Le contrat de lot reste le même (§4). Le contenu d'un événement change au lot 7.0 :

- **Supprimés :** `fareMillimes`, `fareGridVersion`, `walletBeforeMillimes`, `walletAfterMillimes`, `appliedActionNumber`.
- `usage` ne prend plus que `CONTRACT` (passage accepté) ou `NONE` (refus).
- `zoneId` et `zoneSource` deviennent `sectionId` et `sectionSource` (`GPS`, `DRIVER`, `LINE_DEFAULT`).
- **Ajoutés :** la journée de service du passage, et la référence de vente de l'abonnement utilisé.
- **Sceau :** il couvre l'heure, l'équipement, le compteur et le contenu inscrit sur la carte. Les soldes avant et après et le numéro de la dernière action sortent du sceau. La carte et le SAM étant encore simulés, ce changement ne touche aucune carte réelle.
- L'empreinte de décision `EdgeDecisionFingerprint` change de contenu ; c'est une nouvelle version, figée par un nouveau test. `ValidationPayloadFingerprint` (`eventId`, `cardUid`, `occurredAt`, `eventType`) reste inchangée.

Les ventes du guichet montent par un contrat de lot du même modèle, propre au guichet ; il est défini au lot 7.2.

### 7.2 Descente
Le paquet descendant signé (versionné, delta ou instantané, `ETag`, ECDSA P-256) porte :

- `oppositions` : cartes et équipements ;
- `lines` et `sections` : référentiel du réseau, avec date d'effet ;
- `holidays` : calendrier des jours fériés de la société ;
- `config` : heure de fin de la journée de service, fuseau, anti-retour, âge maximal des listes, tolérance d'horloge, version logicielle minimale ;
- `issuedAt`, `expiresAt`.

Il ne porte **ni solde, ni action, ni prix**. La règle « les bornes ne reçoivent jamais de soldes du serveur » devient sans objet : il n'y a plus de solde.

## 8. Règlement des passages sans argent

Le règlement du lot 6A.2 est conservé pour sa mécanique de compteurs. Au lot 7.3 :

- un passage réglé **n'écrit plus rien dans le journal** : ni débit, ni crédit, ni ajustement. Il produit une ligne `EdgeSettlements` (et une ligne `Validations`, comme aujourd'hui) qui sert au **comptage de la fréquentation** et au contrôle de la carte ;
- les ventes avec écriture carte entrent dans la même suite des compteurs (§6.2) ;
- un trou comblé après 7 jours, un compteur en double et un passage en retard gardent leurs issues (`GAP_CLOSED`, `REWIND_NOT_POSTED`, `LATE_AFTER_GAP`) et leurs anomalies, **sans** écriture d'ajustement ;
- le verrou de carte `FOR NO KEY UPDATE` reste, pour sérialiser les règlements d'une même carte.

## 9. Impact sur le code existant

| Zone | Changement | Lot |
|---|---|---|
| `Janus.Domain` | Modèle de titres (produits, profils, périmètre, variante, journée de service, calendrier) ; règle en 6 étapes ; `OfflineValidationPolicy`, `FareGrid` et la partie porte-monnaie de `CardImage` remplacés | 7.0 |
| Carte et SAM simulés (`Janus.CardSecurity`, `Janus.Edge.Core`) | Application carte sans fichiers 03 et 05 ; contenu du sceau ; kit de conformité revu (les cas porte-monnaie et action, dont K12, sont retirés ou réécrits) | 7.0 |
| Base de données | Nouvelles tables : référentiel (lignes, sections), catalogue et prix, calendrier, profils et justificatifs des porteurs, ventes ; toutes avec `OrganizationId` et clés étrangères composites | 7.1, 7.2 |
| Routes du porte-monnaie | `POST /api/cards/{uid}/credits`, `PUT` de solde et `POST /api/validations` (débit en ligne) **retirés** | 7.3 |
| Données du porte-monnaie | `Cards.BalanceMillimes`, `WalletLedgerEntries`, `FareTransactions` **conservés en lecture seule** pour l'historique : plus aucune nouvelle écriture, aucune suppression | 7.3 |
| Types et clés de journal liés à l'argent | `ACTION_CREDIT`, `RECONCILIATION_ADJUSTMENT`, clés `edge-*` : plus écrits ; leurs formats restent figés par test tant que des lignes historiques existent | 7.3 |
| Front Angular | Écrans de solde et de recharge remplacés par la vente au guichet, les profils et la fréquentation | 7.2, 7.3 |
| Inchangé | Enrôlement des équipements, contrat de lot, idempotence `(TerminalId, EventId)`, `ValidationPayloadFingerprint`, journaux d'audit *append-only*, moindre privilège PostgreSQL | — |

## 10. Découpage en lots

| Lot | Contenu |
|---|---|
| **7.0** | **Domaine et simulation.** Modèle de titres, profils, périmètre, variante, journée de service et calendrier ; règle en 6 étapes ; carte virtuelle sans fichiers 03 et 05 ; nouveau contenu du sceau et des événements de lot ; kit de conformité revu |
| **7.1** | **Référentiel de la plateforme.** Lignes et sections (premier réseau : bus régional de Kairouan), catalogue de produits et prix par profil, calendrier des fériés, fin d'année par profil, heure de fin de la journée de service, frais de nouvelle carte ; porteurs, profils et justificatifs |
| **7.2** | **Guichet.** Enrôlement du guichet, vente et écriture du contrat sur la carte, journal local signé, envoi différé, journal des ventes, `CONTRACT_WITHOUT_SALE` ; perte et vol (opposition, reconstitution au prorata, frais) |
| **7.3** | **Retrait du porte-monnaie.** Règlement des passages sans argent (§8), retrait des routes du porte-monnaie, données existantes en lecture seule, mise à jour du front ; le risque n° 13 du README disparaît |
| **7.4** | **Paquets descendants signés** (remplace le 6B). Oppositions, référentiel des lignes et sections, calendrier des fériés, paramètres |

Les lots **6C** (`Janus.Edge` : service Linux, journal SQLite, file d'envoi, reprise), **6D** (bout en bout avec coupures) et **6E** (matériel réel et même kit de conformité) restent prévus après le 7.4, adaptés au nouveau modèle.

### 10.1 Mise en œuvre du lot 7.0 (décisions T1 à T11, validées par le propriétaire le 9 décembre 2026)

Le lot 7.0 est livré en deux PR : **7.0a** (modèle, règle et sceaux, ajoutés sans rien brancher) puis **7.0b** (carte et borne simulées, kit de conformité, contrat de lot v2, règlement sans argent).

*Modification du 9 décembre 2026 :* le **règlement sans argent** (§8) passe du lot 7.3 au lot **7.0b**. Les événements de lot v2 ne portent plus de soldes, et le règlement 6A.2 en a besoin : les deux changent ensemble. Le lot 7.3 garde le retrait des routes du porte-monnaie, les données en lecture seule et le front. Dès le 7.0b, le règlement ne touche plus au solde : le mécanisme du risque n° 13 disparaît.

- **T1 — Journée de service.** `ServiceDayClock` (fuseau, heure de fin ; `Africa/Tunis` et 3 h par défaut, de 0 h à 6 h à la minute). La journée d d'un instant est l'intervalle [début de d, début de d + 1[ : elle est croissante, même autour d'un changement d'heure (heure de fin sautée : premier instant valide qui suit ; heure de fin répétée : première occurrence). Réglage par variables d'environnement au 7.0b, puis dans le référentiel de la société au 7.1.
- **T2 — Contenu de la carte.** Toutes les dates sont des journées de service, y compris la fin de la carte. Fichier 01 : dernière journée de la carte, profil et dernière journée du profil (vide pour un civil), sceau d'environnement. Fichier 02 : jusqu'à 4 contrats (produit, première et dernière journée incluses, périmètre, variante, référence de vente, sceau de contrat). Fichier 04 : 3 passages (heure, ligne, section, emplacement du contrat). Fichier 06 : compteur et sceau. Plus de fichiers 03 ni 05.
- **T3 — Durée vendue.** `SubscriptionTerm.Compute` : 7, 30, 182 ou 365 journées, dernière journée = min(début + N − 1, fin du profil), troncature signalée pour l'affichage avant paiement ; refus si la durée n'est pas vendue, si le début précède la journée de la vente, ou si le profil a expiré au début.
- **T4 — Règle en 6 étapes.** `SubscriptionValidationPolicy`. Refus de l'étape 6, du moins au plus précis : `NO_SUBSCRIPTION`, `PROFILE_EXPIRED`, `SUBSCRIPTION_NOT_IN_PERIOD`, `OUTSIDE_PERIMETER`, `DAY_NOT_COVERED` ; parmi les contrats valables, le plus petit emplacement est retenu. Motifs figés par test.
- **T5 — Section de montée.** GPS, sinon pupitre, sinon section de départ de la ligne avec le marqueur `SECTION_DEFAULTED`. Le type de ligne disparaît du contexte.
- **T6 — Sceaux.** AES-CMAC tronqué à 8 octets, clés diversifiées par carte. Sceau d'environnement (fichier 01) et sceau de contrat (fichier 02) avec la clé maître des sceaux de données, détenue par le guichet ; la borne ne fait que vérifier (dans la vraie SAM AV3, clé limitée à la vérification, à confirmer au lot 6E). Sceau de transaction v2 (étiquette 0x02) : UID, compteur, heure, équipement, emplacement et référence de vente du contrat utilisé, ligne et section ; plus de soldes ni de numéro d'action. Un sceau de données invalide fait refuser la carte à l'étape 1 (`CARD_DATA_INVALID`, rien n'est écrit, anomalie à la plateforme).
- **T7 — Contrat de lot v2 (7.0b).** Champs d'argent et d'action retirés (§7.1) ; ajout de `sectionId`, `sectionSource`, `serviceDay` et `contractSaleRef`. La plateforme recalcule la journée de service : en cas d'écart, elle garde sa valeur et lève `SERVICE_DAY_MISMATCH`, sans refuser le passage. `EdgeDecisionFingerprint` passe en v2 ; `ValidationPayloadFingerprint` est inchangée.
- **T8 — Base (7.0b).** Colonnes v2 et `FormatVersion` ajoutées à `EdgePassages`, colonnes v1 rendues facultatives, historique conservé ; colonnes d'argent d'`EdgeSettlements` à 0 pour les règlements v2.
- **T9 — Règlement sans argent (7.0b).** Ordre des compteurs, trou après 7 jours, compteur en double, passage en retard, tâche périodique et verrou inchangés ; plus aucune écriture au journal ni dans `FareTransactions` ; `CARD_COUNTER_GAP` sans ajustement.
- **T10 — Kit de conformité (7.0b).** Numéros conservés ; K04, K06, K07 et K13 adaptés ; K11, K12 et K12 bis retirés ; nouveaux cas K15 (contrat modifié sans les clés), K16 (contrat copié depuis une autre carte), K17 (profil prolongé), K18 (passage remonté modifié : `CARD_MAC_INVALID`), K19 (dimanches et fériés à 2 h 59 et 3 h), K20 (profil expiré sans blocage de la carte).
- **T11 — Écritures de contrat avant le guichet.** Jusqu'au lot 7.2, la carte simulée ne reçoit son profil et ses contrats qu'**à la personnalisation, avant que son compteur démarre** : une carte émise reste au compteur 0, ses données sont protégées par les sceaux d'environnement et de contrat, et son premier passage porte le compteur 1, comme sur une vraie carte dont le fichier de sceau est créé en fin de personnalisation. La simulation n'offre aucune écriture de contrat sur une carte déjà émise avant le 7.2 : aucune écriture invisible de la plateforme ne peut créer un faux trou. Au 7.2, une vente sur une carte émise devient une écriture carte de type `CONTRACT_WRITE` qui avance le compteur et que le règlement reconnaît (§6.2). Un test du 7.0b le prouve : carte émise avec un profil et deux contrats, trois passages de deux bornes reçus dans le désordre, trois règlements, aucun `CARD_COUNTER_GAP`, même après une tâche périodique 8 jours plus tard. Le renouvellement du profil sur une carte émise est vérifié dans le domaine dès le 7.0a, et de bout en bout au 7.2.

**Livraison du 7.0b (précisions de mise en œuvre).**

- **Contrat v2 (T7).** La référence de vente est portée à plat : `contractSaleEquipmentId` et `contractSaleNumber`, avec `contractIndex`. Les trois sont présents si et seulement si le passage est accepté (`usage` `CONTRACT`) ; un refus n'en porte aucun. `serviceDay` est au format `yyyy-MM-dd`. Un événement qui porte un champ v1 (montants, zone, actions) est `INVALID` (`legacy_format`) ; un lot v1 déjà enregistré se rejoue à l'identique grâce à son empreinte v1, recalculée par le contrat v1 figé. Le sceau v2 est vérifié avec le code de la borne authentifiée.
- **Journée de service (T1, T7).** Réglée par `ServiceDay__TimeZone` et `ServiceDay__EndTime` (Africa/Tunis, 03:00) ; l'API refuse de démarrer si le fuseau est absent de l'image ou si l'heure est invalide.
- **Base (T8).** `EdgePassages.FormatVersion` ajoutée avec `DEFAULT 1` puis `DROP DEFAULT` (aucun `UPDATE`, aucun trigger désactivé) ; une contrainte `CHECK` par version. Les types d'anomalie `CARD_DATA_INVALID`, `SERVICE_DAY_MISMATCH` et `SECTION_DEFAULTED` sont ajoutés ; `MIRROR_MISMATCH`, `ZONE_DEFAULTED` et `FARE_NOT_FOUND` ne sont plus levés mais restent acceptés pour l'historique. Un test migre une base remplie d'un historique v1 et le relit à l'identique.
- **Règlement (T9).** Aucune écriture au journal ni dans `FareTransactions` ; les lignes `EdgeSettlements` v2 ont leurs montants à 0 et recopient le solde de la carte. Le risque n° 13 du README est fermé.
- **Kit (T10).** Les cas prévus sont tous couverts, avec une numérotation qui suit le kit de la borne : K15 contrat prolongé sans la clé, K16 profil prolongé sans la clé (et profil expiré qui ne bloque pas la carte), K17 contrat copié depuis une autre carte, K18 compteur à 0 après émission (T11), K19 journée de service finissant à 3 h, K20 périmètre et variante dimanches et fériés. Le passage remonté modifié (`CARD_MAC_INVALID`) relève de la plateforme et non de la borne : il est vérifié par les tests de réception (`Edge07`, `Edge08`) plutôt que par le kit.
- **T11.** Vérifié par `Settle15` : carte émise avec un profil et deux contrats, compteurs 1 et 2 sur une borne, 3 sur une autre, lot de la seconde reçu d'abord ; trois règlements dans l'ordre, aucun `CARD_COUNTER_GAP` après une tâche périodique 8 jours plus tard, solde et journal inchangés.

### 10.2 Mise en œuvre du lot 7.1 (plan validé par le propriétaire le 9 décembre 2026)

Le lot 7.1 est livré en trois PR : **7.1a** (réseau et calendrier : lignes, sections, jours fériés), **7.1b** (profils et fins d'année, produits, grilles de prix et frais de nouvelle carte), **7.1c** (porteurs et justificatifs). Le lien entre une carte et son porteur arrive au lot 7.2, avec la vente.

*Modification du 9 décembre 2026 :* **l'heure de fin de la journée de service reste une variable d'environnement** (`ServiceDay__*`, §10.1 T1) au lieu d'entrer dans le référentiel au 7.1. Il y a un déploiement par société (§2.8) : la variable est déjà un réglage propre à la société. Changer cette heure n'a de sens que si toutes les bornes basculent au même moment, ce qui demande le paquet signé : elle entrera dans le référentiel au lot **7.4**, avec une date d'effet.

**Principe commun.** Le référentiel est versionné, jamais réécrit : toute modification est une nouvelle version, ou un nouvel événement, qui prend effet à une journée de service future, au plus tôt le lendemain. Les tables sont en ajout seul (triggers), sans aucune colonne dans `v_column_updates`. Chaque écriture porte un motif obligatoire, l'acteur authentifié et son `OrganizationId` (clés étrangères composites). Les routes sont réservées à l'administrateur ; les bornes ne lisent rien avant le paquet du 7.4.

**Livraison du 7.1a (précisions de mise en œuvre).**

- **Codes.** Ligne et section : 1 à 16 caractères `A-Z`, `0-9`, `-` (contrainte `CHECK` identique). Un code de ligne est unique dans l'organisation et n'est jamais réutilisé pour une autre ligne ; un code de section est unique dans sa ligne. Un code de section retiré puis remis désigne la même section.
- **Version en vigueur.** Le jour J, la dernière publiée parmi les versions dont la journée d'effet est au plus J. Une publication remplace donc toute version publiée avant elle, y compris une version future pas encore en vigueur (correction d'une modification planifiée) ; aucune journée commencée ne change.
- **Concurrence.** Les publications d'une organisation prennent un verrou consultatif transactionnel `(20261209, OrganizationId)`. Une version porte `baseVersion` : sur un état dépassé, `409 stale_version` ; l'index unique `(LineId, Version)` reste le dernier rempart.
- **Section par défaut.** La première section de la version (`defaultSectionCode`) ; une ligne désactivée est une version `INACTIVE` sans section.
- **Jours fériés.** Journal `PublicHolidayEvents` : ajout, retrait, et déplacement (retrait puis ajout qui cite la date d'origine). Les fêtes religieuses tunisiennes suivent le calendrier lunaire et ne sont confirmées que quelques jours avant : un jour férié futur peut être ajouté, déplacé ou retiré **jusqu'à la veille** ; le jour même, il ne change plus (précision du propriétaire, testée par `Hol02` et `Ref08`).
- **Démonstration.** En `Development` seulement, `DEMO-TRANSIT` reçoit les 5 lignes du fichier `docs/data/lignes-demo-soretrak.json` (retiré depuis, gardé dans l'historique git) : lignes, noms, arrêts et ordre des arrêts **réels** (réseau de bus de Kairouan exploité par la SORETRAK, source Moovit) ; sections (une par arrêt) et tarifs **fictifs**. Le GTFS officiel de la SORETRAK (catalog.data.gov.tn) est la source à intégrer plus tard. La première version des lignes chargées prend effet à la journée de chargement. Aucun jour férié n'est chargé : aucune liste sourcée n'est fournie. *(Depuis la refonte de décembre 2026, la démonstration porte sur douze lignes du Grand Tunis : `docs/data/lignes-demo-grand-tunis.json`.)*
- **Contrôle des sections remontées par les bornes** contre le référentiel : reporté au lot 7.4 (avec le paquet), comme prévu.

**Livraison du 7.1b (décisions validées par le propriétaire le 9 décembre 2026).**

- **Profils.** Code et nature (`CIVIL`, `SCHOOL`, `UNIVERSITY`, `FREE`) immuables ; nom, statut et fin d'année `MM-dd` en versions datées (même règle que les lignes). La fin d'année est obligatoire pour le scolaire et l'universitaire, absente sinon, et ne peut pas être le 29 février.
- **Fin d'un profil (§2.5).** Scolaire et universitaire : la **première fin d'année strictement après le jour d'attribution** ; une attribution le 30/06 avec une fin d'année au 30/06 va jusqu'au 30/06 suivant (décision 2 du propriétaire). Gratuité : fin du justificatif, au plus la veille du premier anniversaire (attribution un 29 février : anniversaire le 1er mars). Civil : sans fin. Règle dans `ProfileEndRule`, utilisée à la vente au lot 7.2 ; la fin calculée est inscrite sur la carte et n'est pas recalculée si la fin d'année change ensuite.
- **Produits.** Immuables, sans statut : durée (7, 30, 182, 365), variante, tout le réseau ou sections. Le périmètre cite lignes et sections par leur code et est vérifié contre la dernière version publiée de chaque ligne, qui doit être active.
- **Grilles de prix.** Une grille complète par publication, numérotée par organisation, au plus tôt le lendemain, jamais rétroactive. Prix et frais de nouvelle carte de 0 à **1 000 TND** (1 000 000 millimes ; décision 5 du propriétaire), contrôlés dans le domaine et par `CHECK`. Profil à gratuité : prix 0. Chaque profil cité doit être actif à la date d'effet. Un couple produit et profil absent n'est pas vendu.
- **Démonstration.** En `Development`, catalogue entièrement fictif pour `DEMO-TRANSIT`, et les huit jours fériés fixes officiels de l'année en cours et de la suivante (1er janvier, 20 mars, 9 avril, 1er mai, 25 juillet, 13 août, 15 octobre, 17 décembre ; source : décret présidentiel n° 2021-223 du 7 décembre 2021, qui a fixé la fête de la Révolution au 17 décembre, le 14 janvier n'étant plus férié). Le chargement de démonstration (réseau, fériés, catalogue) se fait désormais en une seule transaction.

**Livraison du 7.1c (décisions D1 à D8 validées par le propriétaire le 11 décembre 2026).**

- **Données personnelles (D1).** La loi organique n° 2004-63 du 27 juillet 2004 donne un droit de rectification et impose de détruire les données quand le but est atteint. Les porteurs sont donc la seule exception à l'ajout seul du lot 7.1 : l'identité d'un porteur et la référence de ses justificatifs se modifient par les seules colonnes listées dans `v_column_updates`, et des triggers limitent ces modifications à la rectification et à l'effacement. Retraits et audit restent en ajout seul. Les obligations envers l'INPDP sont décrites au README, §16, risque 14.
- **Identité minimale (D2).** Nom, prénom et date de naissance ; ni CIN, ni adresse, ni téléphone, ni photo.
- **Justificatif (D3).** Une référence au document contrôlé au guichet, jamais une copie : profil justifié, référence, émetteur facultatif, journée du contrôle. La fin du document est obligatoire pour une gratuité et interdite pour le scolaire et l'universitaire. Aucune nature ni aucun taux de handicap n'est enregistré.
- **Motifs (D4).** Codes fermés (`HOLDER_REQUEST`, `DATA_ENTRY_ERROR`, `DOCUMENT_INVALID`, `FRAUD_SUSPECTED`, `PURPOSE_ENDED`), jamais de texte libre ; l'audit nomme les champs modifiés sans leurs valeurs.
- **Effacement (D5).** Irréversible. Le porteur garde son identifiant et chaque justificatif garde son profil, sans identité, référence ni émetteur. La purge automatique en fin de conservation arrive au lot 7.2c : elle efface comme ci-dessus et **garde** le lien entre la carte et le porteur (`CardHolders`), qui ne relie plus alors l'UID qu'à un identifiant sans identité (décision P4 du 12 décembre 2026, qui précise cette phrase : supprimer les lignes ouvrirait une exception à l'ajout seul sans rien protéger de plus).
- **Idempotence (D6).** Création d'un porteur et ajout d'un justificatif par un `requestId` du client.
- **Durée d'un justificatif (D7).** Gratuité : jusqu'à la fin du document. Scolaire et universitaire : jusqu'à la première fin d'année du profil strictement après le contrôle. Cette dernière journée est calculée une fois, à l'ajout ; un justificatif retiré ou celui d'un porteur effacé ne justifie plus rien (`HolderProofRules.Justifies`, utilisé à la vente au lot 7.2).
- **Démonstration (D8).** Aucun porteur n'est chargé.
- **Précisions de mise en œuvre.** Les routes suivent celles du référentiel (`/api/organizations/{code}/holders…`), car l'administrateur est commun à toutes les organisations. La recherche se fait en `POST …/holders/search`, le nom dans le corps : une URL est enregistrée par les journaux d'accès de l'API et du proxy. Les écritures d'un porteur verrouillent sa ligne (`SELECT ... FOR UPDATE`) plutôt que le verrou consultatif de l'organisation.

### 10.3 Mise en œuvre du lot 7.2 (décisions G1 à G17, validées par le propriétaire le 11 décembre 2026)

Le lot 7.2 est livré en cinq PR : **7.2a** (plateforme : guichet, réception des ventes, journal des ventes, lien carte-porteur, `CONTRACT_WITHOUT_SALE`, ventes dans la suite des compteurs), **7.2b** (guichet simulé, perte et vol), **7.2c** (purge en fin de conservation), **7.2d** (écran du référentiel), **7.2e** (écran du guichet, lui-même en deux PR : 7.2e-1 vendre, 7.2e-2 suivre et remplacer ; la 7.2e-2 est ensuite remplacée par le guichet guidé, §10.3). Le porte-monnaie ne change pas avant le 7.3. Précisions du propriétaire : les frais de nouvelle carte ne s'appliquent qu'à un remplacement après perte ou vol (G5, comme le §2.7) ; la conservation dure **365 jours** après la fin du but (G10, lot 7.2c).

**Livraison du 7.2a.**

- **Guichet (G2).** `Terminals.EquipmentType` (`TERMINAL` ou `COUNTER`) et `Terminals.JournalPublicKey` (clé publique ECDSA P-256 au format SubjectPublicKeyInfo, obligatoire pour un guichet et interdite pour une borne), immuables par le trigger d'identité. Le jeton d'un guichet donne le rôle `Counter` (`sales:upload`, `catalog:read`) et aucun accès aux cartes ; une borne ne peut pas appeler une route de guichet, ni un guichet une route de borne (`403`).
- **Journal signé (G3, décision ouverte fermée).** Chaque vente est une ligne canonique `JANUS-SALE/1|guichet|numéro|empreinte précédente|heure en ms Unix|type|carte|porteur|justificatif|profil|fin du profil|fin de la carte|produit|emplacement|première journée|dernière journée|guichet d'origine|numéro d'origine|carte remplacée|montant|version de grille|compteur carte|sceau carte|version de clé` ; un champ absent est vide. Empreinte : SHA-256 en hexadécimal majuscule ; la vente 1 chaîne 64 zéros. Signature ECDSA P-256 / SHA-256 au format IEEE P1363 (128 caractères hexadécimaux). Le code du guichet vient du jeton. Format, empreinte et clé de test sont figés par `SaleRulesTests` et recalculés indépendamment en Python (`test_api.py`).
- **Continuité.** Une vente dont la précédente est reçue doit la chaîner ; une vente reçue en retard doit être celle que la suivante a chaînée ; sinon la vente est refusée (`SALE_CHAIN_BROKEN`). Une vente dont la précédente manque est enregistrée et lève `SALE_SEQUENCE_GAP` (numéros manquants). Même numéro et même ligne : `DUPLICATE` ; même numéro et autre ligne : `CONFLICT` et `SALE_NUMBER_CONFLICT`. Les ventes d'un guichet sont traitées une à une (verrou consultatif par guichet).
- **Refus et anomalies (G4).** Refusées (`INVALID`), avec une anomalie et sans entrer dans la recette : ligne mal formée, signature fausse, chaîne rompue, carte, carte remplacée, porteur ou justificatif d'une autre organisation. Une vente bien signée est toujours enregistrée ; une règle enfreinte lève une anomalie : `SALE_PRICE_MISMATCH`, `SALE_NOT_IN_GRID`, `SALE_START_OUT_OF_RANGE`, `SALE_TERM_MISMATCH`, `SALE_PROOF_MISSING`, `SALE_HOLDER_REQUIRED`, `SALE_HOLDER_MISMATCH`, `SALE_SLOT_IN_USE`, `SALE_CARD_UNKNOWN`, `SALE_CARD_ALREADY_ISSUED`, `SALE_CARD_SEAL_INVALID`, `SALE_ORIGINAL_NOT_FOUND`, `SALE_FEE_WITHOUT_LOSS`.
- **Types (G5).** `SUBSCRIPTION` (prix de la grille, 0 pour une gratuité), `CARD_ISSUE` (gratuite, crée la ligne `Cards` à solde 0 **sans écriture** au journal du porte-monnaie, l'invariant reste vrai à 0), `PROFILE_RENEWAL`, `RECONSTITUTION` (à 0, même produit et même dernière journée que la vente d'origine), `NEW_CARD_FEE` (frais de la grille, seulement si la carte remplacée est en opposition ; déclarée perdue ou volée depuis le 7.2b-2).
- **Début (G6, décision ouverte fermée).** Entre la journée de la vente et 30 journées après ; la dernière journée suit la durée du produit, tronquée à la fin du profil (`SubscriptionTerm`).
- **Emplacements (G7).** Un emplacement n'est réutilisé que si son contrat est terminé (dernière journée passée).
- **Lien carte-porteur (G8).** Posé par la première vente qui cite un porteur (ou hérité de la carte remplacée), jamais changé : `CardHolders`, unique par carte, en ajout seul. Obligatoire pour un profil scolaire, universitaire ou de gratuité ; facultatif pour un civil.
- **Écritures carte (G13).** Abonnement, renouvellement et reconstitution écrivent la carte : la vente porte le compteur, le sceau (étiquette `0x03`, clé MAC de la carte : compteur, heure, guichet, numéro de vente, emplacement) et la version de clé. Une vente au sceau valide entre dans la suite des compteurs de la carte avec les passages (`EdgeSettlements.SaleId`) : aucun faux `CARD_COUNTER_GAP`. L'émission n'avance pas le compteur (§10.1).
- **Contrat sans vente (G12).** La tâche périodique de règlement lève `CONTRACT_WITHOUT_SALE` sur le premier passage qui cite une vente non reçue, 7 jours après sa réception ; une seule anomalie par vente citée (index unique partiel).
- **Accès (G14).** Le guichet ne lit que le catalogue en vigueur (`GET /api/counters/me/catalog`), sans aucune donnée de porteur. Journal des ventes, recette, anomalies et liens carte-porteur : administrateur seul.
- **Métriques (G17).** `janus_sales_total{type, outcome}` et `janus_sale_amount_millimes_total{type}`, sans label de guichet, de carte ni de numéro de vente.

**Livraison du 7.2b-1 (décisions H0 à H19, validées par le propriétaire le 11 décembre 2026).** Le 7.2b est livré en deux PR (H0) : **7.2b-1**, le guichet simulé, sans migration ni changement d'API ; **7.2b-2**, la déclaration de perte ou de vol, le plan de reconstitution et les routes du simulateur en `Development`.

- **Emplacement (H1).** `Janus.Edge.Core/Counter` (vente, devis, file d'envoi, client HTTP des routes du guichet) ; ports `ICounterSecureModule`, `ICounterJournal`, `ICardPersonalizer` ; implémentations simulées `SoftwareCounterSam`, `InMemoryCounterJournal`, `SimulatedCardPersonalizer`. La carte virtuelle accepte les écritures du guichet (fichiers 01 et 02) en une transaction qui avance le compteur et produit le sceau `0x03`, jamais mêlées à un passage.
- **Journal avant la carte (H2).** Ligne entière (numéro = dernière vente confirmée + 1, chaînage sur elle, compteur lu + 1, sceau calculé d'avance par le SAM du guichet), signée, inscrite en attente, puis carte écrite, puis vente confirmée. Carte retirée : la vente reste en attente ; relue, elle est confirmée, rejouée à l'identique ou abandonnée si la carte a changé. Une vente abandonnée n'est jamais envoyée et son numéro est réutilisé. Une seule vente en attente à la fois.
- **Contrôles (H3).** Le guichet refuse avant d'écrire ce que la plateforme relèverait, avec les règles du domaine ; le devis affiche le prix et la fin réelle, et la vente doit les reprendre (`QUOTE_CHANGED`).
- **Envoi (H5).** Ventes confirmées dans l'ordre ; `DUPLICATE` vaut acceptation ; `INVALID` ou `CONFLICT` arrête la file.
- **Stockage (H6).** Journal en mémoire ; SQLite au lot 6C pour la borne et le guichet. Limite documentée à côté de K14 (REGLES_METIER §8.3, K14 bis).
- **Reconstitution.** `SaleRules.ReconstitutionFirstDay` : journée de la reconstitution, ou début d'origine s'il est à venir ; la même règle servira au plan de la plateforme (H10, 7.2b-2).
- **Kit de conformité.** K21 (abonnement écrit au guichet puis accepté par la borne, une seule suite de compteurs) et K22 (copie de la carte d'avant la vente refusée par la borne qui a vu la vente).

**Livraison du 7.2b-2 (décisions H7 à H19).**

- **Déclaration (H7, H8, H14).** `POST /api/cards/{uid}/loss-declarations` (administrateur seul), corps `{reason: LOST|STOLEN, requestId}`. Une transaction (`FinancialTransactionRunner`, `SELECT … FOR UPDATE` sur la carte) : carte en opposition, ligne `CardLossDeclarations`, ligne `CardAuditLogs` `CARD_LOSS_DECLARED` à solde inchangé ; le porte-monnaie n'est pas touché. Même `requestId` et même corps : même réponse (`200`, `duplicate: true`) ; même `requestId` et autre corps : `409 idempotency_conflict` ; carte déjà déclarée : `409 card_already_declared`. Un index unique sur `CardId` reste le dernier rempart contre deux déclarations concurrentes. Table en ajout seul (droits et triggers, y compris `TRUNCATE`). Le mutant qui retire le `FOR UPDATE` de la déclaration survit et il est **équivalent** : sans le verrou, la seconde déclaration concurrente bute sur cet index unique, le runner la rejoue une fois, voit la déclaration validée et répond la même `409 card_already_declared`. Les deux protections se doublent ; le verrou reste, car il évite l'aller-retour de l'erreur `23505` et ordonne la déclaration avec les autres écritures de la carte.
- **Irréversibilité (H9).** Le trigger `trg_protect_declared_card` refuse le retour à l'état actif d'une carte déclarée, y compris pour le propriétaire des tables ; le `PUT /api/cards/{uid}` répond `409 card_declared_lost` avant d'atteindre le trigger.
- **Plan de reconstitution (H10).** `ReplacementPlanner` (domaine), calculé à la demande et jamais stocké, à partir des ventes **reçues** de la carte perdue (hors `INVALID`) : par emplacement, le dernier contrat écrit ; un contrat terminé est compté à part, un contrat déjà reconstitué aussi ; sinon même produit, même dernière journée, emplacement d'origine s'il est libre sur la carte de remplacement et premier emplacement libre sinon (décision du 22 décembre 2026, §10.3, 1b-2), première journée = `SaleRules.ReconstitutionFirstDay`, vente d'origine = celle qui a écrit le contrat (une reconstitution peut être reconstituée à son tour). Profil : la dernière attribution, avec sa fin, la fin de carte de l'émission et le justificatif seulement s'il justifie encore le profil ce jour ; le porteur est hérité (G8). Frais de la grille en vigueur. Avertissement : nombre de contrats vus dans des passages dont la vente n'est pas encore reçue. Routes : `GET /api/cards/{uid}/replacement-plan` (administrateur ; `409 card_not_declared`) et `POST /api/counters/me/replacement-plans` avec `{cardUid}` dans le corps (guichet, carte déclarée de son organisation, sinon `404`). Le plan du guichet porte l'identifiant du porteur et du justificatif (le format figé d'une ligne de vente exige le porteur avec un justificatif), jamais son identité (G9, G14 étendu). Choix validés par le propriétaire le 12 décembre 2026 : identifiants du porteur et du justificatif dans le plan du guichet ; verrou de la carte de la vente d'origine à la réception d'une reconstitution ; contrat déjà reconstitué exclu du plan et compté à part ; justificatif repris seulement s'il justifie encore le profil le jour du plan.
- **Anomalies de vente (H12).** Jamais de refus : `SALE_REPLACEMENT_WITHOUT_LOSS` (émission qui cite une carte non déclarée), `SALE_ALREADY_RECONSTITUTED` (vente d'origine déjà reconstituée), `SALE_ORIGINAL_NOT_REPLACED` (reconstitution sur une carte qui ne remplace pas la carte de la vente d'origine). `SALE_FEE_WITHOUT_LOSS` exige désormais une déclaration, une simple opposition ne suffit plus. La réception verrouille la carte de la vente et celle de la vente d'origine, par Id croissant.
- **Passage après déclaration (H13).** `OPPOSED_AT_EVENT_TIME` est levée pour un passage accepté dont l'heure (corrigée du décalage déclaré par la borne) est postérieure ou égale à la déclaration ; un passage antérieur reçu après la déclaration reste légitime.
- **Métrique (H15).** `janus_card_oppositions_total{reason}`, sans UID.
- **Guichet de démonstration (H16 à H19).** `COUNTER-DEMO-01`, enrôlé en `Development` par `CounterAuth__DemoToken`, avec une clé de journal dérivée du libellé public `JANUS-SIMULATION-ONLY/DEMO-COUNTER-JOURNAL/v1` (SHA-256 du libellé comme clé privée P-256) : n'importe qui peut signer à sa place, d'où son refus à l'enrôlement hors `Development` (`400 demo_journal_key_refused`). Le logiciel du guichet de `Janus.Edge.Core` est hébergé par l'API et appelle la vraie route du guichet en HTTP local. Cartes virtuelles en mémoire (500 au plus), perdues au redémarrage ; le journal reprend sa chaîne à la dernière vente reçue par la plateforme. Routes `/api/simulator/counter/…` (cartes, devis, ventes, renouvellements, remplacements, réseau, envoi, journal) et `GET /api/simulator/cards/{uid}/image`, administrateur seul, montées seulement en `Development` avec `CardSecurity:Mode=Simulation` (sinon `404`) ; aucun UID dans une autre URL. Le passage de remplacement émet la carte qui cite la carte perdue avec le profil du plan, puis reconstitue et facture dans la même visite, avec des numéros consécutifs ; relancé, il ne refait rien et termine ce qui manque (voir « Reprise d'un remplacement interrompu » ci-dessous).

**Livraison du 7.2c (plan P1 à P8, validé par le propriétaire le 12 décembre 2026).** Purge des porteurs en fin de conservation et blocage de l'effacement (G9, G10). Aucune migration : la clé étrangère composite `FK_Sales_Holders_HolderId_OrganizationId` et l'index `IX_Sales_HolderId_OrganizationId` existent depuis le 7.2a, les colonnes effacées sont déjà dans `v_column_updates` et le motif `PURPOSE_ENDED` existe depuis le 7.1c.

- **Fin du but (P1).** `HolderRetention.EndOfPurpose` (domaine) : la plus tardive des journées suivantes : création du porteur ; journée de chaque vente reçue qui cite le porteur ou une carte liée ; dernière journée de chaque contrat de ces ventes (abonnement ou reconstitution) ; fin de profil de chaque attribution ; fin de chaque justificatif, ou sa journée de retrait si elle est plus tôt. La fin de vie de la carte (5 ans) n'en fait pas partie : elle garderait les données six ans sans raison.
- **Échéance (P2).** Le porteur est gardé exactement `Holders__RetentionDays` journées après la fin du but (365 par défaut, de 30 à 3650) et purgé le lendemain (`today > fin du but + jours`). Une valeur hors bornes ou illisible arrête le démarrage, comme l'intervalle `Holders__PurgeIntervalHours` (24 par défaut, de 0 à 168 ; 0 désactive la tâche).
- **Purge (P3).** Le même effacement que la route d'effacement (code commun `HolderRetentionStore.EraseAsync`), avec l'acteur `SYSTEM` et le motif `PURPOSE_ENDED` : identité, références et émetteurs à `NULL`, une ligne d'audit sans valeur. Les ventes, les règlements et le lien carte-porteur ne changent pas (P4, voir D5 au §10.2). Un porteur effacé n'est plus présélectionné ; s'il l'est quand même, il est ignoré : la purge est idempotente.
- **Effacement manuel (P5, G9).** `409 holder_has_running_contracts` (avec `runningContracts` et `lastServiceDay`) tant qu'une carte liée **non déclarée** perdue ou volée a un contrat dont la dernière journée est aujourd'hui ou plus tard. Les contrats d'une carte déclarée passent sur la carte de remplacement, liée elle aussi par héritage (G8) : seul son contrat reconstitué compte. Aucune exception, même pour `DATA_ENTRY_ERROR` : un porteur saisi par erreur qui a un contrat en cours a reçu une vente réelle ; ses données se corrigent par rectification, et une exception ouvrirait une porte pour contourner G9.
- **Tâche (P6).** `HolderRetentionSweeper` (`BackgroundService`) : un passage au démarrage, puis toutes les `PurgeIntervalHours` heures. Un passage présélectionne en SQL au plus 200 porteurs dus (mêmes sources que la règle, `GREATEST` et `LEAST` ignorant les valeurs nulles), puis traite chacun dans sa propre transaction. Un porteur verrouillé trop longtemps (`55P03`) est repris au passage suivant.
- **Concurrence (P7).** La purge et l'effacement prennent le porteur en `FOR UPDATE` et recalculent la fin du but (ou les contrats en cours) **sous ce verrou**. Ce mode est en conflit avec le `FOR KEY SHARE` que tient une vente en cours qui cite le porteur, par sa clé étrangère composite : la purge attend la vente, puis la voit et garde le porteur (test `Rtn06`, qui tient une vente non validée et vérifie que la purge attend). La clé étrangère ne protège la vente qu'à partir de son insertion, après sa lecture du porteur : la réception prend donc aussi un `FOR KEY SHARE` explicite sur les porteurs qu'elle cite ou dont elle touche une carte liée, **avant** de lire s'ils sont effacés. Une vente qui arrive pendant une purge attend, voit le porteur effacé et lève `SALE_PROOF_MISSING` (test `Rtn07`). Ordre des verrous : carte puis porteur pour une vente, porteur seul pour une purge : aucun interblocage.
- **Observabilité et accès (P8).** `janus_holders_purged_total`, sans label ; journal du passage avec des nombres seulement. `retentionEndsOn` (dernière journée de conservation à ce jour, nulle pour un porteur effacé) dans la fiche du porteur. `GET /api/organizations/{code}/holders/purge-preview` (administrateur) : nombre de porteurs dus et identifiants que le prochain passage purgerait, jamais de noms (« voir avant de purger »).
- **Mutants.** 17 mutants tués : échéance décalée d'un jour (règle et présélection SQL), justificatifs ignorés, retrait ignoré (règle et SQL), fin de contrat ignorée, fin de vie de la carte comptée, contrats de la carte de remplacement ignorés, carte déclarée comptée, contrat du dernier jour non compté, purge sans `FOR UPDATE` (`FOR NO KEY UPDATE`, compatible avec `FOR KEY SHARE`), purge sans recalcul sous le verrou, blocage G9 retiré, verrou explicite de la vente retiré, limite de 200 retirée, porteurs effacés présélectionnés.
- **Hors du lot.** Les sauvegardes, le WAL et les journaux PostgreSQL gardent les anciennes valeurs jusqu'à leur rotation (risque 14 du README). Remplacer la carte d'un porteur purgé demande une nouvelle carte et un nouveau porteur : le plan de reconstitution hérite d'un porteur sans identité ni justificatif valable.

**Livraison du 7.2d (plan validé par le propriétaire le 15 décembre 2026).** Écran Angular du référentiel (G16), sur les routes du lot 7.1. Aucune migration, aucune route et aucune règle nouvelle : l'API décide toujours, l'écran évite seulement les allers-retours inutiles.

- **Accès.** Page `/referential`, administrateur seul : sans ce rôle, aucune route n'est appelée. L'administrateur est commun à toutes les organisations : il choisit l'organisation (`DEMO-TRANSIT` par défaut). Changer d'organisation abandonne les lectures et la saisie en cours.
- **Journées.** La journée de service vient de l'API, jamais de l'horloge du navigateur. Les listes montrent les versions en vigueur la journée consultée ; « Demain » ou une autre date montre ce qui est planifié. Il n'y a pas de route « toutes les versions futures » : un élément planifié plus tard se voit à sa journée d'effet ou, s'il existe déjà, dans son historique.
- **Version de base.** Une nouvelle version d'une ligne ou d'un profil part de la dernière version **publiée**, même future, car c'est elle que la publication remplace ; l'écran l'annonce. La première grille de prix a `baseVersion` 0.
- **Conflit.** Sur `409 stale_version`, l'écran relit la dernière version, garde la saisie et attend l'administrateur. Rien n'est renvoyé automatiquement. Pour une grille, il peut aussi reprendre les prix de la version courante.
- **Grille de prix.** Les colonnes sont les profils actifs à la journée d'effet ; un prix repris pour un profil non actif est annoncé et n'est pas envoyé. Une case vide veut dire « non vendu » et n'est jamais envoyée à 0. Un profil à gratuité est vendu à 0 ou non vendu.
- **Montants.** Saisis en TND avec au plus 3 décimales, de 0 à 1 000 TND, et convertis en millimes entiers sur le texte, sans nombre à virgule.
- **Jours fériés.** Année en cours et suivante ; déplacement et retrait proposés jusqu'à la veille seulement.
- **Mutants.** 28 mutants du front tués : journée d'effet le jour même, version de base, ordre des sections, conflit ignoré ou renvoyé seul, conversion des montants, case vide à 0, gratuité payante, fin d'année, motif vide, appels sans administrateur, organisation non encodée ou saisie conservée après un changement, jour férié du jour même, périmètre, double envoi, menu et route.

**Livraison du 7.2e-1 (plan validé par le propriétaire le 15 décembre 2026).** Écran du guichet (G16, G15), première des deux PR du 7.2e : vendre. Aucune migration, aucune route et aucune règle nouvelle. La 7.2e-2 suivra : journal des ventes, recette, anomalies, perte, vol et remplacement.

- **Portée.** Page `/counter`, administrateur seul, sur le guichet de démonstration de `DEMO-TRANSIT` (H16). Hors `Development` ou sans les clés de simulation, ses routes répondent 404 et l'écran l'explique. Un vrai guichet vend avec son propre logiciel.
- **Opérations.** Émission d'une carte, devis puis vente, renouvellement de profil, coupure du réseau, envoi des ventes et journal signé. Le renouvellement propose le profil actuel de la carte.
- **Devis.** La vente reprend exactement le montant et la fin du devis. Changer de carte, de produit ou de journée efface le devis ; `QUOTE_CHANGED` en demande un nouveau. Rien n'est revendu automatiquement.
- **Réponse perdue.** Le journal est lu juste avant chaque écriture. Si la réponse se perd, l'écran bloque toute écriture et cherche dans le journal une vente plus récente, de même type et sur la même carte. L'UID d'une émission et le `requestId` d'un porteur ou d'un justificatif restent les mêmes au nouvel essai.
- **Limite connue à la livraison, levée ensuite : double vente par le navigateur.** Un navigateur peut renvoyer seul un POST dont la connexion est coupée avant la réponse (constaté avec Chrome) : deux ventes pouvaient être enregistrées pour un seul clic. Voir « Identifiant de demande au guichet de démonstration » ci-dessous.
- **Porteurs.** Recherche, création et ajout d'un justificatif. Seuls les justificatifs valables du bon profil sont proposés. Rectification, retrait, effacement et audit restent hors de l'écran. Les noms et dates de naissance ne sont jamais dans une URL ni dans le stockage du navigateur ; ils sont effacés de l'écran à la fin de la session et en quittant la page.
- **Écart avec le §9 : fréquentation.** Le §9 annonce un écran de fréquentation. Il n'est pas livré : les passages sont bien comptés en base (`EdgeSettlements`, `Validations`), mais aucune route ne fournit ces statistiques. Il faudra d'abord définir les indicateurs et la route, dans un lot séparé.
- **Mutants.** 40 mutants du front tués : devis altéré, gardé ou réutilisé, revente automatique, verrou ignoré, mauvaise vente retrouvée, double vente tue, UID ou `requestId` régénéré, justificatif oublié, expiré ou d'un autre profil, porteur rattaché d'office, nom dans l'URL, données gardées après la session, appel sans administrateur.

**Identifiant de demande au guichet de démonstration (plan validé par le propriétaire le 15 décembre 2026).** Lot séparé, avant la 7.2e-2. Aucune migration ; journal signé et contrat des vrais guichets inchangés.

- **Contrat.** `POST /api/simulator/counter/cards`, `/sales` et `/profile-renewals` exigent un `requestId` (UUID du client) : absent ou vide, `400 invalid_request_id`. Même identifiant et même contenu : `200` avec la vente d'origine et `duplicate: true`, sans lire ni le catalogue ni la carte, donc aussi hors réseau. Même identifiant avec un autre contenu ou pour une autre opération : `409 request_id_conflict`. Un refus n'est pas retenu : la demande est réévaluée.
- **Sous le verrou du guichet.** L'identifiant est cherché et retenu sous le verrou qui sérialise les opérations : des envois simultanés ne vendent qu'une fois.
- **Écran.** Le guichet garde l'identifiant d'une demande tant qu'il n'a pas reçu de réponse : un nouvel essai identique, même après un nouveau devis, ne peut pas doubler une première demande arrivée en retard. L'alerte de double vente est retirée. L'écran Simulateur envoie aussi un identifiant.
- **Alternative écartée : le compteur de la carte.** Comparer le compteur lu au devis refuserait le renvoi, mais avec une erreur alors que la vente est faite ; il refuserait aussi une vente après un simple passage à la borne, et ne couvre pas l'émission.
- **Limites.** Les identifiants sont en mémoire, perdus au redémarrage de l'API comme les cartes virtuelles : une vente ou un renouvellement renvoyé ensuite répond `404 card_not_in_simulator`, mais une émission renvoyée juste après un redémarrage peut être refaite. Le remplacement (`/replacements`) n'a pas d'identifiant : voir « Reprise d'un remplacement interrompu » ci-dessous.
- **Mutants.** 24 mutants tués : identifiant ignoré, facultatif ou vide, contenu ou type d'opération non comparé, contenu non normalisé, UID tiré au sort compté dans le contenu, refus retenu, contrôle retiré ou fait hors du verrou, `duplicate` absent, état d'envoi périmé ; côté front, identifiant absent, régénéré au nouvel essai, jamais clos, clos trop tôt ou gardé après la session.

**Reprise d'un remplacement interrompu (correctif validé par le propriétaire le 15 décembre 2026).** Lot séparé, avant la 7.2e-2. Route du guichet de démonstration seulement : aucune migration, `Janus.Edge.Core` et contrat des vrais guichets inchangés.

- **Défaut constaté par un test.** La route émettait toujours une carte avant de reconstituer. Relancée après une reconstitution refusée, ou après la réception tardive d'un abonnement vendu hors réseau (§6.4), elle répondait `ALREADY_REPLACED` avec l'UID d'une carte jamais émise : la carte de remplacement restait sans l'abonnement payé.
- **Reprise.** La carte déjà émise est trouvée dans le plan de la plateforme, sinon dans le journal du guichet (vente pas encore envoyée). `CompleteReplacement` fait alors seulement ce qui manque : reconstitutions, puis frais. La réponse porte `resumed: true` et l'UID de cette carte. À une première demande dont l'émission est refusée, `newCardUid` est null.
- **Rien à faire.** `200` avec `newCardUid`, `resumed: true` et `outcomes` vide, même si la carte virtuelle a disparu. La carte perdue suffit à rendre la demande idempotente : pas de `requestId`. Deux envois simultanés émettent une seule carte.
- **Autre UID demandé.** `409 replacement_card_mismatch`, avec l'UID de la carte déjà émise : une carte perdue n'a qu'une carte de remplacement.
- **Carte de remplacement perdue à son tour.** Reprendre la première perte, puis la seconde, amène l'abonnement reçu en retard sur la carte que le client a en main, sans anomalie (`SimDemo14`).
- **Limite.** Après un redémarrage de l'API, ou si un autre guichet a émis la carte, la carte virtuelle manque : s'il reste une opération à faire, `404 card_not_in_simulator`. Un vrai guichet a la carte physique en main.
- **À faire dans la 7.2e-2.** La reprise n'a lieu que si l'agent relance. L'écran de perte et de vol signalera donc une carte déjà remplacée à laquelle il manque un abonnement, avec un bouton « Reprendre » : sans cela, personne ne verrait qu'un client ayant payé reste sans abonnement.
- **Mutants.** 16 mutants tués : reprise ignorée, carte cherchée seulement dans le plan ou seulement dans le journal, remplacement d'une autre carte perdue confondu, mauvais UID ou `resumed` faux, UID jamais émis rendu, autre UID accepté ou bon UID refusé, reprise sautée dès que les frais sont payés, carte exigée sans rien à faire, frais ou reconstitution refaits.

**Nouvel ordre des écrans (décision du propriétaire du 21 décembre 2026).** Il remplace le contenu prévu pour la 7.2e-2 : d'abord le **guichet guidé** en deux PR (vendre, puis perte, vol et reprise des remplacements), ensuite le **back-office du responsable** (recette, anomalies), enfin la **connexion et les rôles**. Chaque lot attend l'accord du propriétaire.

**Livraison du guichet guidé, première partie : vendre (plan validé par le propriétaire le 21 décembre 2026).** `/counter` est refait pour un agent non technicien. Aucune migration, aucune route et aucune règle nouvelle ; les protections de la 7.2e-1 contre la double vente sont inchangées.

- **Une question à la fois.** « Que veut le client ? » ouvre trois parcours : nouvelle carte, abonnement, renouvellement du tarif. Le guichet occupe toute la page. Aucun code, ni « profil » ni « porteur » à l'écran : l'agent lit « tarif », « client » et « document ». Le bouton de perte et de vol arrive avec la deuxième partie.
- **Accord avant la carte.** Le devis exact exige une carte existante, et une carte créée ne se défait pas. Avant de la créer, l'écran montre donc les prix de la grille du jour et exige l'accord du client sur l'abonnement choisi. Un autre choix ou un retour redemande l'accord. Si le devis donne ensuite un autre prix, l'écran le signale.
- **Client.** On cherche avant de créer. Une carte civile peut rester sans nom : l'écran le déconseille et affiche son numéro à la fin, car elle ne se retrouve que par lui. Une carte posée sur le lecteur retrouve son client dans le journal du guichet, sinon par `GET /api/cards/{uid}/holder` ; tant qu'il est inconnu, le renouvellement est bloqué.
- **Envoi des ventes.** Il part seul après chaque opération et à l'ouverture de l'écran, puis toutes les 30 secondes sans réseau tant que l'écran est ouvert. Le nombre de ventes en attente reste visible. Quitter l'écran ou fermer l'onglet avec des ventes en attente, ou une opération sans réponse, demande une confirmation. Après un refus de la plateforme, l'envoi s'arrête et l'écran renvoie vers le responsable.
- **Paiement.** Le rendu de monnaie est un calcul à l'écran ; ni la somme donnée ni le mode de paiement ne sont enregistrés. Une vente ne s'annule pas : l'écran le dit avant la validation.
- **Outils de démonstration.** Carte posée sur le lecteur, coupure du réseau, envoi manuel et journal signé sont repliés en bas de page. La coupure simulée ne touche que le guichet : la recherche d'un client répond toujours.
- **Droits à l'écran.** Une seule table (`PermissionService`) associe un rôle à ses actions. Aujourd'hui, seul l'administrateur vend. Elle ne protège rien : la vraie protection sera côté serveur, avec les rôles.
- **Droits prévus (validés le 21 décembre 2026).** *Agent :* créer une carte, vendre, renouveler, chercher ou créer un client, ajouter un document, déclarer une perte ou un vol, remplacer et reprendre, voir le prix de la vente en cours. *Responsable :* en plus, corriger une identité, retirer un document, effacer un client, changer le statut ou le libellé d'une carte, voir la recette, les ventes, les anomalies et l'audit, gérer le référentiel, les équipements et les comptes de sa société. *Administrateur technique :* organisations, supervision et outils de démonstration.
- **À décider avant le lot des rôles.** Ouvrir la déclaration de perte à l'agent (H7 la réserve à l'administrateur), ajouter un rôle Agent absent de l'ADR-007, et enregistrer ou non l'agent d'une vente (elle ne porte que le guichet).
- **Mutants.** 60 mutants du front tués : accord ignoré ou gardé, prix changé tu, envoi non repris ou non répété, vente en attente mal comptée, sortie sans question, double clic, devis gardé, somme insuffisante, client mal rattaché ou gardé, tarif terminé vendu, identifiants régénérés, droit de vendre ignoré.

**Livraison du guichet guidé 1b-1 : refuser la vente sur une carte bloquée (plan validé par le propriétaire le 22 décembre 2026).** Première des deux PR de la 1b ; la seconde (1b-2) suit.

- **État d'une carte.** `CardBlockRules.StateAt` (domaine) dit si une carte est utilisable (`USABLE`), en opposition sans déclaration (`BLOCKED`), déclarée perdue (`LOST`) ou volée (`STOLEN`) à un instant donné. Une déclaration compte dès son heure, même instant compris, comme `OPPOSED_AT_EVENT_TIME` pour les passages. Sinon, le dernier statut écrit dans `CardAuditLogs` à cet instant ou avant décide. Sans historique, la carte est utilisable.
- **Route des guichets.** `POST /api/counters/me/card-checks`, avec l'UID dans le corps, permission `card-check:read` (donnée par le code à tout guichet : aucun réenrôlement). Elle rend `{cardUid, state}` maintenant. Une carte inconnue ou d'une autre organisation répond 404, sans révéler son existence ; le guichet comprend « rien de connu » et laisse vendre (carte émise ici, pas encore envoyée). La borne et l'administrateur n'y ont pas accès.
- **Refus du guichet.** En ligne, le logiciel du guichet lit l'état avant le devis, la vente et le renouvellement, et refuse avant toute écriture : `CARD_DECLARED_LOST` (perdue ou volée : à remplacer) ou `CARD_BLOCKED` (opposition : voir le responsable). Une demande déjà aboutie et renvoyée rend toujours la vente d'origine.
- **Hors réseau.** Le guichet ne peut pas savoir et vend. L'écran l'écrit sur la carte posée : « Hors réseau : le guichet ne peut pas vérifier si cette carte est bloquée. La vente reste possible ; elle sera contrôlée à l'envoi. » Si la lecture de l'état échoue, l'écran fait de même.
- **À l'envoi : `SALE_CARD_BLOCKED`.** Un abonnement ou un renouvellement de profil vendu sur une carte déjà bloquée à l'heure de la vente est enregistré avec cette anomalie (détail `state=LOST`, `STOLEN` ou `BLOCKED`) : l'argent est encaissé, la vente compte dans la recette et la file d'envoi continue. Une vente faite avant la déclaration reste normale, même reçue après ; une opposition levée avant la réception n'efface pas l'anomalie d'une vente faite pendant l'opposition. La reconstitution n'est jamais concernée : elle écrit la carte de remplacement. L'écran affiche le nombre de ventes reçues avec une anomalie : « le responsable la verra ».
- **Migration.** `AddSaleCardBlockedAnomaly` : nouvelle valeur dans `CK_SaleAnomalies_Type`, et index partiel `Sales (OrganizationId, ReplacedCardUid) WHERE ReplacedCardUid IS NOT NULL` pour chercher la carte de remplacement et les frais d'une carte perdue (utile au plan et à la 1b-2). Aucune donnée ni aucun trigger ne change ; droits inchangés.
- **Écran.** Quand une carte est posée, l'écran demande son état au guichet de démonstration (`POST /api/simulator/counter/card-checks`, administrateur ; réponse `{cardUid, state, checked}`). Le guichet hébergé appelle la vraie route avec son jeton. Carte perdue, volée ou bloquée : message en rouge et ventes fermées. L'état est relu quand le réseau change et quand le guichet refuse une vente pour ce motif.
- **Limites.** L'heure de la vente vient de l'horloge du guichet, à la milliseconde : un guichet mal réglé fausse la comparaison, et une vente faite dans la même milliseconde que la déclaration compte comme antérieure. Après un redémarrage de l'API, les cartes virtuelles et les ventes non envoyées du guichet de démonstration sont effacées (K14 ter).
- **Mutants.** 26 mutants C# et 19 mutants du front tués : déclaration ignorée ou comptée après coup, volée dite perdue, historique futur ou ancien, renouvellement non signalé, reconstitution signalée, état jugé à la réception, carte d'une autre organisation, permission absente, guichet ou devis sans contrôle, coupure ignorée, hors réseau pris pour une carte bloquée ou vérifiée, vente ouverte avant la vérification ou sur une carte bloquée, ancien état gardé, relecture oubliée.

**Livraison du guichet guidé 1b-2 : perte, vol et remplacement (plan validé par le propriétaire le 22 décembre 2026).** Seconde PR de la 1b. Aucune migration, aucun droit PostgreSQL nouveau, formats signés inchangés.

- **Emplacement d'une reconstitution.** Celui d'origine s'il est libre sur la carte de remplacement, sinon le premier libre (`SaleRules.ChooseSlot`). Cas visé : le remplacement est terminé, un abonnement est vendu sur la nouvelle carte, puis une vente en retard de l'ancienne carte arrive. Aucun emplacement libre : `CARD_FULL` ; l'écran dit que l'abonnement payé reste dû, et le remplacement reste à terminer.
- **`READY` et `WAITING`.** `ReplacementProgress` (domaine) : `READY` s'il reste un contrat à remettre ou les frais à encaisser, `WAITING` s'il ne manque que des ventes pas encore reçues, rien sinon. `WAITING` ne bloque rien.
- **`REPLACEMENT_INCOMPLETE`.** En ligne, le guichet refuse le devis et la vente d'un abonnement sur une carte de remplacement `READY`, avant toute écriture ; le renouvellement du profil reste permis. Ce que son propre journal contient déjà compte comme fait. Hors réseau, il refuse seulement si la carte a été émise ici sans ses frais, qui sont la dernière étape. `card-checks` rend aussi `replacementOf`, la carte perdue que celle-ci remplace.
- **Liste.** `GET /api/organizations/{code}/replacements/incomplete?after=` (administrateur). Une page parcourt 200 déclarations en un nombre fixe de requêtes, sans charger de plan complet, avec la règle du plan (`ReplacementPlanner`). Elle peut être vide et avoir une suite : le client suit `nextAfter` jusqu'à `null`. L'écran complète la liste avec le journal du guichet.
- **Fiche du client.** `GET …/holders/{id}/cards` rend l'état de chaque carte et sa carte de remplacement. L'écran affiche « Carte bloquée, à remplacer », « Remplacée par la carte n° … » ou « Remplacement à terminer ». Une carte en opposition sans déclaration ne propose rien : le client va voir le responsable.
- **Déclaration.** L'écran envoie d'abord les ventes en attente. Hors réseau, la déclaration reste possible et le remplacement attend que tout soit envoyé, puis le plan est relu. Une carte sans nom se retrouve avec son numéro seulement. La déclaration est définitive : l'écran rappelle la carte et le client, l'écrit en toutes lettres et demande une case cochée. Sans réponse, le même `requestId` est renvoyé.
- **Remplacement.** Le client accepte les frais, l'agent encaisse, puis `POST /counter/replacements`, dont le code de reprise est inchangé. Si la réponse se perd, l'écran bloque les écritures et renvoie la même demande (même carte perdue, même nouvelle carte) : le guichet reprend le remplacement déjà fait, jamais un second. Si un refus arrête le passage avant les frais, l'écran demande de rendre l'argent. Document plus valable : l'écran en demande un autre avant d'émettre ; sans lui, ni carte ni frais.
- **Redémarrage du guichet de démonstration.** Le journal du guichet rend `startedAt`. S'il change alors que des ventes attendaient, l'écran affiche leur nombre et demande de prévenir le responsable.
- **Limites.** L'avertissement de redémarrage ne marche que si l'écran est resté ouvert : rechargé ou ouvert après le redémarrage, il n'a rien à comparer. L'argent encaissé pour des ventes perdues ainsi n'apparaît nulle part. La démonstration ne peut pas terminer un remplacement dont la carte virtuelle a disparu : il reste dans la liste. Une carte perdue n'a qu'une carte de remplacement. `REPLACEMENT_INCOMPLETE` ne regarde que la carte directement remplacée : après deux pertes de suite, un abonnement en retard de la première est signalé par la liste, pas par la carte en main ; la règle du premier emplacement libre permet de le remettre ensuite.
- **Mutants.** 33 mutants C# et 61 mutants du front tués : emplacement d'origine imposé ou ignoré, frais ou abonnement dus oubliés, attente prise pour un reste à faire, journal du guichet ignoré, renouvellement refusé, abonnement permis, liste arrêtée à une page vide, curseur ignoré, autre organisation, contrats de deux cartes mélangés, déclaration sans confirmation, `requestId` changé, seconde carte au lieu d'une reprise, doute levé par une erreur passagère, remplacement avant l'envoi des ventes, plan non relu, accord gardé pour un autre prix, frais redemandés ou non rendus, document périmé accepté, carte bloquée par le responsable proposée, redémarrage non signalé.

**Livraison du lot 2a : fiche carte du responsable (plan validé par le propriétaire le 22 décembre 2026).** Première des deux PR du back-office ; la recette et les anomalies viennent avec la 2b. Aucune migration, aucun droit PostgreSQL nouveau.

- **`organizationCode`.** `GET /api/cards/{uid}` rend la société de la carte. Sans lui, rien ne disait où lire les ventes d'une carte sans nom : `GET /api/cards/{uid}/holder`, qui donne aussi la société, répond `404` pour elle.
- **État réel.** Le statut `Revoked` couvre une carte bloquée et une carte perdue. La fiche demande donc `replacement-plan` : `200`, la carte est déclarée ; `409 card_not_declared`, elle est seulement bloquée. Si la réponse manque, la fiche affiche l'erreur, jamais un état.
- **Déclaration.** Une carte en service ou bloquée se déclare dans la fiche par `loss-declarations`, avec les textes et la case du guichet. Sans réponse, le même `requestId` est renvoyé. `409 card_already_declared` n'est pas une erreur : la fiche est relue et montre l'état. La fiche ne se ferme pas pendant l'envoi.
- **Remplacement.** Il se fait au guichet. La fiche en suit l'étape avec la règle de `ReplacementProgress` et ouvre l'autre carte dans les deux sens ; l'ancienne carte vient de la vente `CARD_ISSUE` de la nouvelle (`replacedCardUid`).
- **Guichet.** Sur une carte bloquée, les trois messages (carte posée, recherche, vente refusée) disent quoi faire si elle est perdue ou volée : le responsable la déclare d'abord, puis elle se remplace au guichet.
- **Séparation.** Dans l'écran, les appels au serveur, les règles, les textes et l'affichage sont dans des fichiers séparés, pour la refonte visuelle à venir.
- **Limites.** Le numéro de carte n'est jamais dans l'adresse de la page : après un rechargement, la fiche est à rouvrir. La liste des cartes ne distingue pas une carte bloquée d'une carte perdue ; la fiche le fait. Seules les ventes reçues sont affichées.
- **Mutants.** 4 mutants C# et 50 mutants du front tués : société figée ou absente, carte perdue lue comme bloquée, erreur prise pour un état, déclaration sans case, case gardée après un changement de motif, `requestId` changé ou partagé entre deux motifs, déclaration faite ailleurs montrée comme une erreur, fiche ou liste non relue, réponse d'une carte quittée, remise en service proposée après une déclaration, étape de remplacement oubliée, ventes perdues à la page suivante, action offerte sans le droit, phrase du guichet absente.

### 10.4 Mise en œuvre du lot 7.3 (décisions R0 à R11, validées par le propriétaire le 12 décembre 2026)

*Modification du 12 décembre 2026 (R0) :* le lot **7.3 passe avant les lots 7.2d et 7.2e** (écrans Angular du référentiel et du guichet), qui suivent. G16 s'applique donc ainsi : les écrans du porte-monnaie sont retirés au 7.3b, avant l'arrivée des écrans du référentiel et du guichet. Le 7.3 est livré en deux PR, pour que chaque fusion laisse un ensemble cohérent : **7.3a** ajoute la borne de démonstration et branche le simulateur Angular et la démonstration dessus, sans rien retirer ; **7.3b** retire le porte-monnaie (routes, données en lecture seule, configuration, métriques, écrans, tests, consignes de contribution du dépôt).

Décisions R1 à R11 (7.3b) : routes retirées sans remplacement (404) ; `PUT /api/cards/{uid}` limité au statut et au libellé d'une carte existante (`400 wallet_removed` pour un solde, `404 card_not_found` pour une création : une carte ne naît que d'une vente `CARD_ISSUE`) ; noms des champs historiques inchangés, montants retirés de la liste des cartes et du tableau de bord ; migration `FreezeLegacyWallet` (déclencheurs, droits, `v_column_updates`) sans rien supprimer ; code d'argent du domaine retiré, formats figés gardés ; `Fare:*` et `AntiPassback:*` ignorées ; trois métriques et le compteur en mémoire retirés ; plus de cartes de démonstration à solde ; consignes de contribution du dépôt réécrites.

**Livraison du 7.3a (décision R8).**

- **Borne de démonstration.** `TERMINAL-DEMO-01`, hébergée par l'API (`DevelopmentTerminalSimulator`), dans les mêmes conditions que le guichet de démonstration (G15, H16 à H18) : `Development` avec `CardSecurity__Mode=Simulation`, sinon la route n'existe pas (404). C'est le logiciel de la borne de `Janus.Edge.Core` (`PassageProcessor`, règle en 6 étapes), avec un SAM logiciel aux clés de test publiques, un journal et un historique des compteurs en mémoire.
- **Route.** `POST /api/simulator/terminal/passages` (administrateur seul), corps `{cardUid, lineId, sectionId, sectionSource?}` : l'UID est dans le corps, jamais dans l'URL ; codes de ligne et de section au format du référentiel ; `sectionSource` GPS par défaut. La réponse donne la décision, le motif, le signal, l'abonnement utilisé (emplacement et vente), la journée de service, la séquence, le compteur de la carte après écriture et la réponse de la plateforme ; **jamais de montant ni de solde**. Une carte que le guichet de démonstration n'a pas émise depuis le démarrage de l'API répond `404 card_not_in_simulator`.
- **Vraie route des lots.** Chaque passage terminé est envoyé aussitôt par `POST /api/terminals/me/validation-batches`, en HTTP local, avec le jeton de la borne (`TerminalAuth__DemoToken`) : la plateforme vérifie le sceau de la carte et enregistre le passage exactement comme celui d'une borne réelle. L'écriture des événements au format du contrat v2 (`EdgeBatchEvents`) et le client HTTP (`HttpEdgePlatform`) sont dans `Janus.Edge.Core/Upload` : ils serviront à la file d'envoi de la borne au lot 6C. Un test vérifie que l'écriture est identique à celle du banc de test (`EdgeBench`).
- **Réseau coupé.** Un passage que la plateforme n'a pas reçu reste en attente (`upload` nul, `unsent` > 0) et part avec le passage suivant, dans l'ordre du journal ; il est perdu si l'API redémarre entre-temps (même limite que la borne jusqu'au lot 6C).
- **Suite de la borne.** Au premier passage, le journal reprend après la dernière séquence reçue par la plateforme pour `TERMINAL-DEMO-01` (`InMemoryEventJournal(lastSequence)`) : ni trou (`TERMINAL_SEQUENCE_GAP`) ni doublon après un redémarrage.
- **Listes appliquées.** En attendant les paquets descendants signés du lot 7.4, la borne hébergée construit ses listes à chaque passage depuis la base : la carte présentée est en opposition si elle est révoquée (une déclaration de perte ou de vol la révoque dans sa transaction, et un trigger interdit de la réactiver) ; les jours fériés sont ceux de l'organisation de la borne ; version des listes 0. Anti-retour de 60 s et âge maximal des listes de 24 h, comme `SubscriptionRuleSettings.Default`, avec la journée de service configurée.
- **Verrous.** Une seule borne : les passages sont sérialisés. Un passage prend le verrou de la borne, puis celui du guichet de démonstration le temps de lire et d'écrire la carte virtuelle ; le guichet ne prend jamais celui de la borne, donc pas d'interblocage. L'envoi du lot se fait hors du verrou du guichet.
- **Front.** L'écran Simulateur utilise la borne de démonstration (session administrateur) : émission d'une carte au guichet de démonstration, avec ou sans l'abonnement `RESEAU-30`, choix de la ligne, de la section et de son origine, écran de la borne sans montant, réponse de la plateforme et journal de la session. Le tableau de bord affiche les derniers passages de la session. L'appel à `POST /api/validations` n'est plus utilisé par le front ; il est retiré au 7.3b avec la route.
- **Démonstration.** `simulator/demo_scenario.py` suit le parcours sans porte-monnaie : vente au guichet, passage accepté et écrit sur la carte, anti-retour, carte sans abonnement, perte déclarée puis carte en opposition, journal des ventes réservé à l'administrateur.
- **Mutants.** 17 mutants tués : route montée hors `Development`, route ouverte aux bornes, passage jamais envoyé, suite de la borne repartie à 0, journal qui ignore la séquence de reprise, listes sans opposition, carte révoquée non opposée, passages en attente perdus sur coupure, écriture confirmée envoyée en `FINAL`, sceau de la carte non envoyé, origine de section par défaut autre que GPS, code de ligne non vérifié, événement « en cours » envoyé, listes périmées, réponse de la plateforme rattachée au mauvais passage ; côté front, ligne et section non normalisées, cartes dans l'ordre d'émission. Un mutant équivalent a fait retirer une condition redondante (déclaration de perte testée en plus du statut révoqué).

**Livraison du 7.3b (décisions R1 à R7, R9 à R11).**

- **Routes (R1).** `POST /api/validations` et `POST /api/cards/{uid}/credits` sont retirées sans remplacement : `404`. Le code de la fonctionnalité de validation en ligne, la politique de débit et la règle de crédit du domaine (`ValidationPolicy.Decide`, `CreditPolicy`, `TransitCard.Debit`, `Credit` et `ApplyMirrorMovement`) sont supprimés ; les formats figés `ValidationPayloadFingerprint` et `LedgerIdempotencyKeys` restent, avec leurs tests de valeurs.
- **Mise à jour d'une carte (R2).** `PUT /api/cards/{uid}` ne change que le statut et le libellé d'une carte existante. Tout champ de solde (`balanceMillimes`, `expectedBalanceMillimes`), même à zéro : `400 wallet_removed`. Carte absente : `404 card_not_found`, sans création. Réponse `{uid, status, label}`, sans solde (choix validé par le propriétaire). L'audit garde ses colonnes de solde, avant et après égaux.
- **Champs historiques (R3).** Les noms ne changent pas : la fiche d'une carte et `GET /api/cards/{uid}/ledger` (administrateur) donnent toujours le solde figé et le journal équilibré. La liste des cartes et le tableau de bord n'ont plus aucun montant ; le tableau de bord n'a plus de recette débitée, de monnaie en circulation ni de conflits.
- **Gel (R4).** Migration `FreezeLegacyWallet`, sans rien supprimer : `trg_freeze_wallet_ledger_insert` (aucune écriture au journal ; mises à jour et suppressions déjà refusées par `trg_protect_wallet_ledger`), `trg_freeze_fare_transactions` et `trg_freeze_fare_transactions_truncate` (aucune écriture ni vidage de `FareTransactions`), `trg_freeze_card_balance` (solde inchangeable, nouvelle carte à solde nul). Ces déclencheurs valent pour tous les rôles, propriétaire compris : ils protègent contre l'erreur et l'accident, pas contre un superutilisateur qui les désactiverait. `janus_runtime` perd `INSERT` sur les deux tables et `UPDATE(BalanceMillimes)`. Le provisionneur et le script d'initialisation partagent une nouvelle liste `v_read_only_tables` (choix validé par le propriétaire) et retirent `Cards.BalanceMillimes` de `v_column_updates` : les mêmes droits sont rejoués à chaque démarrage. Un test, demandé par le propriétaire, relance le provisionneur (redémarrage) sur une base déjà migrée et vérifie que les deux tables restent en lecture seule pour `janus_runtime` (`SEC_LOT7_3B_07`). Un test de migration part d'une base à l'état du 7.2b-2 avec un historique (ouverture, débit, passage), migre, puis vérifie que l'historique est identique ligne à ligne, que l'invariant tient, que chaque écriture du propriétaire est refusée et que l'API le lit ; `Down` puis `Up` retire et remet les déclencheurs.
- **Configuration (R6).** `Fare:*`, `AntiPassback:*` et `RateLimiting:ValidationsPermitLimit` ne sont plus lues ni exigées ; une ancienne valeur, même invalide, n'empêche pas le démarrage. Retirées de `compose.yaml` et de `.env.example`.
- **Métriques (R7).** `janus_validations_total`, `janus_validation_duration_seconds` et `janus_fare_amount_millimes_total` retirées, ainsi que le compteur de conflits en mémoire (risque 9 du README fermé). `verify_metrics.py` exige les séries des ventes et des règlements et refuse celles du porte-monnaie. Le tableau Grafana suit les règlements, les anomalies et les ventes.
- **Démonstration (R9).** Plus de cartes de démonstration à solde ni d'écriture `OPENING_BALANCE` au démarrage en `Development` ; l'ancien simulateur Python de validation en ligne est supprimé. `test_api.py` émet chaque carte par une vente `CARD_ISSUE` signée d'un guichet qu'il enrôle.
- **Front (R10).** Inventaire sans colonne de solde ; fiche de carte avec, pour l'administrateur, le porte-monnaie historique figé et son journal (ou « aucun porte-monnaie ») ; formulaire limité au libellé et au statut ; plus de formulaire de recharge ; tableau de bord sans montant.
- **Consignes (R11).** Consignes de développement réécrites pour le modèle sans porte-monnaie.
- **Mutants.** 19 mutants tués : route de validation remise, route de recharge remise, solde ignoré par le `PUT`, carte absente créée par le `PUT`, écriture au journal par le `PUT`, déclencheur du journal retiré, déclencheur des débits retiré, garde du solde retirée, nouvelle carte à solde accepté, `UPDATE(BalanceMillimes)` rendu par le provisionneur puis par le script, journal rendu insérable par le provisionneur puis par le script, route du journal retirée, tarif de nouveau exigé, cartes de démonstration de nouveau semées, montant rendu au tableau de bord ; côté front, solde réaffiché dans l'inventaire et formulaire qui renvoie un solde dans le `PUT`.
- **Hors du lot.** Les variables `FARE_AMOUNT_MILLIMES` et `ANTIPASSBACK_*` encore définies par la CI étaient ignorées par l'API ; elles ont été retirées de `ci.yml` juste après le lot 7.2d.

### 10.5 Mise en œuvre du lot 6C, partie borne (23 décembre 2026)

Le stockage prévu par l'[ADR-006](ADR-006-validation-autonome.md) §6 (SQLite, WAL, `synchronous=FULL`) est livré dans un projet à part, `Janus.Edge.Storage` : `Janus.Edge.Core` reste sans dépendance native.

- **Contenu.** Journal des passages et file d'envoi, dernier compteur connu de chaque carte, dernières listes signées. Un seul fichier par borne.
- **`batchId`.** L'ADR-006 voulait renvoyer un lot sous le même identifiant après une coupure. Chaque envoi en prend un nouveau, comme au guichet : l'idempotence est déjà portée par chaque événement, et la plateforme répond `DUPLICATE`.
- **Événement « en cours » après une coupure.** Il n'est ni confirmé ni abandonné par supposition, et n'est jamais envoyé : le trou de séquence le signale au responsable.
- **Listes gardées.** Vérifiées à chaque démarrage comme si elles venaient d'arriver. Une horloge de borne revenue dans le passé les fait refuser.
- **Fichier abîmé, d'une autre borne ou déjà ouvert.** Refusé à l'ouverture, jamais recréé en silence.
- **Reste à faire du lot 6C.** Le journal du guichet (K14 bis), et le programme Linux de la borne avec son envoi périodique (attente croissante, `Retry-After`).

## 11. Alternatives écartées

- **Garder le porte-monnaie de l'ADR-009 :** contredit la confirmation de l'encadrant.
- **Titres à unités** (carnets de N voyages) : réintroduisent un décompte sur la carte et la question de sa recharge ; les occasionnels restent au ticket papier.
- **Post-paiement** (facturation des voyages après coup) : demande un compte client, une facturation et un recouvrement, hors périmètre.
- **Vente en ligne avec inscription au prochain passage** (actions de l'ADR-009) : réintroduit les actions en attente, le fichier 05 et la clé d'écriture dans le véhicule, pour un gain faible sur un réseau régional où la vente se fait au guichet.
- **Journée calendaire (minuit)** : coupe un abonnement ou une variante « dimanche » au milieu d'un service de nuit ; écartée au profit d'une journée de service finissant à 3 h.
- **Prix au prorata pour un abonnement tronqué par la fin du profil :** plus juste, mais complique le catalogue pour un cas rare ; plein tarif avec date de fin réelle affichée pour la v1.
- **Plateforme commune à plusieurs sociétés avec répartition des recettes :** non demandée ; un déploiement par société suffit.

## 12. Conséquences

- **Positives :**
  - plus aucun argent sur la carte : une carte perdue, volée ou clonée ne fait perdre que des voyages, jamais de la valeur ;
  - le compte miroir, ses ajustements et le risque n° 13 disparaissent ;
  - la borne ne calcule plus de tarif, la règle tient en 6 étapes ;
  - la carte n'est écrite qu'à deux endroits : au guichet (contrats, profil) et à la borne (passages) ;
  - la mécanique de compteurs du 6A.2 est réutilisée telle quelle.
- **Négatives :**
  - une part importante du code des lots 3 à 6A (porte-monnaie, recharge, débit en ligne, montants du règlement) est retirée ;
  - le guichet hors réseau devient un point de confiance : ses ventes ne sont connues qu'à son retour, d'où le journal signé et `CONTRACT_WITHOUT_SALE` ;
  - la plateforme ne connaît plus de recette par voyage, seulement des ventes et une fréquentation.
- **Décisions encore ouvertes :**
  - ~~format du journal local signé du guichet et du lot de ventes~~ : fermée au lot 7.2a (§10.3, G3) ;
  - ~~délai maximal entre le jour de la vente et le début choisi d'un abonnement~~ : fermée au lot 7.2a, 30 journées (§10.3, G6) ;
  - documentation complète de la DESFire EV3 (accord de confidentialité NXP), toujours à demander au fournisseur.
- **Documentation à mettre à jour lors de l'implémentation :**
  - README : contrats, tableau des risques avec le n° 13, feuille de route ;
  - [REGLES_METIER](../REGLES_METIER.md) : soldes, anti-retour, porte-monnaie, règlement ;
  - [ARCHITECTURE](../ARCHITECTURE.md) : flux de validation et de vente.
