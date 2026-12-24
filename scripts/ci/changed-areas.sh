#!/usr/bin/env bash
# Dit quelles parties du projet un changement touche, pour ne lancer que les contrôles utiles.
#   changed-areas.sh <commit de départ>   Sans commit de départ (branche principale, lancement à la main) : tout.
# Écrit « nom=true|false » pour GITHUB_OUTPUT. Dans le doute, une partie est contrôlée.
set -euo pipefail

dotnet=false web=false mobile=false stack=false

if [[ -z "${1:-}" ]]; then
  dotnet=true web=true mobile=true stack=true
else
  while IFS= read -r file; do
    case "$file" in
      docs/data/*) dotnet=true stack=true ;;
      docs/* | *.md | .github/ISSUE_TEMPLATE/* | .github/CODEOWNERS | .github/dependabot.yml | .gitleaks.toml) ;;
      src/Janus.Web/*) web=true stack=true ;;
      tests/web/*) web=true ;;
      mobile/*) mobile=true ;;
      src/* | tests/Janus.*) dotnet=true stack=true ;;
      deploy/borne/* | scripts/ci/package-terminal.sh) stack=true ;;
      compose*.yaml | monitoring/* | simulator/* | tests/*.py | .env.example) stack=true ;;
      *) dotnet=true web=true mobile=true stack=true ;;
    esac
  done < <(git diff --name-only "$1"...HEAD)
fi

printf '%s\n' "dotnet=$dotnet" "web=$web" "mobile=$mobile" "stack=$stack"
