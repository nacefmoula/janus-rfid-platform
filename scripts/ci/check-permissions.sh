#!/usr/bin/env bash
# Compare les permissions demandées par une application construite à la liste acceptée : une dépendance ne peut pas en ajouter en silence.
#   check-permissions.sh <controle|voyageur> <fichier .apk>
set -euo pipefail

app=$1 apk=$2
accepted=$(grep -v '^#' "$(dirname "$0")/permissions/$app.txt" | sort)
tool=$(find "${ANDROID_HOME:?}/build-tools" -name aapt2 | sort -V | tail -1)
found=$("$tool" dump badging "$apk" | sed -n "s/^uses-permission: name='\([^']*\)'.*/\1/p" | sort -u)

if ! diff <(echo "$accepted") <(echo "$found"); then
  echo "Les permissions de $app ont changé (« > » : ajoutée, « < » : retirée). Si c'est voulu, corrigez scripts/ci/permissions/$app.txt." >&2
  exit 1
fi
echo "$app : $(wc -l <<< "$found") permissions, comme prévu."
