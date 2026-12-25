# ADR-017 — Titre numérique : QR dynamique, contrôle hors ligne et bus sans machine

- **Statut :** Proposé le 25 décembre 2026 ; prototype en simulation. À valider par l'encadrant avant toute mise en service.
- **Remplace :** dans l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md), la phrase « uniquement des abonnements écrits sur la carte ». L'abonnement devient le droit ; la carte, le téléphone et le papier en sont trois supports.
- **Précise :** l'[ADR-014](ADR-014-applications-mobiles.md) §2.4 : un titre numérique, lui, se vérifie sans réseau, parce qu'il porte sa propre preuve.
- **Voir aussi :** [ADR-018](ADR-018-abonnement-en-ligne-et-paiement.md) (vente en ligne), [ADR-019](ADR-019-photo-et-justificatifs.md) (photo et justificatifs).

## 1. Contexte

La carte DESFire EV3 donne la meilleure preuve, mais elle coûte cher à deux endroits : la carte de chaque voyageur, et la machine de chaque bus (lecteur, module SAM, ordinateur, alimentation, réseau). L'investisseur demande une solution moins chère. Beaucoup de voyageurs ont déjà un téléphone, et chaque contrôleur en a un.

Un QR fixe ne suffit pas : une capture d'écran le copie. Les réseaux allemands ont eu ce problème et lient maintenant le code au téléphone, avec un élément qui change toutes les 15 à 30 secondes, même sans réseau (Motics).

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | **Deux signatures.** Le serveur signe le titre (qui, quoi, jusqu'à quand, quel téléphone). Le téléphone signe l'heure, toutes les 15 secondes. | Le titre ne se fabrique pas ; le code ne se copie pas. L'une sans l'autre laisse un des deux passer. |
| 2 | La clé du téléphone est celle de l'ADR-014 (Android Keystore). | Elle ne sort jamais de l'appareil, et le serveur la connaît déjà. |
| 3 | Un code vaut **45 secondes** autour de l'heure du contrôleur. | 15 s de renouvellement, plus le temps de viser et un petit écart d'horloge. Une capture envoyée à un ami est presque toujours périmée. |
| 4 | Le titre gardé dans le téléphone vaut **48 heures**, puis se renouvelle seul dès qu'il y a du réseau. | Plus court, un voyageur sans Internet serait bloqué. Plus long, un titre bloqué servirait trop longtemps loin du réseau. Réglable de 1 à 72 heures. |
| 5 | **Un seul téléphone à la fois**, trois changements au plus en 30 jours. L'ancien titre entre dans la liste des titres bloqués. | Sinon un abonnement servirait à toute une famille. |
| 5 bis | Un titre retiré d'un téléphone, ou passé à un autre, **n'y revient jamais seul**. Retirer le titre depuis le site déconnecte aussi ce téléphone. | Sinon un téléphone volé le reprendrait à la première connexion. |
| 6 | Le contrôleur vérifie **sans réseau** : il a les clés publiques, les jours fériés et la liste des titres bloqués. | Une clé publique ne permet pas de fabriquer un titre : la perdre avec un téléphone n'a pas de conséquence. |
| 7 | Le QR ne contient que le prénom, l'initiale du nom et l'année de naissance. Jamais le motif d'une gratuité. | N'importe qui peut lire un QR. « Gratuité » ne doit pas révéler un handicap. |
| 8 | L'**autocollant du bus** porte un numéro, sans signature ni adresse Internet. | Il sert à compter, pas à autoriser. Un faux autocollant fausse une statistique ; il n'ouvre aucun droit et n'emmène vers aucun site. |
| 9 | Les montées sont gardées dans le téléphone et partent avec le réseau. | Le bus n'a besoin ni d'électricité, ni de carte SIM, ni d'entretien. |
| 10 | **Papier pour qui n'a pas de téléphone** : le même titre signé, imprimé avec la photo. | Personne n'est exclu. Il se photocopie : c'est la photo qui protège, et l'écran du contrôleur le dit. |
| 11 | La carte DESFire et la borne restent en place, en option. | Une ligne très chargée ou une station avec portillon en a encore besoin. |
| 12 | La clé qui signe les titres ne sert à rien d'autre et reste dans un fichier que seul le serveur lit. | En Allemagne, une clé d'émission volée a permis des dizaines de milliers de faux billets. C'est le point le plus sensible du système. Elle se remplace sans coupure : l'ancienne clé publique reste acceptée à côté de la nouvelle, le temps que les téléphones renouvellent leur titre. |

### 2.1 Contenu du code
Texte séparé par `|` : version, société, identifiant du support, numéro du titre, type (`M` téléphone, `P` papier), famille du tarif, jours couverts, premier et dernier jour, fin de validité du support, prénom et initiale, année de naissance, périmètre, clé du téléphone, signature du serveur. Le téléphone ajoute l'heure et sa signature. Le tout tient dans un QR lisible par un téléphone ordinaire.

### 2.2 Règle du contrôle, dans cet ordre
Format, société, signature du serveur, support bloqué, support périmé, signature du téléphone et heure (téléphone seulement), dates en journées de service, dimanches et jours fériés, ligne et section. La même règle est écrite en C# et en Dart ; un fichier d'exemples commun vérifie qu'elles répondent pareil.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| QR fixe | Une capture d'écran suffit à le copier |
| Vérification en ligne seulement | Elle tombe avec le réseau, donc là où on contrôle |
| Carte bancaire sans contact | Une machine par bus, et beaucoup de voyageurs sans compte bancaire |
| Détection Bluetooth automatique | Jugée encore trop peu fiable par l'UITP pour un usage commercial |
| Reconnaissance du visage | Donnée très sensible et caméras coûteuses ; disproportionné pour un abonnement de bus |
| Puce NFC signée dans le bus | Bonne évolution, si l'on veut prouver la présence : à étudier après le prototype |

## 4. Conséquences et limites

- **Rien n'empêche de monter sans titre.** Le système repose sur des contrôles. C'était déjà vrai avec une borne sans portillon.
- Un partage d'écran en direct entre deux téléphones peut passer pendant 45 secondes. Le contrôleur voit alors deux fois le même titre : son application le signale. Le serveur signale aussi un titre vu sur deux lignes en moins de dix minutes.
- Se déconnecter de l'application détruit la clé du téléphone : se reconnecter compte comme un changement. Quatre déconnexions en trente jours obligent à passer au guichet, qui imprime le titre.
- Un téléphone déchargé ne montre rien, comme une carte oubliée.
- Un titre bloqué reste valable pour un contrôleur dont la liste est ancienne, 48 heures au plus : un titre sur téléphone se périme seul, et une feuille imprimée passe « à vérifier » quand la liste a plus de deux jours.
- Un téléphone modifié peut mentir sur ses montées : ces chiffres servent à dimensionner les lignes, jamais à payer quelqu'un.
- L'application du voyageur n'existe que sur Android. Sur iPhone : achat sur le site et titre papier.

## 5. Sources
- eTicket Deutschland : [UIC, VDV et Motics](https://www.eticket-deutschland.de/en/magazine/how-do-uic-and-vdv-barcodes-and-motics-differ/)
- UITP, septembre 2026 : [Ticketing and payments](https://www.uitp.org/wp-content/uploads/sites/7/2026/09/20260916_Ticketing-Payments_WEB.pdf)
- heise : [fraude au Deutschlandticket](https://www.heise.de/en/news/39C3-How-fraudsters-defrauded-the-Deutschlandticket-of-millions-11125241.html)
- Alipay : [paiement hors ligne dans les bus](https://docs.alipayplus.com/alipayplus/alipayplus/public_transport/product_introduction)
