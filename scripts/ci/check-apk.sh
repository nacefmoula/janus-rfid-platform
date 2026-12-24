#!/usr/bin/env bash
# Vérifie une application construite :
#   - ses permissions sont celles de la liste acceptée : une dépendance ne peut pas en ajouter en silence ;
#   - les images qu'elle demande par leur nom sont toujours là : la réduction de l'application publiée enlève celles qu'elle croit inutiles.
#   check-apk.sh <controle|voyageur> <fichier .apk>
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

if [[ "$app" == voyageur ]]; then
  file=$("$tool" dump resources "$apk" | grep -A1 'drawable/ic_notification' | grep -oE 'res/[^ ]+\.xml' | head -1 || true)
  size=$([[ -n "$file" ]] && unzip -p "$apk" "$file" | wc -c || echo 0)
  if ((size < 200)); then
    echo "L'icône des rappels manque dans l'application : Android refuserait toute notification (res/raw/keep.xml)." >&2
    exit 1
  fi
  echo "$app : icône des rappels présente ($size octets)."
fi
