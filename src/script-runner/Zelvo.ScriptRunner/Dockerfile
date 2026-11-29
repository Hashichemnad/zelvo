# syntax=docker/dockerfile:1
# Build context: repository root. Zelvo's script-runner service (task X1, module 28).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/script-runner/Zelvo.ScriptRunner/Zelvo.ScriptRunner.csproj src/script-runner/Zelvo.ScriptRunner/
COPY src/api/Zelvo.Scripts.Engine/Zelvo.Scripts.Engine.csproj src/api/Zelvo.Scripts.Engine/
COPY src/api/Zelvo.Licensing.Abstractions/Zelvo.Licensing.Abstractions.csproj src/api/Zelvo.Licensing.Abstractions/
COPY src/api/Zelvo.Licensing/Zelvo.Licensing.csproj src/api/Zelvo.Licensing/
COPY src/api/Zelvo.Observability/Zelvo.Observability.csproj src/api/Zelvo.Observability/
RUN dotnet restore src/script-runner/Zelvo.ScriptRunner/Zelvo.ScriptRunner.csproj
COPY src/script-runner/Zelvo.ScriptRunner/ src/script-runner/Zelvo.ScriptRunner/
COPY src/api/Zelvo.Scripts.Engine/ src/api/Zelvo.Scripts.Engine/
COPY src/api/Zelvo.Licensing.Abstractions/ src/api/Zelvo.Licensing.Abstractions/
COPY src/api/Zelvo.Licensing/ src/api/Zelvo.Licensing/
COPY src/api/Zelvo.Observability/ src/api/Zelvo.Observability/
# Release builds (task F6; the release pipeline sets these), as for the other .NET images.
ARG ZELVO_RELEASE=false
ARG ZELVO_BUILD_WATERMARK=
ARG ZELVO_OBFUSCATE=false
RUN dotnet publish src/script-runner/Zelvo.ScriptRunner/Zelvo.ScriptRunner.csproj -c Release -o /app --no-restore -p:UseAppHost=false \
    -p:ZelvoRelease="$ZELVO_RELEASE" -p:ZelvoBuildWatermark="$ZELVO_BUILD_WATERMARK"
COPY dotnet-tools.json ./
COPY build/obfuscar/ build/obfuscar/
RUN mkdir -p /obfuscation && if [ "$ZELVO_OBFUSCATE" = "true" ]; then \
      build/obfuscar/obfuscate.sh /app /obfuscation/Mapping.txt; fi

# The obfuscation mapping, for the release pipeline only; never part of the image.
FROM scratch AS obfuscation-map
COPY --from=build /obfuscation/ /

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Non-root user provided by the .NET base image; the runner writes nothing to disk.
USER $APP_UID
ENTRYPOINT ["dotnet", "Zelvo.ScriptRunner.dll"]
