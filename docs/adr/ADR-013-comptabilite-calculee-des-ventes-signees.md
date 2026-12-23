# ADR-013 — Comptabilité calculée des ventes signées

- **Statut :** Accepté par le propriétaire le 22 décembre 2026 (refonte complète, [plan](../PLAN_REFONTE.md) lots R6 et R7), implémenté.
- **Complète :** l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md) (vente au guichet, journal signé). Le journal du porte-monnaie ([ADR-003](ADR-003-journal-comptable-append-only.md)) reste figé et n'est pas repris ici.

## 1. Contexte

La plateforme prouvait chaque vente (ligne signée et chaînée par le guichet), mais la société tenait ses caisses, sa banque et ses écritures ailleurs. Deux risques : un écart de caisse que personne ne voit, et des chiffres recopiés à la main qui ne se rattachent plus à une vente.

## 2. Décisions

### 2.1 Une seule source : la vente signée
Aucun montant n'est saisi deux fois. Recette, étalement, répartition, compensation et écritures se calculent à partir de `Sales`. Le moyen de paiement (espèces ou carte bancaire) vit dans une table à part (`SalePayments`) : le format `JANUS-SALE/1` ne change pas d'un octet.

### 2.2 Caisse comptée à l'aveugle
L'agent compte ses billets, ses pièces et le total de son terminal de paiement **avant** de voir ce qui était attendu. La fermeture enregistre les deux et ne se modifie plus. Les fermetures d'un guichet couvrent ses numéros de vente sans trou ni recouvrement. Un écart reste visible ; le comptable le valide avec une explication obligatoire.

### 2.3 De la caisse à la banque
Caisses validées → remise en banque → ligne du relevé importé → rapprochement. Une remise contient des caisses entières ; les paiements par carte se rapprochent par journée. Un écart demande une explication. Un rapprochement se défait avec un motif, sauf dans un mois fermé.

### 2.4 Un abonnement se gagne jour après jour
L'argent encaissé pour 30 jours n'est pas gagné le jour de la vente. Il est étalé du premier au dernier jour du titre ; le cumul est arrondi au millime inférieur et la dernière journée reçoit le reste. Les frais de carte sont gagnés tout de suite.

### 2.5 Partages exacts
Tout partage d'un montant entier se fait au plus fort reste : la somme des parts est toujours égale au total. La recette gagnée du mois est répartie entre les lignes selon le nombre de passages acceptés du mois, tous titres confondus.

### 2.6 Écritures équilibrées par construction
Trois journaux : ventes (`VT`), banque (`BQ`), opérations diverses (`OD`). Chaque opération débite et crédite le même montant. Les numéros de compte et le taux de TVA sont des réglages versionnés de la société ; les valeurs proposées (531, 532, 541, 706…, TVA à 7 %) sont des points de départ, à valider par son comptable.

### 2.7 Un mois fermé ne change plus
La fermeture demande : mois terminé, mois précédent fermé, aucune vente sans caisse, aucune caisse ouverte ni à valider. Les écritures sont alors enregistrées, avec une empreinte chaînée à celle du mois précédent. Une vente reçue ensuite, même datée du mois fermé, va dans le premier mois ouvert : rien n'est oublié et rien ne change en silence.

### 2.8 La preuve se refait à la demande
Le comptable peut faire relire le journal d'un guichet : chaque ligne est recalculée, sa signature vérifiée et son lien avec la précédente comparé. La base n'est pas crue sur parole.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Ajouter le moyen de paiement à la ligne signée | Nouveau format de journal à faire coexister avec l'ancien pour une information que l'agent peut corriger jusqu'à la fermeture |
| Montrer le montant attendu à l'agent | Un écart se corrige alors de sa poche ou se cache, au lieu d'être vu |
| Écritures saisies ou modifiables | Le lien avec la vente se perd ; une correction passe par une nouvelle opération |
| Répartir entre lignes selon la distance ou un sondage | Donnée absente du système ; le nombre de passages est prouvé |

## 4. Conséquences et limites

- L'export (`entries.csv`) s'importe dans un logiciel comptable ; Janus ne le remplace pas (pas de bilan, d'achats ni de paie).
- Un seul taux de TVA par mois.
- Une vente sans moyen de paiement connu compte en espèces : l'agent en répond.
- Si le comptable recompte une caisse, seul le total est gardé, pas le détail des coupures.
- La compensation montre un manque à gagner (prix plein moins prix payé, titres avec justificatif seulement). Le taux remboursé par l'État n'est pas dans l'application.

## 5. Vérification

`AccountingRulesTests` et `TillAndFieldRulesTests` (étalement, partages, écritures équilibrées, empreinte, comptage), `BackOfficeTests` (caisses, banque, mois, droits, sur PostgreSQL), et recoupement direct en base dans le [rapport de vérification](../RAPPORT_VERIFICATION.md).
