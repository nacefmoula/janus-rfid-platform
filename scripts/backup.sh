#!/usr/bin/env bash
# ==============================================================================
# JANUS RFID — Sauvegarde chiffrée de la base (ADR-012)
# ==============================================================================
#   docker compose run --rm backup          (à lancer chaque nuit par le planificateur de la machine)
#
# Une seule image de la base : la copie et la liste de contrôle (scripts/postgres/manifest.sql) voient les mêmes lignes. Rien n'est
# écrit en clair : le chiffrement (CMS, AES-256-GCM) se fait à la volée, pour le certificat du destinataire. Ce serveur n'a pas besoin
# de la clé privée, à garder ailleurs : sans elle, personne ne lit une sauvegarde.
# ==============================================================================
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backups}"
RECIPIENT="${BACKUP_RECIPIENT:-/etc/janus/tls/recipient.crt}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-35}"
SCRIPTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [[ ! "${KEEP_DAYS}" =~ ^[1-9][0-9]{0,3}$ ]]; then
    echo "ERROR: BACKUP_KEEP_DAYS must be a number of days between 1 and 9999." >&2
    exit 1
fi
if ! openssl x509 -in "${RECIPIENT}" -noout -checkend 0 >/dev/null; then
    echo "ERROR: the certificate of the backup recipient is missing or expired: ${RECIPIENT}" >&2
    exit 1
fi

umask 077
NAME="janus-$(date -u +%Y%m%dT%H%M%SZ)"
TARGET="${BACKUP_DIR}/${NAME}"
trap 'rm -f "${TARGET}".*.partial' EXIT

encrypt() {
    openssl cms -encrypt -binary -stream -aes-256-gcm -outform DER -recip "${RECIPIENT}" -keyopt ecdh_kdf_md:sha256 -out "$1.partial"
}

# La transaction qui donne l'image reste ouverte jusqu'à la fin de la copie.
coproc SESSION { psql -X -A -t -q -F ' ' -v ON_ERROR_STOP=1; }
exec {ask}>&"${SESSION[1]}" {answer}<&"${SESSION[0]}"
session_pid="${SESSION_PID}"
echo 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SELECT pg_export_snapshot();' >&"${ask}"
if ! read -r -t 60 snapshot <&"${answer}" || [[ -z "${snapshot}" ]]; then
    echo "ERROR: the database did not answer." >&2
    exit 1
fi

pg_dump --format=custom --compress=zstd:3 --snapshot="${snapshot}" | encrypt "${TARGET}.dump.cms"
printf '\\i %s\nCOMMIT;\n\\q\n' "${SCRIPTS}/postgres/manifest.sql" >&"${ask}"
exec {ask}>&-
MANIFEST="$(cat <&"${answer}")"
wait "${session_pid}"
if [[ -z "${MANIFEST}" ]]; then
    echo "ERROR: the database holds no table." >&2
    exit 1
fi
printf '%s\n' "${MANIFEST}" | encrypt "${TARGET}.manifest.cms"

# Le nom définitif n'apparaît que sur des fichiers complets.
for part in dump manifest; do
    mv "${TARGET}.${part}.cms.partial" "${TARGET}.${part}.cms"
done
find "${BACKUP_DIR}" -maxdepth 1 -type f -name 'janus-*.cms' -mtime "+${KEEP_DAYS}" -delete

echo "==> Sauvegarde ${NAME} : $(wc -l <<< "${MANIFEST}") tables, $(stat -c %s "${TARGET}.dump.cms") octets chiffrés."
sha256sum "${TARGET}.dump.cms" "${TARGET}.manifest.cms"
