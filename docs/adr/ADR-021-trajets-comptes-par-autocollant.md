# ADR-021 — Trajets comptés par l'autocollant du bus

- **Statut :** Proposé le 26 décembre 2026 ; prototype. À valider par l'encadrant.
- **Complète :** l'[ADR-017](ADR-017-titre-numerique-et-bus-sans-machine.md) (autocollant) et l'[ADR-013](ADR-013-comptabilite-calculee-des-ventes-signees.md) (part des lignes).
- **Complété par :** l'[ADR-022](ADR-022-lecteur-de-codes-a-la-montee.md) (titres lus par une borne, décision 13).

## 1. Contexte

« En direct », « Fréquentation » et « Part des lignes » ne lisaient que les passages de cartes aux bornes. Avec le code QR seul, ces écrans seraient restés vides, alors que les téléphones envoient déjà chaque montée scannée. Mais les deux mesures ne se valent pas : une borne voit presque tout le monde, un scan est volontaire.

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | Un trajet est **une carte acceptée à une borne ou un autocollant scanné**. Un contrôle n'en est jamais un. | Le voyageur contrôlé a peut-être déjà scanné : l'ajouter le compterait deux fois. |
| 2 | Un scan à moins de **dix minutes** du précédent, avec le même titre dans le même bus, ne compte pas. | Un double geste, ou une suite de gestes, n'est pas un second trajet. Les scans restent tous en base ; c'est la lecture qui choisit, donc la règle peut changer sans rien perdre. |
| 3 | Un scan compte si le titre **couvrait la journée** (dates, dimanches et jours fériés) et n'était pas bloqué. La ligne, elle, n'est pas vérifiée. | Le téléphone peut envoyer n'importe quoi. Mais une personne montée sur la mauvaise ligne a bien voyagé : c'est au contrôleur de le dire. |
| 4 | L'**origine** reste visible : cartes aux bornes ou autocollants. La part des refus se lit sur les cartes seules. | Un autocollant ne refuse jamais ; le mélanger ferait baisser la part des refus sans raison. |
| 5 | Quand les deux sont présents, la **comparaison** à une autre période porte sur les bornes seules. | De nouveaux autocollants ne sont pas de nouveaux voyageurs : la hausse serait fausse. |
| 6 | L'arrêt et la position du bus **ne sont pas devinés**. Un bus sans ligne donne un trajet sans ligne. | L'autocollant connaît le bus, rien d'autre. Un chiffre inventé ne se distinguerait plus d'un vrai. |
| 7 | Les chiffres ne sont **pas corrigés**. À côté, l'écran dit combien de voyageurs contrôlés avaient scanné, à partir de 30 contrôles. | C'est la seule mesure indépendante du nombre de scans qui manquent. Avec peu de contrôles, elle tromperait. |
| 8 | La recette se partage en **deux parts séparées** : celle des cartes suit les bornes, celle des titres numériques suit les scans. | Dans un seul partage, une ligne équipée d'une borne prendrait l'argent d'une ligne à autocollants, parce qu'elle compte mieux et non parce qu'elle transporte plus. |
| 9 | L'écran ne montre **aucun numéro de titre**. | Quatre caractères répétés d'un bus à l'autre suivraient une personne. |

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Multiplier les scans par la part trouvée au contrôle | Les contrôles ne sont pas tirés au hasard : ils visent certaines lignes et certaines heures. Le résultat aurait l'air exact sans l'être |
| Demander sa ligne et son arrêt au voyageur | Un geste de plus à chaque montée : il ne scannerait plus |
| Localiser le téléphone au moment du scan | Une donnée personnelle de déplacement, disproportionnée pour compter |

## 4. Conséquences et limites

- Le nombre de scans est un **minimum**. Un titre papier ne scanne jamais.
- La part donnée par les contrôles compte une personne une fois par jour et par ligne. « Avait scanné » veut dire un scan de ce titre dans les trois heures avant le contrôle, dans n'importe quel bus : elle est donc plutôt flatteuse.
- La part des lignes suppose que les voyageurs scannent autant sur toutes les lignes. Elle sert au pilotage interne, **jamais à payer un exploitant** : un téléphone modifié peut mentir.
- La ligne d'une montée est celle du bus **à la réception**. Un bus changé de ligne avant l'envoi compte pour la nouvelle.
- Un bus à autocollant n'apparaît pas sur la carte de la ville, et « Affluence » ne montre que les bornes.
- Un titre bloqué après coup garde ses trajets d'avant.
