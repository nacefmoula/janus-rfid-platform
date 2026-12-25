#!/usr/bin/env bash
# ==============================================================================
# JANUS RFID — Certificats et clés de la plateforme (ADR-012)
# ==============================================================================
# Lancé par le service « certificates » de Docker Compose, dans l'image postgres:18 (elle contient openssl), avant les autres.
# Rejouable : ce qui existe et reste valable n'est pas touché. Rien de secret ne sort des volumes, rien n'est écrit dans le dépôt.
#
# /tls/authorities  autorité des serveurs (clé privée), pour refaire leurs certificats ; monté nulle part ailleurs
# /tls/web          nginx : son certificat, sa clé, et l'autorité des équipements (certificat seul)
# /tls/api          API : autorité des équipements (certificat et clé), clé des listes signées, autorité des serveurs (certificat seul)
# /tls/db           PostgreSQL : son certificat et sa clé
# /tls/backup       sauvegardes : certificat du destinataire, et l'autorité des serveurs (certificat seul)
#
# Sauvegardes : la clé qui les ouvre naît dans /tls/authorities/backup.key. En production, copiez-la hors du serveur puis effacez-la
# ici ; elle n'est pas refaite tant que /tls/backup/recipient.crt existe. Ou déposez dès le départ le certificat de votre propre clé.
#
# WEB_NAMES : noms et adresses du site, séparés par des virgules (localhost par défaut).
# Pour un vrai nom de domaine, déposez web.crt (chaîne complète) et web.key d'une autorité publique dans /tls/web : ils sont gardés
# tant que le fichier /tls/web/external existe, et leur renouvellement vous revient.
# ==============================================================================
set -euo pipefail

TLS_ROOT="${TLS_ROOT:-/tls}"
WEB_NAMES="${WEB_NAMES:-localhost}"
SERVER_DAYS=397
AUTHORITY_DAYS=3650
RENEW_BEFORE_SECONDS=$((30 * 24 * 3600))
WEB_UID="${WEB_UID:-101}"
API_UID="${API_UID:-1654}"
DB_UID="${DB_UID:-999}"

umask 077
WORK="$(mktemp -d)"
trap 'rm -rf "${WORK}"' EXIT

new_key() {
    openssl genpkey -quiet -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$1"
}

still_valid() {
    [[ -s "$1" ]] && openssl x509 -in "$1" -noout -checkend "${RENEW_BEFORE_SECONDS}" >/dev/null 2>&1
}

new_authority() {
    local name="$1" key="$2" certificate="$3"
    new_key "${key}"
    openssl req -x509 -new -key "${key}" -sha256 -days "${AUTHORITY_DAYS}" -subj "/O=Janus/CN=${name}" \
        -addext "basicConstraints=critical,CA:TRUE,pathlen:0" -addext "keyUsage=critical,keyCertSign,cRLSign" -out "${certificate}"
}

# Écrit un fichier d'un coup, avec son propriétaire et ses droits : un service ne lit jamais une moitié de clé.
publish() {
    local source="$1" target="$2" owner="$3" mode="$4"
    install -m "${mode}" -o "${owner}" -g "${owner}" "${source}" "${target}.new"
    mv -f "${target}.new" "${target}"
}

new_server_certificate() {
    local names="$1" key="$2" certificate="$3" san="" name
    IFS=',' read -ra parts <<< "${names}"
    for name in "${parts[@]}"; do
        name="${name//[[:space:]]/}"
        [[ -z "${name}" ]] && continue
        if [[ ! "${name}" =~ ^[A-Za-z0-9.*:-]+$ ]]; then
            echo "ERROR: '${name}' is not a host name nor an address." >&2
            exit 1
        fi
        if [[ "${name}" =~ ^[0-9.]+$ ]] || [[ "${name}" == *:* ]]; then san+=",IP:${name}"; else san+=",DNS:${name}"; fi
    done
    [[ -z "${san}" ]] && { echo "ERROR: no name given for a server certificate." >&2; exit 1; }
    new_key "${key}"
    openssl req -new -key "${key}" -subj "/O=Janus" -out "${WORK}/server.csr"
    printf 'basicConstraints=critical,CA:FALSE\nkeyUsage=critical,digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=critical%s\n' "${san}" > "${WORK}/server.ext"
    openssl x509 -req -in "${WORK}/server.csr" -CA "${TLS_ROOT}/authorities/server-ca.crt" -CAkey "${TLS_ROOT}/authorities/server-ca.key" \
        -sha256 -days "${SERVER_DAYS}" -extfile "${WORK}/server.ext" -out "${certificate}" 2>/dev/null
}

mkdir -p "${TLS_ROOT}"/{authorities,web,api,db,backup}
chmod 0700 "${TLS_ROOT}/authorities"
chmod 0755 "${TLS_ROOT}"/{web,api,db,backup}

if [[ ! -s "${TLS_ROOT}/authorities/server-ca.key" ]]; then
    echo "==> Autorité des serveurs"
    new_authority "Janus servers" "${WORK}/ca.key" "${WORK}/ca.crt"
    publish "${WORK}/ca.key" "${TLS_ROOT}/authorities/server-ca.key" 0 0400
    publish "${WORK}/ca.crt" "${TLS_ROOT}/authorities/server-ca.crt" 0 0444
    rm -f "${TLS_ROOT}/db/server.crt"
    [[ -e "${TLS_ROOT}/web/external" ]] || rm -f "${TLS_ROOT}/web/web.crt"
fi
publish "${TLS_ROOT}/authorities/server-ca.crt" "${TLS_ROOT}/api/server-ca.crt" 0 0444
publish "${TLS_ROOT}/authorities/server-ca.crt" "${TLS_ROOT}/backup/server-ca.crt" 0 0444

if [[ ! -s "${TLS_ROOT}/api/equipment-ca.key" ]]; then
    echo "==> Autorité des équipements"
    new_authority "Janus equipment" "${WORK}/equipment-ca.key" "${WORK}/equipment-ca.crt"
    publish "${WORK}/equipment-ca.crt" "${TLS_ROOT}/api/equipment-ca.crt" 0 0444
    publish "${WORK}/equipment-ca.key" "${TLS_ROOT}/api/equipment-ca.key" "${API_UID}" 0400
fi
publish "${TLS_ROOT}/api/equipment-ca.crt" "${TLS_ROOT}/web/equipment-ca.crt" 0 0444

if [[ ! -s "${TLS_ROOT}/api/lists.key" ]]; then
    echo "==> Clé des listes signées"
    new_key "${WORK}/lists.key"
    publish "${WORK}/lists.key" "${TLS_ROOT}/api/lists.key" "${API_UID}" 0400
fi

if [[ ! -s "${TLS_ROOT}/api/passes.key" ]]; then
    echo "==> Clé des titres numériques"
    new_key "${WORK}/passes.key"
    publish "${WORK}/passes.key" "${TLS_ROOT}/api/passes.key" "${API_UID}" 0400
fi

if [[ ! -s "${TLS_ROOT}/backup/recipient.crt" ]]; then
    echo "==> Clé des sauvegardes"
    new_key "${WORK}/backup.key"
    openssl req -x509 -new -key "${WORK}/backup.key" -sha256 -days "${AUTHORITY_DAYS}" -subj "/O=Janus/CN=Janus backups" \
        -addext "basicConstraints=critical,CA:FALSE" -addext "keyUsage=critical,keyAgreement" -out "${WORK}/recipient.crt"
    publish "${WORK}/backup.key" "${TLS_ROOT}/authorities/backup.key" 0 0400
    publish "${WORK}/recipient.crt" "${TLS_ROOT}/backup/recipient.crt" 0 0444
fi

if ! still_valid "${TLS_ROOT}/db/server.crt"; then
    echo "==> Certificat de la base de données"
    new_server_certificate "db" "${WORK}/db.key" "${WORK}/db.crt"
    publish "${WORK}/db.key" "${TLS_ROOT}/db/server.key" "${DB_UID}" 0400
    publish "${WORK}/db.crt" "${TLS_ROOT}/db/server.crt" 0 0444
fi

if [[ -e "${TLS_ROOT}/web/external" ]]; then
    still_valid "${TLS_ROOT}/web/web.crt" || echo "WARNING: the external web certificate is missing or expires within 30 days." >&2
elif ! still_valid "${TLS_ROOT}/web/web.crt" || [[ "$(cat "${TLS_ROOT}/web/names" 2>/dev/null || true)" != "${WEB_NAMES}" ]]; then
    echo "==> Certificat du site (${WEB_NAMES})"
    new_server_certificate "${WEB_NAMES}" "${WORK}/web.key" "${WORK}/web.crt"
    publish "${WORK}/web.key" "${TLS_ROOT}/web/web.key" "${WEB_UID}" 0400
    publish "${WORK}/web.crt" "${TLS_ROOT}/web/web.crt" 0 0444
    printf '%s' "${WEB_NAMES}" > "${WORK}/names"
    publish "${WORK}/names" "${TLS_ROOT}/web/names" 0 0444
fi

echo "==> Certificats prêts."
