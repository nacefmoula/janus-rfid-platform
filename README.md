# Janus

Plateforme de billettique pour un réseau de transport : cartes sans contact, abonnements vendus au guichet, contrôle hors réseau par les bornes, exploitation et comptabilité. La démonstration porte sur le Grand Tunis : métro léger, TGM et bus.

Projet de fin d'études, ESPRIT.

> **Le matériel est simulé.** La carte (DESFire EV3), le module de sécurité (SAM) et le poste de guichet sont des programmes ; un lecteur PC/SC peut déjà être branché, mais n'a été essayé qu'avec un lecteur virtuel. La base, l'API, le site, les certificats, les signatures et la comptabilité sont réels. Les montants, clients et passages de démonstration sont fictifs ; les lignes et les arrêts viennent d'OpenStreetMap.

## Démarrer

Il faut Docker avec Compose et 4 Go de mémoire libre.

```bash
cp .env.example .env
# Construit et démarre la pile puis, seulement si tout a réussi, ajoute une année d'activité fictive (une seule fois)
docker compose up --build -d && docker compose run --rm api --seed-demo-activity
```

La première construction télécharge environ 520 Mo de paquets (dont 380 pour l'analyse des photos), en plus des images de base. Si la connexion coupe, relancez la dernière commande : les paquets déjà reçus sont gardés. Pour mettre à jour une copie existante, faites `git pull` puis la même commande.

Ouvrez **http://localhost:4280**. Les comptes de démonstration sont proposés sur la page de connexion ; leur mot de passe est `ACCOUNTS_DEMO_PASSWORD` dans `.env`.

| Compte | Rôle | Ce qu'il fait |
|---|---|---|
| `nizar.baccar` | Responsable | Suit le réseau en direct, la fréquentation, la recette et les anomalies ; gère cartes, clients, lignes, tarifs, équipements et équipe |
| `leila.hamdi` | Agent de guichet | Vend un titre sur papier ou sur téléphone, étudie les demandes en ligne, vend et remplace des cartes, tient sa caisse |
| `rania.sassi` | Comptable | Valide les caisses, rapproche la banque, suit l'étalement et la compensation, ferme le mois |
| `sami.ouni` | Contrôleur | Contrôle une carte, dresse un constat, signale une panne (sur téléphone) |
| `voyageur.demo` | Voyageur | Voit sa carte, ses trajets et les lignes ; déclare une perte ; s'abonne en ligne |
| `plateforme` | Plateforme | Crée et suspend les sociétés clientes, sans voir leurs données |

| Adresse locale | Service |
|---|---|
| http://localhost:4280 | Site, en HTTP pour cette machine seulement |
| https://localhost:4443 | Site, en HTTPS (certificat d'une autorité privée) |
| https://localhost:4444 | Bornes et guichets, avec certificat client |
| http://localhost:5080 | API, accès direct pour les tests |
| http://localhost:9090 et http://localhost:3000 | Prometheus et Grafana |

Pour une mise en production : [docs/DEPLOIEMENT.md](docs/DEPLOIEMENT.md).

## Ce que fait Janus

- **Contrôle sans réseau.** La borne lit la carte, applique une règle en six étapes et garde le passage sur son disque. Elle envoie ses passages plus tard, même si le programme a été tué net ; un envoi répété ne compte qu'une fois.
- **Ventes signées.** Chaque vente est une ligne signée par le guichet et chaînée à la précédente : une ligne changée ou retirée se voit, et l'API n'a pas le droit d'en modifier ou d'en effacer une. Limite : le guichet d'aujourd'hui est simulé par le serveur, avec une clé de test publique, et l'administrateur de la machine garde la main sur la base.
- **Caisse comptée à l'aveugle.** L'agent compte avant de voir le montant attendu. Un écart ne peut pas être masqué.
- **Comptabilité calculée.** Étalement des abonnements, part de chaque ligne, compensation des tarifs réduits et écritures équilibrées, à partir des seules ventes enregistrées, jamais d'une saisie. Un mois fermé ne change plus.
- **Abonnement en ligne et titre sur téléphone (prototype).** Le voyageur envoie sa photo, analysée avant d'être acceptée, et son document ; un agent décide ; il paie, puis montre un code qui change toutes les quinze secondes. Le contrôleur le vérifie sans réseau, et le bus n'a besoin que d'un autocollant. Le paiement est simulé : aucun argent ne bouge. Pour essayer : « S'inscrire » sur la page de connexion. Décisions et limites : [ADR-017](docs/adr/ADR-017-titre-numerique-et-bus-sans-machine.md), [018](docs/adr/ADR-018-abonnement-en-ligne-et-paiement.md) et [019](docs/adr/ADR-019-photo-et-justificatifs.md).
- **Le même titre au guichet (prototype).** L'agent photographie la personne, encaisse et imprime le titre, ou l'installe sur son téléphone. L'argent est compté avec sa caisse et dans les comptes du mois ([ADR-020](docs/adr/ADR-020-titre-numerique-vendu-au-guichet.md)).
- **Des trajets comptés sans machine dans le bus (prototype).** Un autocollant scanné compte à côté des cartes, sans mélanger les deux. Les contrôles disent quelle part des voyageurs scanne vraiment ([ADR-021](docs/adr/ADR-021-trajets-comptes-par-autocollant.md)).
- **Une ville en 3D, facultative.** Les écrans En direct, Fréquentation et Lignes montrent le réseau sur le relief et les bâtiments du Grand Tunis. Tout reste lisible et utilisable sans carte graphique.
- **Un métier par écran.** Six rôles, chacun avec sa propre interface ; chaque société ne voit que ses données.

## Organisation du dépôt

```text
src/Janus.Domain         Règles métier pures, sans base ni réseau
src/Janus.CardSecurity   Cryptographie de la carte, partagée entre borne et plateforme
src/Janus.Edge.Core      Borne et guichet : passage, vente, journal, identité, envoi
src/Janus.Edge.Storage   Mémoire de la borne sur disque (SQLite) : chaque passage y est écrit avant la réponse
src/Janus.Edge.PcSc      Lecteur sans contact branché à l'ordinateur (PC/SC)
src/Janus.Edge.Terminal  Programme de la borne, à installer sur l'ordinateur d'un bus
src/Janus.Api            API ASP.NET Core 10, PostgreSQL 18, une tranche par fonctionnalité
src/Janus.Web            Site Angular 22 et moteur 3D
mobile                   Applications Android du contrôleur et du voyageur (Flutter)
tests                    Domaine, borne, API sur vraie base, HTTP de bout en bout, transport
deploy                   Installation de la borne : service et réglages
scripts                  Rôles de la base, certificats, sauvegarde, installation d'une version, outils de la CI
monitoring               Prometheus, alertes et tableau Grafana
docs                     Architecture, règles, décisions, déploiement, rapport de vérification
```

## Sécurité

| Sujet | Ce qui est en place |
|---|---|
| Comptes | Mots de passe de 15 caractères au moins (PBKDF2-SHA512, 220 000 tours), double vérification pour les rôles sensibles, attente croissante après cinq échecs, sessions révocables |
| Téléphones | Session liée à une clé du coffre d'Android, gardée dans le matériel quand le téléphone en a un : un jeton volé ne suffit pas ; appareils visibles et coupés à distance |
| Navigateur | Cookie `__Host-` illisible par la page, protection contre les requêtes forgées, politique de contenu sans script en ligne, Trusted Types |
| Équipements | TLS mutuel : certificat **et** jeton, liés l'un à l'autre, renouvelés seuls ; listes signées pour les bornes |
| Base | TLS vérifié, trois rôles séparés, ventes et journaux en ajout seul, droits de modification colonne par colonne |
| Conteneurs | Lecture seule, sans privilège ni capacité inutile, images analysées par la CI |
| Photos et documents en ligne | Images réécrites puis chiffrées, documents effacés dès la décision, chaque consultation notée ; aucun numéro de carte bancaire ne passe par Janus |
| Sauvegardes | Chiffrées pour une clé gardée ailleurs, restauration vérifiée table par table |

Décisions et limites : [ADR-011](docs/adr/ADR-011-comptes-nominatifs-et-sessions.md), [ADR-012](docs/adr/ADR-012-transport-et-identite-des-equipements.md), [ADR-014](docs/adr/ADR-014-applications-mobiles.md). Contrôles et défauts trouvés : [rapport de vérification](docs/RAPPORT_VERIFICATION.md).

## Tester

Il faut le SDK .NET 10, Node.js 24, Chrome, Python 3 et Docker.

```bash
# Règles et borne : sans base, quelques secondes
dotnet test tests/Janus.Domain.Tests -c Release
dotnet test tests/Janus.Edge.Tests -c Release

# API : une base PostgreSQL jetable, jamais celle de la pile locale. Ventes et journaux sont en ajout seul : rien ne s'y efface.
# Les parenthèses comptent : ces variables, laissées dans le terminal, remplaceraient celles de .env pour Docker Compose.
( docker run -d --rm --name janus-tests -p 127.0.0.1:5434:5432 -e POSTGRES_DB=janus_ci_db -e POSTGRES_USER=janus_ci_user -e POSTGRES_PASSWORD=essai postgres:18
export POSTGRES_DB=janus_ci_db POSTGRES_USER=janus_ci_user POSTGRES_PASSWORD=essai POSTGRES_RUNTIME_USER=janus_runtime POSTGRES_RUNTIME_PASSWORD=essai-api
export ConnectionStrings__JanusDb="Host=localhost;Port=5434;Database=janus_ci_db;Username=janus_runtime;Password=essai-api"
export ConnectionStrings__MigrationDb="Host=localhost;Port=5434;Database=janus_ci_db;Username=janus_ci_user;Password=essai"
dotnet test tests/Janus.Api.Tests -c Release; docker stop janus-tests )

# Site
(cd src/Janus.Web && npm ci && npm test -- --watch=false)

# De bout en bout, sur la pile locale démarrée
python3 tests/test_api.py
python3 simulator/demo_scenario.py
python3 tests/test_transport_security.py
dotnet build src/Janus.Edge.Terminal && JANUS_TERMINAL=$PWD/src/Janus.Edge.Terminal/bin/Debug/net10.0/janus-terminal python3 tests/test_terminal.py

# Installation d'une version, sans serveur
python3 tests/test_deploy.py
```

| Suite | Tests |
|---|---:|
| Règles métier | 708 |
| Borne, guichet et lecteur | 337 |
| API sur PostgreSQL | 567 |
| Site | 484 |
| Applications mobiles | 232 |
| HTTP de bout en bout | 39 |
| Transport et certificats | 17 |
| Borne livrée, de la mise en service au programme tué net | 2 |
| Installation d'une version | 6 |

Le détail des applications mobiles est dans [mobile/README.md](mobile/README.md). La CI contrôle ce que chaque changement touche, et tout sur `main` : style, tests, images, pile de production attaquée de l'extérieur, applications sur Android, borne installée, code et dépendances. Une version publiée porte la preuve de son origine. Tout est décrit dans [docs/CI_CD.md](docs/CI_CD.md).

## Configuration

Toutes les variables sont décrites dans [`.env.example`](.env.example). Hors `Development`, l'API refuse de démarrer avec un secret d'exemple, sans clé des comptes ou sans TLS vers la base. Les plus utiles :

| Variable | Rôle | Défaut |
|---|---|---|
| `ACCOUNTS_DEMO_PASSWORD` | Mot de passe des comptes de démonstration, en `Development` seulement | celui de `.env.example` |
| `ACCOUNTS_SECRET_KEY` | Clé AES-256 des doubles vérifications | vide en local, obligatoire ailleurs |
| `ADMIN_TOKEN_ENABLED` | Accepte le jeton d'automatisation | `true` en local, `false` en production |
| `EQUIPMENT_CERTIFICATE_REQUIRED` | Exige un certificat client des équipements | partout sauf en `Development` |
| `SERVICE_DAY_END_TIME` | Fin de la journée de service | `03:00`, heure de Tunis |
| `HOLDERS_RETENTION_DAYS` | Conservation des données d'un client après son dernier titre | `365` |
| `BACKUP_KEEP_DAYS` | Sauvegardes gardées | `35` |

## Dépannage

- **La base refuse le mot de passe.** PostgreSQL garde celui du premier démarrage. Remettez l'ancienne valeur dans `.env`.
- **« Demo terminal … is already enrolled with a different token ».** Le jeton d'un équipement de démonstration a changé dans `.env`. Remettez l'ancien, ou ajoutez un nouvel équipement depuis l'écran Équipements.
- **« Demo terminal … is enrolled but refused ».** L'équipement de démonstration est révoqué ou son jeton a expiré : ajoutez-en un autre.
- **Pas de 3D.** Le navigateur n'a pas d'accélération graphique : une image fixe et le plan du réseau la remplacent.

`docker compose down -v` efface toutes les données : ne l'utilisez que pour repartir de zéro.

## Documentation

| Document | Contenu |
|---|---|
| [ARCHITECTURE](docs/ARCHITECTURE.md) | Structure, flux et raisons des choix |
| [REGLES_METIER](docs/REGLES_METIER.md) | Ce que fait le système, pour qui et pourquoi |
| [DEPLOIEMENT](docs/DEPLOIEMENT.md) | Mise en production, certificats, sauvegardes |
| [MISE_EN_SERVICE_BORNE](docs/MISE_EN_SERVICE_BORNE.md) | Essayer une borne sans matériel, l'installer dans un bus, passer aux vraies cartes |
| [RAPPORT_VERIFICATION](docs/RAPPORT_VERIFICATION.md) | Contrôles de la refonte, défauts et corrections |
| [ANALYSE_PROJET](docs/ANALYSE_PROJET.md) | État, risques et suite |
| [Décisions (ADR)](docs/adr/README.md) | Dix-neuf décisions structurantes |
| [PLAN_REFONTE](docs/PLAN_REFONTE.md) | Plan suivi et écarts |
| [HISTORIQUE_TECHNIQUE](docs/HISTORIQUE_TECHNIQUE.md) | Détail des lots précédents |

## Sources des données et des images

- Lignes, arrêts, rues et voies : © les contributeurs d'OpenStreetMap, licence [ODbL](https://opendatacommons.org/licenses/odbl/). Bâtiments complétés par Microsoft et Google Open Buildings, assemblés par Overture Maps.
- Sol : données Copernicus Sentinel modifiées, 2026. Relief : Terrain Tiles, Mapzen. La hauteur de la plupart des bâtiments est estimée.
- Polices : Bricolage Grotesque, Hanken Grotesk et IBM Plex Sans Arabic, licence SIL Open Font.
- Analyse des photos : YuNet (OpenCV Zoo, licence MIT) et OpenNSFW (Yahoo, licence BSD, par le paquet `opennsfw-standalone`, licence MIT).
