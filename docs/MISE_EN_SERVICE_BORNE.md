# Mettre une borne en service

Le programme `janus-terminal` transforme un ordinateur Linux en borne. Décisions et raisons : [ADR-016](adr/ADR-016-programme-de-la-borne.md).

## Où en est le matériel

| Élément | État |
|---|---|
| Décision sans réseau, journal, envoi, certificats, redémarrage | Prêt, essayé de bout en bout par la CI |
| Lecteur sans contact PC/SC | Prêt, essayé avec un lecteur virtuel ; à confirmer sur le vôtre |
| Carte DESFire EV3 et module de sécurité (SAM) | **À écrire quand ils arrivent** ([étape 5](#5-passer-aux-vraies-cartes)) |

Tant que la dernière ligne n'est pas faite, la borne est une borne d'essai : elle refuse de démarrer en production.

## 1. Essayer sans matériel

Démarrez la pile locale ([README](../README.md)), puis :

1. Dans **Équipements**, ajoutez une borne `BUS-DEMO-01` et copiez sa clé.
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
       "Line": "20",
       "Section": "S1"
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
5. Dans un autre terminal, avec les mêmes variables, posez une carte vendue au guichet :
   ```bash
   dotnet run --project src/Janus.Edge.Terminal -- tap 04A1B2C3D4E5F6
   ```

Le passage apparaît dans **En direct**. Coupez le réseau (`docker compose stop web`) : la borne continue, et envoie tout au retour.

## 2. Avec un vrai lecteur et n'importe quelle carte

Un lecteur PC/SC suffit (USB, 13,56 MHz, ISO 14443). La carte peut être un badge ou une carte de fidélité : seul son numéro sert.

1. Branchez le lecteur. Sous Linux : `sudo apt install pcscd`.
2. `janus-terminal card` donne le numéro et le modèle de la carte posée.
3. Au guichet de démonstration, émettez une carte **avec ce numéro** et vendez-lui un abonnement.
4. Réglez `"Hardware": "SimulatedCards"`, relancez la borne, posez la carte.

La borne lit et écrit alors la carte virtuelle de ce numéro. Un téléphone ne convient pas : son numéro change à chaque lecture.

## 3. Installer sur l'ordinateur d'un bus

Il faut Linux avec systemd, en `x64` ou `arm64`, un disque qui garde ses données sans courant, et une horloge réglée par le réseau ou le GPS.

```bash
gh attestation verify janus-terminal-1.4.0-linux-arm64.tar.gz --repo nacefmoula/janus-rfid-platform
tar xzf janus-terminal-1.4.0-linux-arm64.tar.gz && cd janus-terminal-1.4.0-linux-arm64
sudo ./install.sh
```

Réglez `/etc/janus-terminal/appsettings.json`, puis :

```bash
sudo janus-terminal enroll
sudo janus-terminal check
sudo systemctl enable --now janus-terminal
```

Pour une borne d'essai, ajoutez `DOTNET_ENVIRONMENT=Development` dans `/etc/janus-terminal/environment`. Une mise à jour se fait avec le même `install.sh` ; réglages, identité et journal sont gardés.

**Position du véhicule.** Le logiciel de bord remplace, d'un seul coup, `/run/janus-terminal/boarding.json`. Son compte doit être dans le groupe `janus-terminal`.

```json
{ "line": "20", "section": "S4", "source": "GPS", "at": "2026-12-24T08:00:00Z" }
```

`source` vaut `GPS` ou `DRIVER`. Après 15 minutes sans mise à jour, la ligne et la section des réglages servent, et la plateforme en est prévenue.

## 4. Quand quelque chose ne va pas

`sudo janus-terminal status` rend 0 si la borne est en service. Détails : `journalctl -u janus-terminal`.

| État | Sens | Que faire |
|---|---|---|
| `InService` | En service, avec ou sans réseau | Rien ; `problem` dit si la plateforme est injoignable |
| `Degraded` | Listes de plus de 24 h : une carte bloquée depuis peu peut passer | Rétablir le réseau |
| `NotReady` | Jamais reçu de listes : toutes les cartes sont refusées | Rétablir le réseau, vérifier l'horloge (`check`) |
| `NotEnrolled` | Pas d'identité | `janus-terminal enroll` |
| `Fault` | Lecteur ou disque en panne : toutes les cartes sont refusées | Lire `problem` ; la borne reprend seule dès que la panne cesse |

Borne volée : **Révoquer** dans « Équipements ». Elle ne reçoit plus rien, et ses listes cessent d'être fraîches après 24 h.

Disque remplacé : demandez une nouvelle clé avec **Donner une nouvelle clé**, puis `enroll`. Les passages pas encore envoyés de l'ancien disque sont dans `terminal.db` : gardez ce fichier.

## 5. Passer aux vraies cartes

**À réunir :** cartes MIFARE DESFire EV3, modules MIFARE SAM AV3, un lecteur avec un logement SAM, et l'accord de confidentialité de NXP pour la fiche complète de la DESFire EV3 (calcul du sceau de transaction).

1. **Fixer le format des fichiers** 01, 02, 04 et 06 de la carte, octet par octet, avec des vecteurs de test. Leur contenu est décrit dans l'[ADR-010](adr/ADR-010-abonnements-sans-porte-monnaie.md) §5.
2. **Écrire le pilote** : une classe `DesfireHardware` à côté de `SimulatedHardware`, qui implante `ICardReader`, `ICardSession` et `ISecureModule`. Le dialogue passe par `PcScCardField`. Les clés ne sortent jamais du SAM ; `ISecureModule.Authenticate` devra laisser le SAM mener les trois passes de l'authentification EV2.
3. **Remplacer le sceau de simulation** par celui de la carte, dans la borne et dans la vérification de la plateforme (`JanusCardSeals`).
4. **Faire passer le kit de conformité** (`tests/Janus.Edge.Conformance`) sur un banc réel : 20 situations, dont clone sans clés, carte retirée pendant l'écriture, retour à un état antérieur, module muet. C'est lui qui autorise la suite.
5. **Mesurer** le temps entre la carte posée et le signal, sur l'ordinateur du bus. Visez 300 ms, l'usage en billettique.
6. **Ajouter le choix** à `HardwareKind`, et l'accepter en production.
7. **Faire tirer les clés** de production par une cérémonie à deux personnes, directement dans les SAM.

Rien d'autre ne change : ni la règle, ni le journal, ni l'envoi, ni la plateforme.
