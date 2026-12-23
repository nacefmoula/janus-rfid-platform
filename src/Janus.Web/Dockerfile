# ==========================================
# Étape 1 : Compilation du projet Angular
# ==========================================
FROM node:22-alpine AS build
WORKDIR /app

# Dépendances : toujours celles de package-lock.json. Le node_modules du poste n'entre pas dans l'image (.dockerignore) :
# il peut dater d'une autre version ou d'un autre système.
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts

# Sources
COPY . .

# Compilation de production Angular
RUN npm run build -- --configuration production

# ==========================================
# Étape 2 : Image d'exécution Nginx allégée et durcie (non-root)
# ==========================================
FROM nginx:1.30-alpine AS runtime

# Préparation des répertoires d'exécution, mise à jour de sécurité des paquets OS Alpine et permissions non-root
RUN apk update && \
    apk upgrade --no-cache && \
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
