#!/usr/bin/env bash
# Installe une version publiée de Janus sur ce serveur, ou revient à la précédente si elle ne démarre pas.
#
#   scripts/deploy.sh 1.4.0
#
# Dans l'ordre : l'origine des images est prouvée, la base est sauvegardée, la version démarre et répond. Sinon, l'ancienne reprend sa
# place : une migration ne fait qu'ajouter, la version précédente sait donc lire la base (docs/CI_CD.md).
set -euo pipefail

readonly REPOSITORY=nacefmoula/janus-rfid-platform
readonly IMAGES=(janus-api janus-web)

fail() { echo "Arrêt : $*" >&2; exit 1; }
say() { echo "==> $*"; }

version=${1:-}
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] || fail "donnez une version publiée, par exemple : scripts/deploy.sh 1.4.0"

settings=${JANUS_ENV_FILE:-/etc/janus/production.env}
[[ -r "$settings" ]] || fail "$settings est introuvable. Voir docs/DEPLOIEMENT.md, étape 1."
command -v gh > /dev/null || fail "l'outil « gh » manque : il vérifie l'origine des images (https://cli.github.com)."

cd "$(dirname "$0")/.."
janus() { JANUS_VERSION=$1 docker compose --env-file "$settings" -f compose.yaml -f compose.production.yaml "${@:2}"; }
start() { janus "$1" up --detach --no-build --wait --wait-timeout "${JANUS_START_SECONDS:-180}"; }

previous=$(sed -n 's/^JANUS_VERSION=//p' "$settings")

for image in "${IMAGES[@]}"; do
  say "Origine de $image $version"
  gh attestation verify "oci://ghcr.io/${REPOSITORY%/*}/$image:$version" --repo "$REPOSITORY" \
    --signer-workflow "$REPOSITORY/.github/workflows/release.yml" > /dev/null || fail "$image $version ne vient pas de la chaîne de publication de Janus."
done

say "Téléchargement de la version $version"
janus "$version" pull --quiet db-migrator api web

if [[ -n "$previous" ]]; then
  say "Sauvegarde de la base, avant la version $version"
  janus "$previous" run --rm backup
fi

say "Démarrage de la version $version"
if start "$version"; then
  { grep -v '^JANUS_VERSION=' "$settings" || true; echo "JANUS_VERSION=$version"; } > "$settings.new"
  chmod --reference="$settings" "$settings.new"
  mv "$settings.new" "$settings"
  say "Janus $version est en service."
  exit 0
fi

janus "$version" logs --tail 60 db-migrator api web >&2 || true
[[ -n "$previous" ]] || fail "la version $version ne démarre pas, et aucune version précédente n'est connue."
say "La version $version ne démarre pas : retour à la version $previous"
start "$previous" || fail "la version $previous ne redémarre pas non plus. La sauvegarde vient d'être faite : voir docs/DEPLOIEMENT.md, étape 5."
fail "la version $version a été refusée. Janus $previous est de nouveau en service."
