# ADR-020 — Titre numérique vendu au guichet

- **Statut :** Proposé le 25 décembre 2026 ; prototype. À valider par l'encadrant.
- **Complète :** l'[ADR-017](ADR-017-titre-numerique-et-bus-sans-machine.md) (titre), l'[ADR-018](ADR-018-abonnement-en-ligne-et-paiement.md) (dossier) et l'[ADR-013](ADR-013-comptabilite-calculee-des-ventes-signees.md) (comptes).

## 1. Contexte

Le projet s'oriente vers le code QR seul, sans carte. Or un agent de guichet ne savait vendre que des cartes : une personne sans Internet, sans carte bancaire ou sans téléphone Android n'avait aucun moyen d'obtenir un titre. Trois besoins : vendre à la personne présente, encaisser une demande faite en ligne, et compter cet argent avec le reste de la caisse.

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | **Le même dossier qu'en ligne**, préparé par l'agent. | Une seule règle pour le tarif, la photo, les dates et le prix. Un dossier commencé chez soi se termine au guichet. |
| 2 | L'agent **voit** le document et recopie sa référence. Aucune image. Une image envoyée en ligne ne suffit pas à la caisse. | La personne est là avec l'original : une copie ne servirait à rien, et serait une donnée à protéger. Sans document vu, personne ne répondrait du tarif réduit. |
| 3 | La photo passe par la **même analyse**. Une photo douteuse se garde si l'agent reconnaît la personne ; une photo refusée se refait, sans limite d'essais. | Le contrôleur ne verra que cette photo. Le guichet reçoit justement ceux que l'analyse a refusés en ligne. |
| 4 | **Accord, titre et encaissement dans une seule transaction.** | Aucun titre sans encaissement enregistré, ni l'inverse, même si le réseau coupe. Quand la réponse se perd, la page bloque et renvoie la même demande : la vente déjà faite revient, elle ne se refait pas. |
| 5 | La demande porte ce que l'agent a **sous les yeux** : prix, abonnement, premier jour, photo. Le dossier est relu juste avant de demander l'argent. | Le voyageur peut changer son dossier de chez lui, et la grille peut changer. Si quelque chose diffère, rien n'est vendu. |
| 6 | La vente est rattachée à une **caisse ouverte**, sous le même verrou que sa clôture. | La clôture compte exactement ce qui a été vendu. Aucune vente ne tombe entre deux caisses. |
| 7 | La vente est écrite par le **serveur**, dans une table en ajout seul, et non dans le journal signé du guichet de cartes. | La clé qui signe les titres ne quitte pas le serveur : il doit être joint de toute façon. Un second journal signé n'apporterait rien. |
| 8 | Une demande **envoyée** en ligne se décide d'abord dans « Demandes en ligne ». | Ses images attendent un examen ; la caisse ne le remplace pas. |
| 9 | Au renouvellement, la photo du titre précédent se reprend, deux ans au plus. | Un abonné mensuel ne se fait pas photographier douze fois par an ; une photo trop vieille ne ressemble plus. |
| 10 | Le titre est remis sur **papier** avec la photo, ou sur le **téléphone** en donnant un accès. | Personne n'est exclu. |

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Vendre hors réseau et envoyer plus tard | Il faudrait mettre la clé d'émission des titres dans chaque guichet : volée, elle fabriquerait des titres pour tout le réseau |
| Vente signée par le guichet, comme pour les cartes | Deux journaux pour la même vente, et un logiciel à installer sur chaque poste |
| Encaisser d'abord, compléter le dossier après | Des titres sans photo, ou des remboursements |

## 4. Conséquences et limites

- **Sans réseau, le guichet ne vend pas de titre.**
- L'agent encaisse, puis valide. Un refus à ce moment est rare, puisque le dossier vient d'être relu, mais possible : l'agent rend alors les espèces, ou annule sur son terminal de paiement. Janus n'a rien enregistré.
- Une vente validée ne s'annule pas. Pour une erreur, un agent bloque le titre ; rendre l'argent se fait à part et n'a pas encore d'écriture.
- Le même agent vérifie le document, prend la photo et encaisse, comme pour les cartes. Chaque geste garde son nom, la photo comprise ; le comptable compte la caisse.
- La preuve de ces ventes est la table en ajout seul du serveur, protégée par des déclencheurs. Elle est moins forte qu'une ligne signée ailleurs : celui qui administre la base peut lever la protection.
- Si la personne paie au guichet alors qu'une page de paiement est restée ouverte chez elle, un paiement en ligne tardif est marqué « à rembourser ».
- Les montées des titres numériques sont comptées à part des cartes : voir l'[ADR-021](ADR-021-trajets-comptes-par-autocollant.md).
