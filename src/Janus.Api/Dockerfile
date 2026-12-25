# Contexte de build : racine du dépôt (le projet API référence src/Janus.Domain et Directory.Build.props).
#   docker build -f src/Janus.Api/Dockerfile .
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:5545bf4f5f5188257bfb050ddc66001bb2307f92d198d637108ffd9e397ec644 AS build
WORKDIR /src
# Restauration verrouillée : un paquet qui s'écarte des packages.lock.json arrête la construction.
ENV CI=true DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# 1. Restauration en couche séparée : invalidée uniquement si un fichier projet change.
COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src/Janus.Domain/Janus.Domain.csproj src/Janus.Domain/packages.lock.json src/Janus.Domain/
COPY src/Janus.CardSecurity/Janus.CardSecurity.csproj src/Janus.CardSecurity/packages.lock.json src/Janus.CardSecurity/
COPY src/Janus.Edge.Core/Janus.Edge.Core.csproj src/Janus.Edge.Core/packages.lock.json src/Janus.Edge.Core/
COPY src/Janus.Edge.Storage/Janus.Edge.Storage.csproj src/Janus.Edge.Storage/packages.lock.json src/Janus.Edge.Storage/
COPY src/Janus.Api/Janus.Api.csproj src/Janus.Api/packages.lock.json src/Janus.Api/
# Une connexion instable ne fait pas tout recommencer : les paquets reçus restent dans le cache de construction, d'un essai à l'autre.
RUN --mount=type=cache,target=/root/.local/share/NuGet/http-cache \
    n=0; until dotnet restore src/Janus.Api/Janus.Api.csproj; do \
      n=$((n + 1)); [ "$n" -lt 10 ] || exit 1; echo "Téléchargement interrompu, nouvel essai ($n)."; sleep 5; \
    done

# Modèle qui repère une photo explicite (ADR-019), trop lourd pour le dépôt : un paquet publié, reconnu à son empreinte.
ADD --checksum=sha256:e3357078a9f18c40d5c254f1396f47dcd46a2fbc819138b81f72087e17bec259 \
    https://files.pythonhosted.org/packages/fb/9e/a9b10a114931f52afff1e4b6af162b4f7cad59b01e02e54bd3e9ac67e6be/opennsfw_standalone-0.0.6-py3-none-any.whl \
    /models/opennsfw.zip

# 2. Sources et publication.
COPY src/Janus.Domain/ src/Janus.Domain/
COPY src/Janus.CardSecurity/ src/Janus.CardSecurity/
COPY src/Janus.Edge.Core/ src/Janus.Edge.Core/
COPY src/Janus.Edge.Storage/ src/Janus.Edge.Storage/
COPY src/Janus.Api/ src/Janus.Api/
# Réseau de démonstration et ses noms en arabe, embarqués dans l'assemblage (chargés en Development uniquement).
COPY docs/data/lignes-demo-grand-tunis.json docs/data/noms-arabes-demo.json docs/data/
RUN dotnet publish src/Janus.Api/Janus.Api.csproj -c Release -o /out --no-restore -p:ExplicitModelPackage=/models/opennsfw.zip \
    # SQLite et l'analyse des photos sont livrés pour une vingtaine de systèmes : l'image garde les deux qui peuvent les faire tourner.
    && find /out/runtimes -mindepth 1 -maxdepth 1 ! -name linux-x64 ! -name linux-arm64 -exec rm -rf {} +

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:e83845da0084bbd5e7ec2caf16a003804bfe8758096e83bb6490e3b4081f432b AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /out ./
# Dossier de la borne de démonstration : le volume monté ici hérite de ce propriétaire et de ces droits.
RUN install -d -o "$APP_UID" -m 0700 /var/lib/janus
USER $APP_UID
ENTRYPOINT ["dotnet","Janus.Api.dll"]
