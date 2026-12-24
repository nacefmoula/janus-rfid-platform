# ADR-014 — Applications mobiles : session liée au téléphone et contrôle sans réseau

- **Statut :** Accepté par le propriétaire le 23 décembre 2026 ([plan mobile](../PLAN_MOBILE.md)), implémenté. Précisé le 24 décembre après quatre relectures internes, par des relecteurs qui n'avaient pas écrit le code (§2.4, 2.5, 2.7 et 4).
- **Complète :** l'[ADR-011](ADR-011-comptes-nominatifs-et-sessions.md) : comptes, rôles, mots de passe et attente après des échecs ne changent pas.

## 1. Contexte

Le contrôleur travaille dans des rames sans réseau, et le voyageur consulte sa carte au téléphone. Le site couvre ces deux rôles, mais il ne lit pas une carte sans contact, ne travaille pas hors ligne et n'a pas de clé propre au téléphone. Deux applications Flutter les remplacent sur téléphone : **Janus Contrôle** et **Janus Voyageur**.

Un téléphone n'est pas un poste de travail : il se perd, il reste connecté longtemps, et ce qu'il envoie peut dater de plusieurs heures.

## 2. Décisions

### 2.1 Une session liée à la clé du téléphone
À la connexion, le téléphone crée une paire de clés ECDSA P-256 dans son coffre matériel (Android Keystore) : la clé privée n'en sort pas. Chaque demande porte le jeton de session **et** une preuve signée par cette clé, au format DPoP ([RFC 9449](https://www.rfc-editor.org/rfc/rfc9449)) : méthode, adresse, heure, identifiant unique et empreinte du jeton. Un jeton volé, dans un journal ou une sauvegarde, ne sert donc à rien sans le téléphone.

Une preuve vaut deux minutes et une seule fois. Une horloge fausse a sa propre réponse (`proof_wrong_time`) : l'application lit l'heure du serveur dans l'en-tête `Date` et recommence, sans toucher à l'horloge du téléphone.

Le serveur garde l'empreinte de la clé avec la session, et la base refuse de la changer ensuite.

### 2.2 Des sessions séparées, une application par rôle
| Client | Rôle admis | Durée | Sans activité |
|---|---|---|---|
| Site (`WEB`) | tous | 10 heures | 30 minutes |
| Janus Contrôle (`CONTROLE`) | contrôleur | 10 heures | pas de limite propre |
| Janus Voyageur (`VOYAGEUR`) | voyageur | 30 jours | pas de limite propre |

La limite d'inactivité n'a pas de sens pour un téléphone hors réseau : il travaille sans que le serveur le voie. Le verrou de l'écran et la durée totale la remplacent ; trente jours est la durée totale à ne pas dépasser, selon la recommandation du niveau AAL1 du [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html). Un jeton du site commence par `js_` et un jeton mobile par `jm_` : l'un ne passe jamais pour l'autre. Un rôle qui n'est pas celui de l'application est refusé (`wrong_application`), mais seulement après le bon mot de passe : avant, la réponse est celle d'un compte inconnu.

### 2.3 Cinq téléphones au plus, visibles et coupés à distance
« Mon compte » montre les appareils connectés, sur le site comme dans les applications, et en déconnecte un immédiatement. Un sixième téléphone prend la place du plus ancien. Changer de mot de passe, désactiver le compte ou suspendre la société coupe aussi les téléphones.

### 2.4 Sans réseau, une carte n'est jamais déclarée « en règle »
Le téléphone ne peut pas connaître les ventes de la dernière heure. Hors réseau, l'application garde seulement la liste des cartes **bloquées** de la société (`GET /api/inspection/blocked-cards` : des numéros, ni nom ni titre) :

- carte de la liste : **refusée** tout de suite ;
- toute autre carte : **à vérifier**. Le contrôle est gardé dans le téléphone, chiffré.

Au retour du réseau, le contrôle part avec son heure réelle (`occurredAt`, 72 heures au plus). Le serveur répond comme à cette heure-là : jour de service, version de la ligne, titre alors en cours. Un titre acheté après le contrôle ne le rend pas valable. `ReceivedAt` garde l'heure d'arrivée : un contrôle envoyé plus tard se distingue toujours d'un contrôle en direct. Rejouer un envoi rend la même ligne, grâce à son identifiant.

Trois garanties complètent cette règle :

- **L'heure ne se règle pas.** Elle vient de la dernière réponse du serveur, à laquelle s'ajoute le temps écoulé depuis l'allumage du téléphone (`CLOCK_BOOTTIME`). Changer l'horloge hors réseau ne change rien. Un contrôle qui n'est pas parti du premier coup porte `deferred` : il ne passe jamais pour un direct, même si les heures sont proches.
- **Rien ne se perd.** Un contrôle est sur le disque avant de partir. Un envoi qui met le serveur en erreur attend son tour sans retenir les autres ; un compte à remettre en ordre garde la file ; un constat retrouve le numéro de son contrôle même après un redémarrage.
- **L'écran n'attend pas le réseau.** Une carte bloquée connue est signalée aussitôt. Sinon, au bout d'une seconde et demie, l'écran dit « à vérifier », et la réponse le corrige si elle arrive.

### 2.5 Bloquer sa carte demande une présence
Dans l'application, déclarer sa carte perdue demande l'empreinte, le visage ou le code du téléphone. Un téléphone laissé déverrouillé ne suffit pas à priver quelqu'un de sa carte. Un téléphone sans code, ou dont le capteur ne répond pas, demande le **mot de passe**, vérifié par le serveur : une personne doit toujours pouvoir bloquer sa carte.

Cette présence est vérifiée **par le téléphone** : le serveur ne la voit pas. Elle protège d'un téléphone prêté ou posé sur une table, pas d'un téléphone dont le système a été modifié. Sans réponse du serveur, l'application ne dit jamais que la carte est bloquée, ni qu'elle ne l'est pas : elle relit la carte, puis dit qu'elle ne sait pas encore.

### 2.6 Un numéro lu n'est pas une carte authentique
Un téléphone lit le numéro de la carte, qui se copie. L'application écrit « numéro reconnu », jamais « carte authentique ». La preuve cryptographique (sceau de la carte, [ADR-010](ADR-010-abonnements-sans-porte-monnaie.md)) demande les clés des cartes dans un lecteur professionnel : elle reste le travail de la borne. Le serveur garde aussi si le numéro a été lu ou **tapé** : un numéro tapé se trompe, et le responsable qui lit un constat doit le savoir.

### 2.7 Ce qui reste dans le téléphone
Tout est chiffré par une clé que le coffre d'Android enveloppe. À la déconnexion, la clé de session est détruite d'abord, puis les documents et les envois terminés ; si rien n'attend, la clé du coffre est changée aussi, et ce qui traînerait dans la mémoire effacée ne se lit plus. Il ne reste que l'identifiant proposé, l'heure du serveur, la langue, le choix d'être prévenu, et les envois en attente : scellés, au nom de leur auteur, 72 heures au plus.

Le téléphone du contrôleur doit avoir un verrou, sinon l'application ne s'ouvre pas ; celui du voyageur reçoit un conseil. Les captures d'écran sont bloquées, une autre application ne peut pas recouvrir les boutons, et une application publiée refuse les réglages d'essai, sauf construite avec `JANUS_TRIAL` : un bandeau « ESSAI » la signale alors sur chaque écran.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Garder le cookie du site dans une vue web | Pas de lecture sans contact fiable, pas de clé matérielle, pas de file d'attente hors ligne |
| Jeton simple (`Bearer`) et jeton de renouvellement | Un jeton copié ouvrirait la session depuis n'importe où ; deux jetons à protéger au lieu d'un |
| JWT d'accès signé par le serveur | Non révocable avant son échéance, alors qu'un téléphone perdu doit être coupé tout de suite |
| Certificat client par téléphone, comme les bornes | Autorité, renouvellement et révocation à gérer pour des milliers de voyageurs ; la preuve DPoP donne la même garantie sans autorité |
| Télécharger tous les titres dans le téléphone du contrôleur | Des milliers de contrats de clients sur un appareil qui se perd, et une réponse fausse dès la première vente suivante |
| Un seul framework web embarqué (Capacitor) | Écarté par le propriétaire au profit de Flutter |

## 4. Conséquences et limites

- Les preuves déjà vues sont en mémoire du serveur. Avec plusieurs instances, une même preuve pourrait servir une fois sur chacune, dans les deux minutes. Les écritures des applications portent leur propre identifiant : les rejouer ne les refait pas.
- Le serveur croit l'heure d'un contrôle différé, dans la limite de 72 heures : un contrôleur malhonnête pourrait l'antidater. `ReceivedAt` et le journal le laissent visible.
- Les envois en attente partent quand l'application est ouverte avec du réseau, pas en arrière-plan : l'écran le dit, avec la limite de 72 heures. Un envoi en arrière-plan demanderait d'ouvrir le coffre et la session sans la personne.
- Les rappels du voyageur sont gardés en clair par Android jusqu'à leur heure : ils ne nomment donc ni l'abonnement, ni le tarif, ni la carte.
- Un téléphone sans coffre matériel protège la clé par le système seulement.
- Le blocage d'une carte atteint un téléphone hors réseau à sa prochaine connexion : la date de la liste est affichée au contrôleur.
