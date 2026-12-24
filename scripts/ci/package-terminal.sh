#!/usr/bin/env bash
# Prépare l'archive d'installation de la borne : le programme avec .NET, sans rien à installer d'autre.
#   package-terminal.sh <version> <linux-x64|linux-arm64> <dossier de sortie>     Écrit le chemin de l'archive sur la sortie standard.
set -euo pipefail

version="$1" target="$2" out="$(mkdir -p "$3" && cd "$3" && pwd)"
cd "$(dirname "$0")/../.."
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
name="janus-terminal-$version-$target"

# Restauration verrouillée une fois pour les deux architectures ; la publication n'ajoute plus rien.
CI=true dotnet restore src/Janus.Edge.Terminal -p:SelfContained=true --verbosity quiet >&2
CI=true dotnet publish src/Janus.Edge.Terminal --configuration Release --runtime "$target" --no-restore "-p:Version=$version" --output "$work/publish" --verbosity quiet >&2

mkdir "$work/$name"
cp "$work"/publish/{janus-terminal,libe_sqlite3.so,appsettings.json} deploy/borne/* "$work/$name/"
tar --create --gzip --file "$out/$name.tar.gz" --directory "$work" --sort=name --owner=0 --group=0 --numeric-owner "$name"
echo "$out/$name.tar.gz"
