# Chaîne de construction et de publication

Quatre automatismes, dans [`.github`](../.github) :

| Fichier | Quand | Rôle |
|---|---|---|
| [`ci.yml`](../.github/workflows/ci.yml) | chaque proposition, puis `main` | Style, tests, images, pile complète, applications sur Android |
| [`security.yml`](../.github/workflows/security.yml) | chaque proposition, `main`, chaque lundi | Code, secrets, dépendances, réglages, chaîne elle-même |
| [`release.yml`](../.github/workflows/release.yml) | étiquette `v1.4.0` | Images et applications signées, brouillon de la page de version |
| [`dependabot.yml`](../.github/dependabot.yml) | chaque lundi | Mises à jour groupées, une par famille |

## Contrôle d'un changement

```mermaid
flowchart LR
  scope[Parties touchées] --> dotnet[.NET] & api["API × 3"] & web[Site] & mobile[Mobile] & android["Android × 2"] & images[Images]
  images --> e2e[Bout en bout] & prod[Pile de production] & phone["Téléphone × 2"]
  dotnet & api & web & mobile --> quality[SonarQube]
  e2e & prod & phone & quality & android --> passed([CI passed])
```

- **Une seule fois.** Chaque suite tourne une fois. SonarQube reprend les mesures des autres travaux, et les trois essais de pile reçoivent les mêmes images.
- **Seulement ce qui a changé.** `scripts/ci/changed-areas.sh` compare le changement à sa base. Un texte de `docs/` ne lance aucun test ; dans le doute, tout est lancé. Sur `main`, tout est toujours lancé.
- **En parallèle.** Les tests de l'API se partagent entre trois machines. Une nouvelle classe est répartie d'elle-même, et la dernière part prend tout ce que les autres laissent.
- **Un seul résultat.** « CI passed » attend tous les travaux et refuse le moindre échec.

### À régler une fois dans GitHub

*Settings → Rules → New ruleset*, pour `main` : exiger une proposition, exiger le contrôle **CI passed**, interdire l'envoi forcé. Sans cette règle, rien n'empêche de fusionner un changement en échec.

## Sécurité

| Risque | Contrôle |
|---|---|
| Faille dans notre code | CodeQL (C#, TypeScript, Python, Actions), SonarQube, analyseurs .NET et règles d'accessibilité du site |
| Faille dans une dépendance | Versions et empreintes verrouillées (NuGet, npm, pub, images) ; audit à la restauration, à la proposition et chaque lundi ; Trivy sur les images |
| Secret publié | gitleaks sur tout l'historique, en plus de la protection de GitHub à l'envoi |
| Action détournée | Actions fixées à un commit, droits en lecture seule par défaut, `zizmor` et `actionlint` |
| Permission Android ajoutée par une dépendance | Liste fermée, comparée à chaque application construite (`scripts/ci/check-apk.sh`) |
| Image remplacée après publication | Provenance et inventaire (SBOM) signés, vérifiés avant l'installation |
| Mise en production ratée | Sauvegarde avant, retour automatique à la version précédente |

**Dépôt privé.** GitHub réserve CodeQL et l'examen des dépendances d'une proposition aux dépôts publics, sauf option payante. Ces deux contrôles sont alors sautés, et reprennent seuls si le dépôt redevient public. Restent SonarQube, les analyseurs, l'audit à la restauration, Trivy et gitleaks. Une faille moyenne dans une nouvelle dépendance n'arrête donc plus une proposition : elle se voit dans les alertes Dependabot.

CodeQL ne lit ni Dart ni Kotlin : ces deux langages sont couverts par leurs analyseurs stricts, SonarQube et les essais sur Android.

## Essai sur Android

Le travail « Phone » démarre la vraie pile, vérifie le contrat entre les applications et l'API, puis fait tourner les deux applications sur un émulateur Android 8 et Android 15 : coffre d'Android, mémoire chiffrée, notifications, parcours complet. Un émulateur n'a ni puce de sécurité ni lecteur sans contact : les deux restent à essayer sur un vrai téléphone.

## Essai de la borne

Le travail « End to end » construit l'archive de la borne, l'installe comme sur un bus, puis déroule sa vie : clé refusée, mise en service par TLS mutuel, passages, réseau coupé, programme tué net, retour. Un service PC/SC réel, avec un lecteur virtuel, y éprouve la lecture d'une carte. Il manque une vraie carte, un vrai module de sécurité et un essai de l'archive `arm64`.

## Publier une version

1. Vérifiez que « CI passed » est vert sur `main`.
2. `git tag v1.4.0 && git push origin v1.4.0`
3. Relisez le brouillon créé dans *Releases*, puis publiez-le.
4. Sur le serveur : `scripts/deploy.sh 1.4.0`

La publication refuse un commit hors de `main` ou sans CI verte. `deploy.sh` vérifie l'origine des images, sauvegarde la base, démarre la version et revient à la précédente si elle ne répond pas.

> **Règle des migrations.** Pour que ce retour soit possible, une migration ajoute sans retirer. Une colonne devenue inutile se retire dans une version suivante, une fois l'ancienne partie.

### Réglages des applications Android

Dans *Settings → Environments → release*, demandez votre accord avant chaque publication, puis ajoutez :

| Nom | Type | Contenu |
|---|---|---|
| `JANUS_SERVER` | variable | Adresse `https://` du serveur |
| `JANUS_AUTHORITY` | variable, facultative | Certificat de votre autorité, PEM en base64 |
| `JANUS_PHONE` | variable, facultative | Numéro à appeler, montré au voyageur qui ne peut pas bloquer sa carte lui-même |
| `ANDROID_KEYSTORE` | secret | `base64 -w0 janus.jks` |
| `ANDROID_KEYSTORE_PASSWORD` | secret | Mot de passe de ce fichier |

Une version contient aussi la borne, pour `x64` et `arm64` ([installation](MISE_EN_SERVICE_BORNE.md)).

Gardez `janus.jks` en deux endroits sûrs : sans elle, plus aucune mise à jour n'est possible. Sans ces réglages, seules les images du serveur et la borne sont publiées.

## Refaire un contrôle chez soi

```bash
dotnet build -c Release && dotnet format --verify-no-changes --severity warn
(cd src/Janus.Web && npm ci --ignore-scripts && npm run lint && npm test -- --watch=false)
python3 tests/test_deploy.py
```

Les contrôles mobiles sont dans [`mobile/README.md`](../mobile/README.md).
