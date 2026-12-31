# ADR-022 — Lecteur de codes QR à la montée

- **Statut :** Proposé le 31 décembre 2026 ; prototype, lecteur et feu simulés. À valider par l'encadrant.
- **Complète :** l'[ADR-017](ADR-017-titre-numerique-et-bus-sans-machine.md) (titre numérique, contrôle par des agents) et l'[ADR-016](ADR-016-programme-de-la-borne.md) (programme de la borne).

## 1. Contexte

Les cartes sans contact sont suspendues à cause de leur prix. Le code QR sert déjà au contrôle par des agents, mais rien n'oblige à montrer son titre en montant. Le client n'a pas encore choisi entre les agents, la validation à la montée, ou les deux. Ce lot prépare la validation à la montée sans rien acheter : la borne lit un code, décide sans réseau et allume un feu vert ou rouge. Le contrôle par des agents ne change pas.

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | La borne applique **la règle du contrôleur**, sans la recopier (`PassInspection`). | Un titre accepté par l'un et refusé par l'autre serait impossible à expliquer. |
| 2 | Un titre accepté est **refusé pendant dix minutes dans le même bus**. | Sans cela, un téléphone tendu par la fenêtre ferait monter tout le monde. Dix minutes séparent déjà deux trajets ([ADR-021](ADR-021-trajets-comptes-par-autocollant.md)). Seul un feu vert compte : un refus ne prolonge pas l'attente. |
| 3 | La réponse est **sur le disque avant le feu**. Si le disque refuse, le feu est rouge. | La mémoire des titres déjà vus survit à une coupure. Sans elle, la décision 2 ne tient plus. |
| 4 | Les clés publiques et les titres bloqués arrivent dans les **listes signées** qui existent déjà. | Un seul document à vérifier, une seule fraîcheur à surveiller. Une borne plus ancienne ignore ces deux champs. |
| 5 | Le **texte du code n'est ni gardé, ni envoyé, ni écrit dans un journal technique**. | Il porte un prénom et une année de naissance, et un titre papier recopié resterait valable. Le numéro du titre suffit. |
| 6 | Un code illisible ou fabriqué est noté **sans identité**. | Un faux ne doit pas désigner une vraie personne. |
| 7 | Le feu ne montre **ni nom ni tarif**. Un titre papier accepté ajoute « regarder la photo ». | Les autres voyageurs voient le feu. Le papier se photocopie : seul un regard sur la photo l'empêche. |
| 8 | Un téléphone laissé devant le lecteur **compte une fois**, même quand son code change. Il est parti après une seconde sans lecture. | Le code se renouvelle toutes les quinze secondes. Un vert suivi d'un rouge ferait descendre un voyageur en règle. |
| 9 | Les codes ont **leur boucle, leur journal et leur route** (`POST /api/terminals/me/pass-passages`). | Un lecteur en panne n'arrête pas l'autre, et la numérotation des cartes reste sans trou. |
| 10 | La plateforme **ne refait pas la décision**. Elle garde tout et marque un titre inconnu, un titre bloqué accepté, ou une heure dans le futur. | Le feu s'est déjà allumé. L'écart doit se voir, pas disparaître. |
| 11 | La borne prévient quand son **horloge s'écarte de plus de vingt secondes**. | Un code vaut 45 secondes : au-delà, elle refuserait de bons téléphones sans que personne comprenne. |

| 12 | La démonstration présente de **vrais titres signés de voyageurs fictifs** : téléphone, papier, capture d'écran, copie, titre modifié. Un voyageur créé par une personne n'y sert jamais. | Montrer la vraie règle, sans jamais déplacer le titre du téléphone de quelqu'un. |
| 13 | Un titre lu par une borne est un **trajet, avec sa propre origine** à côté des cartes et des autocollants. Un autocollant scanné par le même titre à moins de dix minutes, sur la même ligne, ne compte plus. | La borne connaît l'arrêt et les refus, l'autocollant non. Sans cette règle, un voyageur appliqué compterait deux fois. |

## 3. Le lecteur à acheter plus tard

Un lecteur fixe, branché en **USB série**, qui lit un écran à faible lumière comme en plein soleil. **Jamais en mode clavier** : un code préparé pourrait alors taper des commandes sur l'ordinateur du bus. La borne a une prise prévue (`ICodeReader`) ; le pilote est une petite classe.

## 4. Alternatives écartées

| Alternative | Raison |
|---|---|
| Décider sur le serveur | Le bus perd le réseau, et chaque voyageur attendrait |
| Autoriser un second passage avec un avertissement | Personne ne lit un avertissement pendant une montée |
| Partager les titres déjà vus entre les bus | Il faudrait du réseau en permanence. La plateforme peut trouver le partage après coup |
| Un second document signé pour les titres | Deux fraîcheurs, deux pannes possibles, pour les mêmes données |

## 5. Conséquences et limites

- Un feu rouge n'arrête personne. Il faut un conducteur qui le voit, donc une **montée par la porte avant**.
- Deux bus ne se parlent pas : le même téléphone peut servir dans les deux.
- Un titre bloqué passe encore tant que la borne n'a pas reçu ses nouvelles listes : une minute avec du réseau. Le titre d'un téléphone expire en 48 heures ; un papier vaut jusqu'à la fin de l'abonnement.
- Une borne sans réseau depuis plus de 24 heures continue ; ses réponses portent cette mention.
- La recette des titres numériques se partage selon les titres lus **et** les autocollants. Une ligne équipée d'une borne compte mieux qu'une ligne à autocollants : tant que les deux coexistent, sa part est trop forte.
- Restent à faire : le pilote d'un vrai lecteur, un vrai feu, le partage entre bus, les billets à l'unité.
