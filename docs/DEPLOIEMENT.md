# Déployer Janus

La pile locale (`docker compose up`) convient au développement et à la démonstration. Ce guide décrit la mise en production sur une machine avec Docker, avec [`compose.production.yaml`](../compose.production.yaml). Les raisons des choix sont dans l'[ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md).

> **Ce qui manque avant une exploitation réelle.** La carte et le module de sécurité (SAM) sont simulés, et le programme `janus-terminal` refuse donc la production. Le poste de guichet n'existe que dans la démonstration : son logiciel reste à écrire à partir de `Janus.Edge.Core`. Une installation de production ne peut aujourd'hui ni vendre une carte ni valider à une borne. Un titre numérique, lui, se vend sur le site au guichet (`/guichet`, page servie en HTTPS pour que la caméra s'ouvre), dès que le guichet est enregistré et que la clé des titres existe (§5 bis). Hors Development, aucune clé de sceau n'est chargée : les passages et les ventes signés avec les clés de démonstration sont refusés.

## 1. Secrets

Aucun secret n'a de valeur par défaut en production ; une variable absente arrête la commande. Écrivez-les dans un fichier hors du dépôt, lisible par vous seul :

```bash
sudo install -d -m 0700 -o "$USER" /etc/janus
umask 077
{
  echo "WEB_NAMES=janus.example"
  for name in POSTGRES_SUPERUSER_PASSWORD POSTGRES_PASSWORD POSTGRES_RUNTIME_PASSWORD METRICS_SCRAPE_TOKEN GRAFANA_ADMIN_PASSWORD ADMIN_DEMO_TOKEN; do
    echo "$name=$(openssl rand -hex 32)"
  done
  echo "ACCOUNTS_SECRET_KEY=$(openssl rand -base64 32)"
} > /etc/janus/production.env
```

Remplacez `janus.example` par le nom public de votre site, ici et dans la suite.

`ACCOUNTS_SECRET_KEY` chiffre les secrets des doubles vérifications : la perdre oblige chaque personne à refaire la sienne.

## 2. Premier démarrage

```bash
scripts/deploy.sh 1.0.0      # une version publiée ; il faut « gh », connecté à GitHub
alias janus='docker compose --env-file /etc/janus/production.env -f compose.yaml -f compose.production.yaml'
ADMIN_TOKEN_ENABLED=true janus up -d
```

Sans version publiée, construisez les images ici : `ADMIN_TOKEN_ENABLED=true janus up --build -d`.

Au premier démarrage, le service `certificates` crée les autorités et les clés dans des volumes séparés, puis la base est initialisée : superutilisateur, rôle des migrations, rôle de l'API.

Créez ensuite le premier compte de la plateforme, puis coupez le jeton d'administration :

```bash
janus exec -T api cat /etc/janus/tls/server-ca.crt > server-ca.crt
ADMIN_DEMO_TOKEN=$(sed -n 's/^ADMIN_DEMO_TOKEN=//p' /etc/janus/production.env)
curl --cacert server-ca.crt https://janus.example/api/platform/accounts \
  -H "Authorization: Bearer $ADMIN_DEMO_TOKEN" -H "Content-Type: application/json" \
  -d '{"login":"prenom.nom","displayName":"Prénom Nom"}'
janus up -d        # ADMIN_TOKEN_ENABLED vaut false par défaut : le jeton n'est plus accepté
```

La réponse contient un mot de passe provisoire, montré une seule fois. À la première connexion, la personne choisit le sien et active la double vérification.

### Installer une nouvelle version

`scripts/deploy.sh 1.1.0` vérifie l'origine des images, sauvegarde la base, démarre la version et attend qu'elle réponde. Si elle ne répond pas, la précédente reprend sa place. La version en service est notée dans `/etc/janus/production.env` (`JANUS_VERSION`). Publier une version : [CI_CD.md](CI_CD.md).

## 3. Certificat du site

Par défaut, le certificat vient de l'autorité privée de la plateforme : à réserver aux essais. Pour un nom public, déposez celui d'une autorité reconnue (chaîne complète) :

```bash
docker run --rm -v janus-rfid-platform_janus_tls_web:/web -v "$PWD/certificat:/in:ro" postgres:18 \
  bash -c 'install -m 0444 /in/fullchain.pem /web/web.crt && install -o 101 -m 0400 /in/privkey.pem /web/web.key && touch /web/external'
janus exec web nginx -s reload
```

Le fichier `external` empêche la plateforme de le remplacer. Son renouvellement vous revient. Les certificats privés (base, site d'essai) sont refaits par `janus up certificates` dans les 30 jours avant leur fin ; relancez alors `web` et `db`.

## 4. Mettre une borne ou un guichet en service

1. Dans **Équipements**, ajoutez-le : Janus montre une clé, une seule fois.
2. Installez sur l'équipement cette clé, l'adresse `https://janus.example:8444` et le certificat de l'autorité du serveur.
3. L'équipement tire sa clé privée, demande son certificat (`POST /api/equipment/me/credentials`) et reçoit un nouveau jeton. La clé de départ ne vaut plus rien dix minutes après.
4. Il renouvelle seul ses identifiants aux deux tiers de leur vie. Au-delà de 20 demandes en une heure, la plateforme répond `429` : un équipement qui boucle n'épuise pas l'autorité.

En cas de doute (réparation, clé vue par quelqu'un), **Donner une nouvelle clé** : l'ancienne et son certificat sont refusés aussitôt. En cas de vol, **Révoquer** : c'est définitif.

Pour une borne, le programme `janus-terminal` fait tout cela : [MISE_EN_SERVICE_BORNE.md](MISE_EN_SERVICE_BORNE.md). Pour un guichet, aucun programme n'est encore livré : ces étapes décrivent ce qu'il devra faire.

## 5. Sauvegardes

```bash
janus run --rm backup           # chaque nuit, par le planificateur de la machine
janus run --rm restore-check    # chaque semaine : restaure la plus récente et la compare à l'original
```

Une sauvegarde est chiffrée pour un destinataire. Sortez sa clé privée du serveur dès le premier jour, gardez-la en deux endroits sûrs, puis effacez-la ici :

```bash
janus run --rm --entrypoint cat certificates /tls/authorities/backup.key > backup.key
janus run --rm --entrypoint rm certificates /tls/authorities/backup.key
```

L'essai de restauration demande alors la clé. Sur un support monté dans `/media/cle` : `janus run --rm -v /media/cle:/cle:ro -e BACKUP_PRIVATE_KEY=/cle/backup.key restore-check`. Copiez aussi le volume `janus_backups` sur une autre machine : une sauvegarde qui brûle avec le serveur ne sert à rien. Les fichiers de plus de 35 jours sont effacés (`BACKUP_KEEP_DAYS`).

## 5 bis. Vente en ligne et titres numériques (prototype)

La vente en ligne est **fermée par défaut** en production. Ne l'ouvrez pas avant l'accord de l'encadrant, l'avis d'un juriste (ADR-019 §4) et un contrat avec un prestataire de paiement.

| Variable | Rôle |
|---|---|
| `ONLINE_SALES_ORGANIZATION` | Société qui vend en ligne ; vide, tout est fermé |
| `ONLINE_SALES_PUBLIC_URL` | Adresse du site en HTTPS, où le prestataire renvoie le voyageur |
| `PAYMENT_PROVIDER` | `FLOUCI` ; `SIMULATED` est refusé hors `Development` |
| `FLOUCI_PUBLIC_KEY`, `FLOUCI_PRIVATE_KEY` | Clés du compte marchand |
| `ONLINE_SALES_PASS_HOURS` | Durée d'un titre sans réseau, 48 heures par défaut |

`/tls/api/passes.key` signe tous les titres. Qui la copie peut en fabriquer. Elle ne quitte pas le serveur.

- **Remplacement prévu :** renommez-la `passes.key.previous`, relancez `init-certificates.sh` puis l'API. Les deux clés sont acceptées. Les téléphones renouvellent leur titre à la prochaine ouverture avec du réseau. Après deux jours, réimprimez les titres papier encore en cours, puis effacez l'ancienne.
- **Clé volée :** effacez-la sans la garder, puis faites de même. Tous les anciens titres sont refusés aussitôt, ceux des voyageurs honnêtes aussi : prévenez les contrôleurs, le temps que les téléphones voient le réseau.

## 6. Supervision

Prometheus et Grafana n'écoutent que sur la machine (`127.0.0.1:9090` et `127.0.0.1:3000`) : passez par un tunnel SSH.

Huit alertes sont prêtes ([`alerts.yml`](../monitoring/prometheus/alerts.yml)) : API arrêtée, erreurs, lenteur, base saturée, carte falsifiée, bornes sans listes, aucun passage en plein service, essais de connexion. Chacune dit quoi faire. Elles s'affichent dans Prometheus, onglet *Alerts* ; pour les recevoir, ajoutez un Alertmanager avec votre messagerie.

## 7. Vérifier un déploiement

`tests/test_transport_security.py` attaque la pile de l'extérieur : TLS, renvoi vers HTTPS, politique de contenu, certificats absents, volés, expirés ou falsifiés, base en clair, sauvegarde altérée. La CI le lance sur la pile de production dès qu'un changement touche le serveur, et toujours sur `main`.
