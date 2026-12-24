# Janus : rapport de vérification de la refonte

> **Date :** 22 et 23 décembre 2026. **Objet :** l'application complète après la refonte ([plan](PLAN_REFONTE.md), lots R1 à R10).
> **Méthode :** trois passes : deux menées à part du développement, sur une pile locale neuve et sur la pile de production, puis une troisième depuis une copie neuve du dépôt, en suivant le README. Chaque défaut est corrigé, puis les contrôles sont relancés.
> **Résultat :** aucun défaut critique ou élevé. 24 défauts moyens ou faibles trouvés, **24 corrigés, 0 ouvert**.

## 1. Ce qui a été contrôlé

| Domaine | Étendue |
|---|---|
| Parcours | Les six rôles de bout en bout, dans un navigateur, sur ordinateur (1440 px) et téléphone (390 px), chaque opération comparée à la base |
| Droits | 47 routes de lecture × 6 rôles et sans identité ; frontière entre deux sociétés ; droits PostgreSQL de l'API |
| Attaques | Sessions, requêtes forgées, fixation, énumération, essais répétés, codes à usage unique, script injecté dans dix champs libres, redirection ouverte, requêtes HTTP ambiguës, en-tête de certificat falsifié |
| Transport | TLS, certificat client absent, volé, expiré, d'un autre équipement ; base en clair ; listes signées ; sauvegarde altérée |
| Cas aberrants | Environ 11 000 requêtes mal formées sur toutes les routes ; 18 fichiers de relevé bancaire ; double clic sur chaque bouton d'argent ; deux onglets ; retour et rechargement en pleine vente |
| Pannes et charge | Base et API redémarrées sous trafic ; 50 appels simultanés sur les statistiques |
| Exactitude | Recette, TVA, étalement, répartition et écritures recalculées à part |

## 2. Défauts trouvés et corrigés

| N° | Gravité | Défaut | Correction | Preuve |
|:-:|:-:|---|---|---|
| 1 | Moyen | Les routes des équipements répondaient sur l'entrée du site si l'adresse changeait de casse (`/api/Terminals/me/…`) | Règle de nginx sans distinction de casse | `test_transport_security.py` (test 16) |
| 2 | Moyen | Erreur 500 sur les statistiques à forte charge : mémoire partagée de PostgreSQL épuisée | 256 Mio de mémoire partagée, pas de calcul parallèle dans une requête, base saturée annoncée par `503 database_busy` | Charge rejouée : aucune erreur 500 |
| 3 | Moyen | Un paiement par carte pas encore enregistré était oublié si la page était rechargée : faux écart de caisse | Numéros de vente gardés sur le poste et renvoyés au chargement | `counter-till.spec.ts` |
| 4 | Moyen | On pouvait vendre avec une caisse fermée : la vente gonflait la caisse suivante | L'accueil du guichet demande d'ouvrir la caisse ; seule la déclaration de perte reste possible | `counter-till.spec.ts` |
| 5 | Moyen | Deux clics à moins de 20 ms sautaient une étape : l'écran annonçait une carte bloquée qui ne l'était pas | Une étape ne se valide qu'une fois | `counter-till.spec.ts` |
| 6 | Moyen | Un relevé bancaire en Windows-1252 donnait des libellés illisibles, sans retour possible | UTF-8, UTF-16 ou Windows-1252 reconnu à la lecture | `bank.component.spec.ts` |
| 7 | Moyen | L'écran Lignes dépassait la largeur d'un téléphone | Grille et onglets adaptés | Contrôle automatique des 38 écrans à 390 et 1440 px |
| 8 | Faible | Erreur 500 sur le mois `0001-01` | Mois acceptés de 2000 à 2199, sinon 400 | `MalformedInputTests` |
| 9 | Faible | Erreur 500 sur une journée `9999-12-31` | Journées acceptées de 1900 à 2199, sinon 400 | `MalformedInputTests` |
| 10 | Faible | Erreur 500 sur un caractère nul dans un nom de société | Texte refusé à la lecture du JSON (400) | `MalformedInputTests` |
| 11 | Faible | Même défaut dans le motif d'une nouvelle clé d'équipement | Même correction | `MalformedInputTests` |
| 12 | Faible | Même défaut dans le numéro de carte donné par un voyageur | Même correction | `MalformedInputTests` |
| 13 | Faible | Deuxième onglet : le formulaire de caisse restait affiché après une fermeture faite ailleurs | État relu dès que le serveur refuse | `counter-till.spec.ts` |
| 14 | Faible | Import refusé pour un jour futur sans dire quelle ligne | Le message nomme la ligne et la raison | `bank.component.spec.ts` |
| 15 | Faible | « password12345678 » accepté comme mot de passe | Mots courants et suites ne comptent plus dans la longueur | `AccountRulesTests` |
| 16 | Faible | Un mot sans fin coupait les messages et les tableaux | Retour à la ligne forcé dans tout texte libre | Contrôle automatique des écrans |
| 17 | Faible | Texte secondaire à 4,1:1 de contraste | 5:1 au moins sur tous les fonds | Mesure sur chaque fond |
| 18 | Moyen | Au premier démarrage, le compte `voyageur.demo` n'existait pas avant un redémarrage de l'API | Créé avec l'activité de démonstration, dont il a besoin | Étape « Seed the demo activity » de la CI |
| 19 | Moyen | Au guichet, le tarif ou l'abonnement choisi devenait illisible tant que la souris restait dessus | Le survol ne change plus un choix déjà fait | Contraste mesuré pendant le survol sur les écrans de bureau |
| 20 | Moyen | Une journée en cours se comparait à trop de passages (Fréquentation) ou à une journée entière (Recette) : baisse fausse | La période comparée s'arrête à la même heure (`untilNow`) ; En direct et Fréquentation donnent le même écart | `PassageStatisticsTests`, `CounterSaleTests`, `ridership.component.spec.ts` |
| 21 | Faible | Après l'ouverture de la caisse, l'agent arrivait sur le comptage de clôture | Retour à l'accueil, prêt à vendre | `counter-till.spec.ts` |
| 22 | Faible | Écran Lignes : le chiffre de l'arrêt le plus fréquenté était caché | Une classe de style partagée par erreur est renommée | Capture d'écran |
| 23 | Faible | La bande des sept derniers jours restait vide pendant la lecture de l'année | Elle a sa propre lecture, courte | `ridership.component.spec.ts` |
| 24 | Faible | « 1 janvier », « 1 cartes », « +0,0 % » | « 1er janvier », accord au singulier, pas de signe sur un écart nul | `format.spec.ts` |

## 3. Ce qui a été confirmé

**Exactitude.** Recette de septembre 2026 : 52 042 000 millimes à l'écran et dans la base (1 589 ventes), identique guichet par guichet. TVA égale à la différence entre encaissé et hors taxe. Somme des parts des lignes égale à la recette gagnée, au millime. Débit égal au crédit sur les douze mois. (Données de démonstration.)

**Droits.** Aucun accès de trop, vertical ou entre sociétés. Une carte ou un compte d'une autre société répond comme s'il n'existait pas. L'API ne peut ni effacer ni réécrire une vente, un passage ou un journal, même avec son propre mot de passe de base.

**Comptes.** Cookie illisible par la page, renouvelé à chaque connexion, coupé à la déconnexion. Écriture sans jeton, avec un mauvais jeton ou venue d'un autre site : refusée. Un code à usage unique ne sert qu'une fois, même envoyé six fois en même temps. Compte inconnu ou mauvais mot de passe : même réponse, écart de temps médian de 0,1 ms.

**Argent.** Chaque bouton d'argent est sans double effet. Douze déclarations de perte simultanées : une seule passe. Deux fermetures du même mois : une seule passe. Une caisse fermée ne change plus.

**Transport.** TLS 1.0 et 1.1 refusés. Équipement sans certificat, avec un certificat volé, expiré, d'un autre équipement ou d'une autre autorité : refusé. En-tête de certificat falsifié : sans effet. Connexion en clair à la base : refusée. Liste signée altérée ou plus ancienne : la borne garde la sienne. Sauvegarde altérée : détectée.

**Pannes.** Base redémarrée sous trafic : 503, puis reprise sans intervention. API redémarrée : les sessions survivent.

**Accès de tous.** Repère de focus sur chaque commande, un seul titre principal par écran, mouvement réduit respecté, écrans utilisables sans 3D.

## 4. Contrôles automatiques

Chiffres du 23 décembre 2026, au moment de cette vérification. Les chiffres à jour sont dans le [README](../README.md#tester).

| Suite | Résultat |
|---|---|
| Règles métier (`Janus.Domain.Tests`) | 648 tests réussis |
| Borne et guichet (`Janus.Edge.Tests`) | 159 réussis |
| API sur PostgreSQL réel (`Janus.Api.Tests`) | 453 réussis, dont environ 11 000 requêtes mal formées |
| Site (`Janus.Web`) | 427 réussis |
| HTTP de bout en bout (`tests/test_api.py`), scénario de démonstration, métriques | 39 réussis, scénario et métriques conformes |
| Transport (`tests/test_transport_security.py`) | 17 réussis, sur la pile locale et sur celle de production |

Toutes sont dans la CI. Elles bloquent une fusion si la règle décrite dans [CI_CD.md](CI_CD.md) est posée dans GitHub.

## 5. Ce qui n'est pas couvert

- **Le matériel.** Carte, lecteur et module de sécurité sont simulés ; rien ici ne prouve le comportement d'une vraie borne.
- **Le poste de guichet.** Il est simulé par le serveur : son programme reste à écrire.
- **Les risques d'exploitation connus** : clés d'autorité dans des fichiers, journaux sur le même serveur que la base, sociétés séparées par l'application et non par la base ([analyse](ANALYSE_PROJET.md) §3).
- **Un essai avec un lecteur d'écran**, sur le site comme sur les téléphones.
- **Un test d'intrusion par un organisme tiers**, à prévoir avant une exploitation réelle.
- **La charge d'un vrai réseau.** L'essai porte sur une machine de quatre cœurs et un jeu de démonstration.
- **Un choix assumé :** qui connaît un identifiant peut ralentir la connexion de cette personne, quinze minutes au plus ([ADR-011](adr/ADR-011-comptes-nominatifs-et-sessions.md) §2.7).
- **Un choix assumé :** le serveur ne refuse pas une vente faite caisse fermée. Elle est signée et peut arriver d'un guichet hors réseau ; elle est comptée dans la caisse suivante et reste visible.

## 6. Ce qui est venu après : téléphones, borne et noms en arabe

Du 23 au 24 décembre 2026, chaque ajout a été relu par des relecteurs automatiques qui n'avaient pas écrit le code, chacun avec sa propre copie et le droit de tout casser. Leurs défauts sont corrigés, avec un test quand c'est possible.

| Relecture | Trouvé (critique ou bloquant · élevé ou majeur · moyen · faible) | Les plus graves, corrigés |
|---|:-:|---|
| Serveur et sessions des téléphones | 0 · 2 · 4 · 9 | Un compte pouvait être gardé bloqué par des essais répétés ; un constat envoyé plus tard passait pour un constat en direct |
| Sécurité des applications | 0 · 0 · 4 · 9 | Une réponse tardive réécrivait les données de la personne précédente après une déconnexion |
| Parcours des applications | 1 · 6 · 9 · 12 | L'application publiée perdait l'icône de ses rappels, ce qui bloquait ses rafraîchissements ; une réponse 403 vidait la file des contrôles en attente |
| Écrans des applications | 3 · 21 · autres mineurs | Résultat illisible téléphone couché ; clavier par-dessus le mot de passe |
| Programme de la borne | 0 · 3 · 7 · 7 | Une réponse inattendue du serveur arrêtait la borne ; des listes refusées retenaient les passages |
| Lecture par un nouveau venu | 0 · 8 · 22 · 20 | Le guide de la borne et celui du premier compte ne pouvaient pas être suivis dans l'ordre |
| Dernière relecture des corrections | 0 · 1 · 6 · 11 | Le contrôle du disque plein n'écrivait rien, donc ne voyait rien ; la clé d'une autre borne remplaçait une identité en marche |

La dernière ligne montre pourquoi il faut relire les corrections elles-mêmes : un essai simulait le disque plein autrement qu'un vrai disque plein. Il a été refait sur un disque réellement rempli.

Décisions : [ADR-014](adr/ADR-014-applications-mobiles.md), [ADR-015](adr/ADR-015-noms-en-arabe.md), [ADR-016](adr/ADR-016-programme-de-la-borne.md).

**Reste à éprouver avec du matériel ou des personnes :** un vrai téléphone et son lecteur, une carte DESFire EV3, un module SAM, un vrai lecteur, un ordinateur `arm64`, une coupure de courant, et l'arabe relu par une personne arabophone.
