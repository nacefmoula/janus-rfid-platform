# Mettre une borne en service

Le programme `janus-terminal` transforme un ordinateur Linux en borne. Décisions et raisons : [ADR-016](adr/ADR-016-programme-de-la-borne.md).

## Où en est le matériel

| Élément | État |
|---|---|
| Décision sans réseau, journal, envoi, certificats, redémarrage | Prêt, essayé de bout en bout par la CI |
| Lecteur sans contact PC/SC | Prêt, essayé avec un lecteur virtuel ; à confirmer sur le vôtre |
| Carte DESFire EV3 et module de sécurité (SAM) | **À écrire quand ils arrivent** ([étape 5](#5-passer-aux-vraies-cartes)) |

Tant que la dernière ligne n'est pas faite, la borne est une borne d'essai : elle ne démarre qu'avec `DOTNET_ENVIRONMENT=Development`.

## 1. Essayer sans matériel

Démarrez la pile locale ([README](../README.md)), puis, à la racine du dépôt :

1. Connecté en `nizar.baccar`, dans **Équipements**, ajoutez une borne `BUS-DEMO-01` et copiez sa clé.
2. Récupérez le certificat du serveur :
   ```bash
   docker compose exec -T api cat /etc/janus/tls/server-ca.crt > server-ca.crt
   ```
3. Écrivez `borne.json` :
   ```json
   {
     "Terminal": {
       "Code": "BUS-DEMO-01",
       "Organization": "DEMO-TRANSIT",
       "Platform": "https://localhost:4444",
       "ServerAuthority": "server-ca.crt",
       "DataDirectory": "/tmp/borne",
       "Hardware": "Simulated",
       "Line": "4",
       "Section": "S01"
     }
   }
   ```
   Sous Windows, donnez un dossier complet, par exemple `C:\\janus\\borne`.
4. Lancez la borne :
   ```bash
   export DOTNET_ENVIRONMENT=Development JANUS_TERMINAL_SETTINGS=borne.json
   # PowerShell : $env:DOTNET_ENVIRONMENT="Development"; $env:JANUS_TERMINAL_SETTINGS="borne.json"
   dotnet run --project src/Janus.Edge.Terminal -- enroll     # collez la clé
   dotnet run --project src/Janus.Edge.Terminal               # laissez tourner
   ```
5. Connecté en `leila.hamdi`, ouvrez la caisse, émettez une carte, vendez-lui « Réseau 30 jours » (il vaut sur toutes les lignes, tous les jours), puis notez son numéro.
6. Dans un autre terminal, avec les mêmes variables, posez cette carte :
   ```bash
   dotnet run --project src/Janus.Edge.Terminal -- tap <numéro de la carte>
   ```
   Réponse attendue : `VERT`. Les cartes du guichet de démonstration sont effacées quand l'API redémarre.

7. Pour un titre QR, montrez le texte du code (n'importe quelle application qui lit les codes le donne) :
   ```bash
   dotnet run --project src/Janus.Edge.Terminal -- scan
   ```
   La commande lit ce texte sur l'entrée standard, jamais en argument. Le code d'un téléphone vaut 45 secondes ; celui d'une feuille ne change pas. Le même titre est ensuite refusé pendant dix minutes.

   Sans ligne de commande : connecté en `nizar.baccar`, ouvrez **Borne**, choisissez un voyageur fictif et ce qu'il présente (téléphone, papier, capture d'écran, copie, titre modifié). La page montre le feu et la vérification qui a échoué.

Le passage d'une carte apparaît dans **En direct**. Pour couper le réseau : `docker compose stop web` (le site s'arrête aussi). La borne continue avec les cartes déjà posées une fois ; une carte simulée jamais vue est refusée, car son contenu vient de la plateforme. `docker compose start web` rétablit le réseau, et les passages partent.

## 2. Avec un vrai lecteur et n'importe quelle carte

Un lecteur PC/SC suffit (USB, 13,56 MHz, ISO 14443). La carte peut être un badge ou une carte de fidélité : seul son numéro sert. Un téléphone ne convient pas : son numéro change à chaque lecture.

1. Branchez le lecteur. Sous Linux : `sudo apt install pcscd`.
2. `dotnet run --project src/Janus.Edge.Terminal -- card` donne le numéro et le modèle de la carte posée.
3. Au guichet, ouvrez **Outils de démonstration** en bas de l'écran, collez ce numéro dans « Numéro d'une vraie carte sans contact » et choisissez **Utiliser ce numéro**. Émettez ensuite la carte et vendez-lui un abonnement.
4. Réglez `"Hardware": "SimulatedCards"`, relancez la borne, posez la carte.

La borne lit et écrit alors la carte virtuelle de ce numéro.

## 3. Installer sur l'ordinateur d'un bus

Il faut Linux avec systemd, en `x64` ou `arm64`, un disque qui garde ses données sans courant, et une horloge réglée par le réseau ou le GPS.

**L'archive.** Une version publiée se vérifie d'abord :

```bash
gh attestation verify janus-terminal-1.4.0-linux-x64.tar.gz --repo nacefmoula/janus-rfid-platform
```

Sans version publiée, préparez-la sur votre poste (SDK .NET 10) : `scripts/ci/package-terminal.sh 0.0.0 linux-x64 /tmp/borne`. La CI n'exécute que l'archive `x64` ; l'archive `arm64` est construite, mais pas encore essayée.

**L'installation**, dans cet ordre :

```bash
tar xzf janus-terminal-0.0.0-linux-x64.tar.gz && cd janus-terminal-0.0.0-linux-x64
sudo ./install.sh
# Certificat de l'autorité du serveur, copié depuis le serveur (étape 1, point 2)
sudo install -m 0644 server-ca.crt /etc/janus-terminal/server-ca.crt
# Obligatoire tant que le pilote des vraies cartes n'existe pas : c'est une borne d'essai
echo DOTNET_ENVIRONMENT=Development | sudo tee /etc/janus-terminal/environment
sudo nano /etc/janus-terminal/appsettings.json      # code, société, adresse, ligne, section
sudo janus-terminal enroll                          # collez la clé
sudo janus-terminal check
sudo systemctl enable --now janus-terminal
```

`check` éprouve le lecteur, le dossier, l'identité, la plateforme et l'horloge. Il ne vérifie pas que la ligne et la section existent : une ligne inconnue fait refuser les abonnements de ligne.

Une mise à jour se fait avec le même `install.sh` ; réglages, identité et journal sont gardés.

**Position du véhicule.** Le logiciel de bord remplace, d'un seul coup (écrire à côté, puis renommer), `/run/janus-vehicle/boarding.json`. Son compte doit être dans le groupe `janus-vehicle`, qui n'ouvre rien d'autre, et le fichier lisible par tous (`chmod 644`).

```json
{ "line": "4", "section": "S04", "source": "GPS", "at": "2026-12-24T08:00:00Z" }
```

`source` vaut `GPS` ou `DRIVER`, et `at` est l'heure de la mesure. Au-delà de 15 minutes, la position est ignorée : la ligne et la section des réglages servent, et la plateforme en est prévenue.

## 4. Quand quelque chose ne va pas

`sudo janus-terminal status` affiche l'état, à l'heure de la machine. Le journal : `journalctl -u janus-terminal`.

| État | Sens | Que faire |
|---|---|---|
| `InService` | En service, avec ou sans réseau | Rien ; `problem` dit ce qui gêne les échanges, ou que l'horloge s'écarte |
| `Degraded` | Listes de plus de 24 h : une carte bloquée depuis peu peut passer | Rétablir le réseau |
| `NotReady` | Pas de listes utilisables : toutes les cartes sont refusées | Rétablir le réseau, vérifier l'horloge (`check`) |
| `NotEnrolled` | Pas d'identité | `sudo janus-terminal enroll` |
| `Fault` | Lecteur de cartes, lecteur de codes ou disque en panne. Un lecteur en panne n'arrête pas l'autre ; sans disque, tout est refusé | Lire `problem` ; la borne reprend seule dès que la panne cesse |
| `Stopped` | Arrêtée proprement | `sudo systemctl start janus-terminal` |

Codes de sortie : 0 réussi (`status` : en service, même `Degraded`), 1 échec, 2 commande mal écrite, 3 carte ou titre refusé (`tap`, `scan`), 78 réglages à corriger. Avec 78, le service s'arrête au lieu de recommencer sans fin : corrigez, puis redémarrez-le.

**Nouvelle clé** (réparation, clé vue par quelqu'un, `problem` qui annonce une identité refusée) : **Donner une nouvelle clé** dans « Équipements », puis `sudo janus-terminal enroll --replace`. La borne en marche prend sa nouvelle identité à l'échange suivant, en cinq minutes au plus ; ses passages en attente sont gardés. La clé d'une autre borne est refusée, mais elle a alors servi : il en faut une nouvelle pour l'autre aussi.

**Borne volée** : **Révoquer** dans « Équipements ». Elle ne reçoit plus rien, et ses listes cessent d'être fraîches après 24 h.

**Disque remplacé** : demandez une nouvelle clé, puis `enroll`. La plateforme rend à la borne le dernier numéro de passage qu'elle connaît : la numérotation reprend après lui, en sautant un numéro. Ce trou apparaît dans « Anomalies » : des passages ont pu être perdus. Les passages pas encore envoyés de l'ancien disque sont dans `terminal.db` : gardez ce fichier.

## 5. Passer aux vraies cartes

**À réunir :** cartes MIFARE DESFire EV3, modules MIFARE SAM AV3, un lecteur avec un logement SAM, et l'accord de confidentialité de NXP pour la fiche complète de la DESFire EV3 (calcul du sceau de transaction).

1. **Fixer le format des fichiers** 01, 02, 04 et 06 de la carte, octet par octet, avec des vecteurs de test. Leur contenu est décrit dans l'[ADR-010](adr/ADR-010-abonnements-sans-porte-monnaie.md) §10.1, point T2.
2. **Écrire le pilote** : une classe `DesfireHardware` à côté de `SimulatedHardware`, qui implante `ICardReader`, `ICardSession` et `ISecureModule`. Le dialogue passe par `PcScCardField`. Les clés ne sortent jamais du SAM ; `ISecureModule.Authenticate` devra laisser le SAM mener les trois passes de l'authentification EV2.
3. **Remplacer le sceau de simulation** par celui de la carte, dans la borne et dans la vérification de la plateforme (`JanusCardSeals`).
4. **Faire passer le kit de conformité** (`tests/Janus.Edge.Conformance`) sur un banc réel : 20 situations, dont clone sans clés, carte retirée pendant l'écriture, retour à un état antérieur, module muet. C'est lui qui autorise la suite.
5. **Couper le courant pour de vrai**, plusieurs fois, pendant des passages : le programme tué et le fichier tronqué sont essayés, pas le disque d'un bus.
6. **Mesurer** le temps entre la carte posée et le signal, sur l'ordinateur du bus. Visez 300 ms, l'usage en billettique.
7. **Ajouter le choix** à `HardwareKind`, et l'accepter en production.
8. **Faire tirer les clés** de production par une cérémonie à deux personnes, directement dans les SAM.

Rien d'autre ne change : ni la règle, ni le journal, ni l'envoi, ni la plateforme.
