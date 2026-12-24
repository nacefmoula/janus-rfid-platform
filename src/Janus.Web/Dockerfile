# ==========================================
# Étape 1 : Compilation du projet Angular
# ==========================================
FROM --platform=$BUILDPLATFORM node:25-alpine@sha256:bdf2cca6fe3dabd014ea60163eca3f0f7015fbd5c7ee1b0e9ccb4ced6eb02ef4 AS build
WORKDIR /app

# Dépendances : toujours celles de package-lock.json. Le node_modules du poste n'entre pas dans l'image (.dockerignore) :
# il peut dater d'une autre version ou d'un autre système.
# Une connexion instable ne fait pas tout recommencer : les paquets reçus restent dans le cache de construction, d'un essai à l'autre.
COPY package.json package-lock.json scripts/check-packages.mjs ./
RUN --mount=type=cache,target=/root/.npm \
    n=0; until npm ci --ignore-scripts --prefer-offline --no-audit --no-fund --maxsockets=5 && node check-packages.mjs; do \
      n=$((n + 1)); [ "$n" -lt 10 ] || exit 1; echo "Téléchargement interrompu, nouvel essai ($n)."; sleep 5; \
    done

# Sources
COPY . .

# Compilation de production Angular
RUN npm run build -- --configuration production

# ==========================================
# Étape 2 : Image d'exécution Nginx allégée et durcie (non-root)
# ==========================================
FROM nginx:1.30-alpine@sha256:83cc137be6094da4a311e2882a048eb15d463ff06250f4c05dd611d27468bdce AS runtime

# Préparation des répertoires d'exécution, mise à jour de sécurité des paquets OS Alpine et permissions non-root
RUN n=0; until apk upgrade --no-cache; do n=$((n + 1)); [ "$n" -lt 10 ] || exit 1; sleep 5; done; \
    touch /run/nginx.pid && \
    chown -R nginx:nginx /run/nginx.pid /var/cache/nginx /var/log/nginx

# Copie des fichiers statiques compilés (détenus par root, lecture seule pour nginx)
COPY --from=build /app/dist/janus.web/browser /usr/share/nginx/html

# Configuration Nginx (détenue par root, lecture seule pour nginx)
COPY nginx/default.conf /etc/nginx/conf.d/default.conf
COPY nginx/site.conf nginx/tls.conf nginx/security-headers.conf nginx/api-proxy.conf /etc/nginx/janus/

# Bascule sur l'utilisateur non-root nginx (UID 101)
USER nginx

# Les certificats (/etc/janus/tls) sont montés à l'exécution : voir scripts/init-certificates.sh.
EXPOSE 8080 8443 8444

HEALTHCHECK --interval=15s --timeout=3s --retries=3 \
  CMD wget --quiet --tries=1 --spider http://127.0.0.1:8080/ || exit 1

CMD ["nginx", "-g", "daemon off;"]
