#!/usr/bin/env bash
# ==============================================================================
# JANUS RFID — Essai de restauration d'une sauvegarde (ADR-012)
# ==============================================================================
#   docker compose run --rm restore-check [janus-AAAAMMJJTHHMMSSZ]     (la plus récente par défaut)
#
# Une sauvegarde qui n'a jamais été restaurée n'en est pas une. Ce script la déchiffre, la restaure dans un PostgreSQL jetable, sans
# réseau, et compare chaque table à la liste prise au moment de la copie. La base en service n'est jamais touchée.
# ==============================================================================
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backups}"
PRIVATE_KEY="${BACKUP_PRIVATE_KEY:-/keys/backup.key}"
SCRIPTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK="$(mktemp -d /var/lib/postgresql/restore-XXXXXX)"
chown postgres:postgres "${WORK}"
export PGDATA="${WORK}/data" PGHOST="${WORK}" PGUSER=postgres PGDATABASE=restored

NAME="${1:-}"
if [[ -z "${NAME}" ]]; then
    NAME="$(find "${BACKUP_DIR}" -maxdepth 1 -name 'janus-*.manifest.cms' -printf '%f\n' | sort | tail -1)"
    NAME="${NAME%.manifest.cms}"
fi
if [[ ! "${NAME}" =~ ^janus-[0-9]{8}T[0-9]{6}Z$ ]] || [[ ! -s "${BACKUP_DIR}/${NAME}.dump.cms" ]] || [[ ! -s "${BACKUP_DIR}/${NAME}.manifest.cms" ]]; then
    echo "ERROR: no such backup in ${BACKUP_DIR}: '${NAME}'" >&2
    exit 1
fi

decrypt() {
    openssl cms -decrypt -binary -inform DER -inkey "${PRIVATE_KEY}" -in "${BACKUP_DIR}/${NAME}.$1.cms"
}

as_postgres() {
    gosu postgres "$@"
}

cleanup() {
    as_postgres pg_ctl stop -m immediate >/dev/null 2>&1 || true
    as_postgres rm -rf "${WORK}"
}
trap cleanup EXIT

echo "==> Essai de restauration de ${NAME}"
decrypt manifest > "${WORK}/expected"
chown -R postgres:postgres "${WORK}"
as_postgres initdb --auth=trust --encoding=UTF8 --locale-provider=builtin --locale=C.UTF-8 >/dev/null
as_postgres pg_ctl start -w -l "${WORK}/log" -o "-c listen_addresses='' -c unix_socket_directories='${WORK}' -c fsync=off -c full_page_writes=off" >/dev/null
as_postgres createdb restored
decrypt dump | as_postgres pg_restore --no-owner --no-privileges --exit-on-error --dbname=restored
as_postgres psql -X -A -t -q -F ' ' -v ON_ERROR_STOP=1 -f "${SCRIPTS}/postgres/manifest.sql" > "${WORK}/found"

if ! diff -u "${WORK}/expected" "${WORK}/found"; then
    echo "ERROR: the restored database differs from the original (see above)." >&2
    exit 1
fi
echo "==> Restauration réussie : $(wc -l < "${WORK}/found") tables et $(awk '{ rows += $2 } END { printf "%d", rows }' "${WORK}/found") lignes identiques à l'original."
