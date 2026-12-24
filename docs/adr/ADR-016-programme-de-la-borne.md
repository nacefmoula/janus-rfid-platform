# ADR-016 : programme de la borne et matériel interchangeable

- **Statut :** accepté le 24 décembre 2026, implémenté.
- **Portée :** `src/Janus.Edge.Terminal`, `src/Janus.Edge.PcSc`, `deploy/borne`.
- **Complète :** l'ADR-006 (§6, composant borne), l'ADR-010 (règle en six étapes) et l'ADR-012 (identité). Guide d'installation : [MISE_EN_SERVICE_BORNE.md](../MISE_EN_SERVICE_BORNE.md).

## 1. Contexte

Le cœur de la borne existait (`Janus.Edge.Core`, `Janus.Edge.Storage`), mais seule l'API le faisait tourner, pour la démonstration. Le jour où un ordinateur de bus arrive, il faut un programme à installer. Et tant qu'il n'arrive pas, ce programme doit pouvoir être essayé en entier.

## 2. Décisions

**2.1 Un seul programme, un matériel choisi dans les réglages.** Décision, journal, envoi, identifiants et surveillance sont les mêmes pour une borne simulée et pour une vraie. Ce qui change tient dans une interface, `ITerminalHardware` : le lecteur, le module de sécurité et le signal.

| `Hardware` | Lecteur | Carte et module de sécurité | Usage |
|---|---|---|---|
| `Simulated` | la commande `tap` | simulés | développement, CI |
| `SimulatedCards` | **un vrai lecteur PC/SC** | simulés : toute carte sans contact joue la carte virtuelle du même numéro | montrer et essayer le matériel dès qu'il arrive |
| *(à venir)* | lecteur et module réels | vraies cartes DESFire EV3 | exploitation |

**2.2 Une borne simulée ne démarre pas en production.** Un numéro de carte se copie : il n'ouvre jamais un vrai bus. Pour un essai, il faut déclarer la borne en `Development` ; une plateforme de production ne lui donne alors aucune carte simulée.

**2.3 Trois boucles qui ne s'attendent pas.** *Passages* : lit le champ toutes les 50 ms. Avec de vraies cartes, elle ne touchera jamais le réseau ; en simulation seulement, elle demande à la plateforme la copie de la carte, 2 s au plus. *Échanges* : renouvellement, listes et envoi, chaque minute, ou deux secondes après un passage ; une étape ratée ne retient pas les autres. *État* : écrit l'état et nourrit le chien de garde, seulement si la première tourne.

**2.4 Chaque panne a sa réponse.**

| Panne | Réponse |
|---|---|
| Plateforme injoignable | Les passages continuent ; nouvel essai de 5 s à 5 min, avec une part de hasard pour que la flotte ne revienne pas à la même seconde |
| Programme tué net | Reprise de l'identité, des listes et du journal gardés sur le disque |
| Disque plein ou en lecture seule | Borne en défaut : un passage qui ne peut pas être écrit n'est pas accepté. Elle reprend à la première écriture réussie |
| Disque remplacé, même borne | L'enrôlement rend le dernier numéro de passage connu de la plateforme : la suite saute un numéro, et le trou signale que des passages ont pu être perdus avec l'ancien disque |
| Lecteur débranché | Borne en défaut, reprise seule dès qu'il répond |
| Programme bloqué | Redémarré par systemd (chien de garde de 60 s) |
| Carte qui fait échouer un traitement | Carte refusée, la suivante passe |
| Passage que la plateforme ne sait pas lire | Isolé, et déclaré perdu seulement si d'autres passent dans le même envoi : une panne qui refuse tout ne vide jamais la file |
| Envoi coupé en route | Le suivant est deux fois plus petit, jusqu'à dix passages, et ne regrossit qu'après cinq succès : une liaison lente vide la file |
| Renouvellement raté | Les identifiants en cours valent encore un tiers de leur vie ; nouvel essai de 1 min à 1 h |
| Réglages faux | Message en français, code 78 : systemd ne relance pas en boucle |

**2.5 Aucun port ouvert.** L'état est un fichier, lu par `janus-terminal status`. La position du véhicule est un fichier aussi, écrit par le logiciel de bord dans son propre dossier et lu à part : ni un lien, ni un fichier démesuré, ni un canal bloqué ne ralentit un passage. Une borne ne se joint pas : elle appelle.

**2.6 Un service, pas un conteneur.** L'archive contient le programme avec .NET, pour `x64` et `arm64`. systemd l'enferme : compte sans droits, système en lecture seule, aucun périphérique direct, appels système filtrés.

**2.7 Une bibliothèque PC/SC entretenue** (`PCSC`, licence BSD-2) plutôt que des appels natifs écrits ici. Les différences entre Linux et Windows y sont déjà traitées.

## 3. Écarté

- **Finir le pilote DESFire sans carte.** Le canal chiffré avec la carte est documenté publiquement, mais pas le calcul exact du sceau de transaction de l'EV3, donné par NXP sous accord de confidentialité. Un pilote écrit contre notre propre émulateur confirmerait nos erreurs. Il s'écrira face au matériel, avec le kit de conformité pour juge.
- **Une interface réseau locale** pour l'état ou les commandes : une surface d'attaque de plus dans chaque bus.
- **Docker sur la borne** : un moteur à entretenir pour un seul programme.

## 4. Conséquences

- La CI installe l'archive livrée sur une machine Linux et déroule la vie d'une borne : clé refusée, mise en service par TLS mutuel, passages, réseau coupé, programme tué, retour. Un service PC/SC réel avec un lecteur virtuel éprouve la lecture d'une carte.
- `POST /api/terminals/me/simulated-card` donne à une borne simulée la copie d'une carte de démonstration. La route n'existe qu'en développement avec les clés de test.
- **Limites.** Aucune vraie carte n'a été lue. Le signal est une ligne de journal : voyants et son dépendent du matériel choisi. La coupure de courant est simulée (programme tué, fichier tronqué) ; elle reste à essayer sur l'ordinateur et le disque d'un bus. La CI n'exécute que l'archive `x64` ; l'archive `arm64` est construite mais pas encore essayée. La clé privée est un fichier lisible par le seul compte de la borne ; sur du matériel qui en a un, elle ira dans un module de sécurité (TPM ou SAM).
