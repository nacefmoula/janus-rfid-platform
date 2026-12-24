# Janus sur téléphone

Deux applications Android en Flutter, un seul espace de travail. Décisions : [ADR-014](../docs/adr/ADR-014-applications-mobiles.md). Lots : [plan mobile](../docs/PLAN_MOBILE.md).

| Dossier | Contenu |
|---|---|
| `apps/controle` | **Janus Contrôle** : lire une carte, montrer la réponse, dresser un constat, signaler, avec ou sans réseau |
| `apps/voyageur` | **Janus Voyageur** : sa carte, ses trajets, les lignes, les rappels, la perte. Français et arabe |
| `packages/janus_core` | Client de l'API, preuve signée, session, dernières données, file d'envoi. Dart pur |
| `packages/janus_device` | Coffre matériel, mémoire chiffrée, lecteur sans contact, vibrations, réseau, verrou (Kotlin) |
| `packages/janus_scanner` | Lecture du code QR remis au guichet pour le premier accès (Kotlin) |
| `packages/janus_ui` | Couleurs, polices, composants, écrans du compte |
| `packages/janus_testing` | Doublures des tests. Jamais dans une application |

## Démarrer

Il faut Flutter 3.50 et Android Studio (SDK 37). La pile locale de Janus doit tourner (`docker compose up`, à la racine du dépôt).

```bash
cd mobile
flutter pub get
adb reverse tcp:4280 tcp:4280   # le téléphone ou l'émulateur voit la pile de votre ordinateur
cd apps/controle                # ou apps/voyageur
flutter run --dart-define-from-file=../../env.essai.json
```

La même commande vaut pour un émulateur et pour un vrai téléphone branché en USB ; `adb reverse` est à refaire quand l'appareil redémarre. Sans TLS, le site ne répond qu'à `127.0.0.1` : toute autre adresse est renvoyée vers HTTPS.

Janus Contrôle ne s'ouvre pas sur un téléphone sans verrou. Sur un émulateur : `adb shell locksettings set-pin 1234`.

**Sans carte ni lecteur :** `JANUS_SIMULATION` affiche les cartes de démonstration du serveur, à « approcher » d'un doigt, et le compte de démonstration à la connexion.

**Premier accès d'un voyageur :** le guichet ouvre l'accès depuis le dossier du client. L'identifiant et le mot de passe provisoire s'affichent une fois, avec un code QR que l'application lit. Le code ne contient pas d'adresse.

**Avec une vraie carte sans contact** à numéro fixe : enregistrez-la au guichet de démonstration avec son numéro, puis construisez avec `"JANUS_SIMULATION": false`.

## Réglages

Ils sont écrits dans l'application à sa construction. Rien ne se change sur le téléphone : une adresse modifiable serait une porte pour un faux serveur.

| Réglage | Rôle |
|---|---|
| `JANUS_SERVER` | Adresse du serveur. HTTPS obligatoire dans une application publiée |
| `JANUS_AUTHORITY` | Certificat de votre autorité (PEM en base64). Seul un serveur signé par elle est alors accepté |
| `JANUS_SIMULATION` | Cartes de démonstration au lieu du lecteur |
| `JANUS_SCREENSHOTS` | Autorise les captures d'écran, pour préparer une présentation |
| `JANUS_TRIAL` | Application d'essai : un bandeau « ESSAI » sur chaque écran. Sans lui, une application publiée refuse les deux réglages précédents |
| `JANUS_PHONE` | Numéro proposé au voyageur quand sa carte n'a pas pu être bloquée ; vide pour ne rien proposer |

## Tester

```bash
dart format --output=none --set-exit-if-changed -l 120 .
flutter analyze
(cd packages/janus_core && dart test)        # client, session, file d'envoi
(cd packages/janus_device && flutter test)   # mémoire chiffrée, `kill -9`, autorité du serveur
(cd packages/janus_scanner && flutter test)  # contenu du code QR
(cd apps/controle && flutter test)           # chaque fonction, accessibilité, images de référence
(cd apps/voyageur && flutter test)           # de même, en français et en arabe
(cd apps/controle && JANUS_CONTRACT_SERVER=http://127.0.0.1:5080 flutter test test_contract)  # contre la vraie API
(cd apps/voyageur && JANUS_CONTRACT_SERVER=http://127.0.0.1:5080 flutter test test_contract)
(cd apps/controle && flutter test integration_test --dart-define-from-file=../../env.essai.json)  # sur un téléphone ou un émulateur
(cd apps/voyageur/android && ./gradlew :janus_device:testDebugUnitTest :janus_scanner:testDebugUnitTest)  # Kotlin
```

Une image de référence qui change se vérifie à l'œil, puis se remplace avec `flutter test --update-goldens`. Elles se comparent sous Linux, comme dans la CI.

## Publier

1. Une clé de publication, gardée hors du dépôt : `keytool -genkeypair -v -keystore janus.jks -keyalg EC -groupname secp256r1 -validity 10000 -alias janus`.
2. Un fichier `apps/<application>/android/key.properties` : `storeFile`, `storePassword`, `keyAlias`, `keyPassword`.
3. L'adresse du serveur : copiez `env.exemple.json` en `env.production.json` et donnez-la ; ce fichier reste hors du dépôt.
4. `flutter build appbundle --release --obfuscate --split-debug-info=../../symbols/<version> --dart-define-from-file=../../env.production.json`

Sans `key.properties`, l'application se construit avec la clé d'essai et porte `-essai` dans sa version.
