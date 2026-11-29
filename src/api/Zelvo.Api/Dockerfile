# syntax=docker/dockerfile:1
# Build context: repository root.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/api/Zelvo.Api/Zelvo.Api.csproj src/api/Zelvo.Api/
COPY src/api/Zelvo.Data/Zelvo.Data.csproj src/api/Zelvo.Data/
COPY src/api/Zelvo.Search/Zelvo.Search.csproj src/api/Zelvo.Search/
COPY src/api/Zelvo.Tickets/Zelvo.Tickets.csproj src/api/Zelvo.Tickets/
COPY src/api/Zelvo.Workflows/Zelvo.Workflows.csproj src/api/Zelvo.Workflows/
COPY src/api/Zelvo.Integrations/Zelvo.Integrations.csproj src/api/Zelvo.Integrations/
COPY src/api/Zelvo.Notifications/Zelvo.Notifications.csproj src/api/Zelvo.Notifications/
COPY src/api/Zelvo.Channels/Zelvo.Channels.csproj src/api/Zelvo.Channels/
COPY src/api/Zelvo.Connectors/Zelvo.Connectors.csproj src/api/Zelvo.Connectors/
COPY src/api/Zelvo.Scripts/Zelvo.Scripts.csproj src/api/Zelvo.Scripts/
COPY src/api/Zelvo.Scripts.Engine/Zelvo.Scripts.Engine.csproj src/api/Zelvo.Scripts.Engine/
COPY src/api/Zelvo.Ai/Zelvo.Ai.csproj src/api/Zelvo.Ai/
COPY src/api/Zelvo.Secrets/Zelvo.Secrets.csproj src/api/Zelvo.Secrets/
COPY src/api/Zelvo.Observability/Zelvo.Observability.csproj src/api/Zelvo.Observability/
COPY src/api/Zelvo.Licensing.Abstractions/Zelvo.Licensing.Abstractions.csproj src/api/Zelvo.Licensing.Abstractions/
COPY src/api/Zelvo.Licensing/Zelvo.Licensing.csproj src/api/Zelvo.Licensing/
RUN dotnet restore src/api/Zelvo.Api/Zelvo.Api.csproj
COPY src/api/Zelvo.Api/ src/api/Zelvo.Api/
COPY src/api/Zelvo.Data/ src/api/Zelvo.Data/
COPY src/api/Zelvo.Search/ src/api/Zelvo.Search/
COPY src/api/Zelvo.Tickets/ src/api/Zelvo.Tickets/
COPY src/api/Zelvo.Workflows/ src/api/Zelvo.Workflows/
COPY src/api/Zelvo.Integrations/ src/api/Zelvo.Integrations/
COPY src/api/Zelvo.Notifications/ src/api/Zelvo.Notifications/
COPY src/api/Zelvo.Channels/ src/api/Zelvo.Channels/
COPY src/api/Zelvo.Connectors/ src/api/Zelvo.Connectors/
COPY src/api/Zelvo.Scripts/ src/api/Zelvo.Scripts/
COPY src/api/Zelvo.Scripts.Engine/ src/api/Zelvo.Scripts.Engine/
COPY src/api/Zelvo.Ai/ src/api/Zelvo.Ai/
COPY src/api/Zelvo.Secrets/ src/api/Zelvo.Secrets/
COPY src/api/Zelvo.Observability/ src/api/Zelvo.Observability/
COPY src/api/Zelvo.Licensing.Abstractions/ src/api/Zelvo.Licensing.Abstractions/
COPY src/api/Zelvo.Licensing/ src/api/Zelvo.Licensing/
# Release builds (task F6; the release pipeline sets these): ZELVO_RELEASE=true is the release
# licensing build, ZELVO_BUILD_WATERMARK the customer's watermark for a per-customer build, and
# ZELVO_OBFUSCATE=true obfuscates Zelvo's assemblies (build/obfuscar) and removes their symbols.
ARG ZELVO_RELEASE=false
ARG ZELVO_BUILD_WATERMARK=
ARG ZELVO_OBFUSCATE=false
RUN dotnet publish src/api/Zelvo.Api/Zelvo.Api.csproj -c Release -o /app --no-restore -p:UseAppHost=false \
    -p:ZelvoRelease="$ZELVO_RELEASE" -p:ZelvoBuildWatermark="$ZELVO_BUILD_WATERMARK"
COPY dotnet-tools.json ./
COPY build/obfuscar/ build/obfuscar/
RUN mkdir -p /obfuscation && if [ "$ZELVO_OBFUSCATE" = "true" ]; then \
      build/obfuscar/obfuscate.sh /app /obfuscation/Mapping.txt; fi

# The obfuscation mapping, for the release pipeline only (docker build --target obfuscation-map
# --output ...); it is never part of the image.
FROM scratch AS obfuscation-map
COPY --from=build /obfuscation/ /

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Task F4: the updates volume (packages and the inbox) starts owned by the API's user.
RUN mkdir -p /var/lib/zelvo/updates/packages /var/lib/zelvo/updates/inbox /var/lib/zelvo/updates/status \
    && chown -R "$APP_UID" /var/lib/zelvo
# Non-root user provided by the .NET base image.
USER $APP_UID
# `migrate` as the first argument applies database migrations and exits (see MigrateCommand).
ENTRYPOINT ["dotnet", "Zelvo.Api.dll"]
