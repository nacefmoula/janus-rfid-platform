#!/usr/bin/env bash
# Installe ou met à jour le programme de la borne sur cette machine Linux. À lancer en root, depuis l'archive décompressée.
#   sudo ./install.sh
# Rejouable : les réglages, l'identité et le journal de la borne ne sont jamais touchés.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
target=/opt/janus-terminal
settings=/etc/janus-terminal

[[ $EUID -eq 0 ]] || { echo "À lancer en root : sudo $0" >&2; exit 1; }
[[ -x "$here/janus-terminal" ]] || { echo "Le programme n'est pas à côté de ce script : décompressez toute l'archive." >&2; exit 1; }

[[ -e /usr/share/zoneinfo/Africa/Tunis ]] || { echo "Les fuseaux horaires manquent : apt install tzdata" >&2; exit 1; }

id -u janus-terminal > /dev/null 2>&1 || useradd --system --user-group --home-dir /nonexistent --shell /usr/sbin/nologin janus-terminal
getent group janus-vehicle > /dev/null || groupadd --system janus-vehicle
install -d -m 0755 "$target" "$settings"
install -d -m 0700 -o janus-terminal -g janus-terminal /var/lib/janus-terminal

# Le nouveau programme prend la place de l'ancien d'un coup : une borne en marche garde le sien jusqu'à son redémarrage.
for file in janus-terminal libe_sqlite3.so appsettings.json; do
  mode=0644; [[ $file == janus-terminal ]] && mode=0755
  install -m "$mode" "$here/$file" "$target/$file.new"
  mv -f "$target/$file.new" "$target/$file"
done
[[ -e "$settings/appsettings.json" ]] || install -m 0644 "$here/appsettings.exemple.json" "$settings/appsettings.json"

# « janus-terminal » dans un terminal : le même programme, avec le compte et les réglages du service.
cat > /usr/local/sbin/janus-terminal << 'WRAPPER'
#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "À lancer en root : sudo janus-terminal $*" >&2; exit 1; }
if [[ -r /etc/janus-terminal/environment ]]; then set -a; . /etc/janus-terminal/environment; set +a; fi
cd /
exec runuser -u janus-terminal -- /opt/janus-terminal/janus-terminal "$@"
WRAPPER
chmod 0755 /usr/local/sbin/janus-terminal

[[ -d /etc/polkit-1/rules.d ]] && install -m 0644 "$here/50-janus-terminal.rules" /etc/polkit-1/rules.d/50-janus-terminal.rules
install -m 0644 "$here/janus-vehicle.conf" /etc/tmpfiles.d/janus-vehicle.conf
systemd-tmpfiles --create /etc/tmpfiles.d/janus-vehicle.conf
install -m 0644 "$here/janus-terminal.service" /etc/systemd/system/janus-terminal.service
systemctl daemon-reload
if systemctl is-active --quiet janus-terminal; then
  systemctl restart janus-terminal
  echo "Borne mise à jour et redémarrée."
else
  cat << 'NEXT'
Programme installé. Ensuite :
  1. Réglages     /etc/janus-terminal/appsettings.json (avec un lecteur : apt install pcscd)
  2. Certificat   copiez celui du serveur : /etc/janus-terminal/server-ca.crt
  3. Essai        echo DOTNET_ENVIRONMENT=Development | sudo tee /etc/janus-terminal/environment
                  (obligatoire tant que le pilote des vraies cartes n'existe pas)
  4. Identité     sudo janus-terminal enroll
  5. Contrôle     sudo janus-terminal check
  6. Démarrage    sudo systemctl enable --now janus-terminal
NEXT
fi
