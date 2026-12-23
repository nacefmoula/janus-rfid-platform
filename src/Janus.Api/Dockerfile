# Contexte de build : racine du dépôt (le projet API référence src/Janus.Domain et Directory.Build.props).
#   docker build -f src/Janus.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Laisse de côté les paquets qui ne servent qu'au développement (voir Janus.Api.csproj).
ENV JANUS_IMAGE_BUILD=true

# 1. Restauration en couche séparée : invalidée uniquement si un fichier projet change.
COPY Directory.Build.props ./
COPY src/Janus.Domain/Janus.Domain.csproj src/Janus.Domain/
COPY src/Janus.CardSecurity/Janus.CardSecurity.csproj src/Janus.CardSecurity/
COPY src/Janus.Edge.Core/Janus.Edge.Core.csproj src/Janus.Edge.Core/
COPY src/Janus.Edge.Storage/Janus.Edge.Storage.csproj src/Janus.Edge.Storage/
COPY src/Janus.Api/Janus.Api.csproj src/Janus.Api/
# Une connexion instable ne fait pas tout recommencer : les paquets reçus restent dans le cache de construction, d'un essai à l'autre.
RUN --mount=type=cache,target=/root/.local/share/NuGet/http-cache \
    n=0; until dotnet restore src/Janus.Api/Janus.Api.csproj; do \
      n=$((n + 1)); [ "$n" -lt 10 ] || exit 1; echo "Téléchargement interrompu, nouvel essai ($n)."; sleep 5; \
    done

# 2. Sources et publication.
COPY src/Janus.Domain/ src/Janus.Domain/
COPY src/Janus.CardSecurity/ src/Janus.CardSecurity/
COPY src/Janus.Edge.Core/ src/Janus.Edge.Core/
COPY src/Janus.Edge.Storage/ src/Janus.Edge.Storage/
COPY src/Janus.Api/ src/Janus.Api/
# Lot 7.1a : réseau de démonstration embarqué dans l'assemblage (chargé en Development uniquement).
COPY docs/data/lignes-demo-grand-tunis.json docs/data/
RUN dotnet publish src/Janus.Api/Janus.Api.csproj -c Release -o /out --no-restore \
    # SQLite (mémoire de la borne) est livré pour une vingtaine de systèmes : l'image garde les deux qui peuvent la faire tourner.
    && find /out/runtimes -mindepth 1 -maxdepth 1 ! -name linux-x64 ! -name linux-arm64 -exec rm -rf {} +

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /out ./
# Dossier de la borne de démonstration : le volume monté ici hérite de ce propriétaire et de ces droits.
RUN install -d -o "$APP_UID" -m 0700 /var/lib/janus
USER $APP_UID
ENTRYPOINT ["dotnet","Janus.Api.dll"]
