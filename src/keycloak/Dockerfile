# Zelvo's Keycloak: the upstream image plus Zelvo's extension (email one-time code sign-in and the
# "zelvo" login and email theme). The extension's tests run while the image is built.

# Maven files to start from: empty by default. CI passes the Maven repository it keeps in its cache
# as the build context "maven-seed" (docker build --build-context, Compose additional_contexts
# through compose.maven-seed.yaml), so the image build rarely asks Maven Central, which answers busy
# CI runners with 429 at times for half an hour (decided 2026-12-08).
FROM scratch AS maven-seed

FROM maven:3.10.0-eclipse-temurin-27 AS build
WORKDIR /src
# A short retry of 429 and 503 answers, so a refused download fails the build in a minute or two.
# Both names of the settings: Maven Resolver 1.x reads aether.connector.http.*, 2.x aether.transport.http.*.
ENV MAVEN_ARGS="-Daether.connector.http.retryHandler.count=2 -Daether.connector.http.retryHandler.interval=5000 -Daether.connector.http.retryHandler.serviceUnavailable=429,503 -Daether.transport.http.retryHandler.count=2 -Daether.transport.http.retryHandler.interval=5000 -Daether.transport.http.retryHandler.serviceUnavailable=429,503"
COPY pom.xml ./
# The Maven repository is a BuildKit cache mount, so local rebuilds keep what they downloaded; the
# seed's files are copied into it first. Full plugin coordinates: the short "dependency:" prefix
# makes Maven look the plugin up in Maven Central's plugin group metadata, and when that lookup
# fails the build stops with "No plugin found for prefix 'dependency'" (Dependabot PR #36).
RUN --mount=type=cache,id=zelvo-keycloak-maven,target=/root/.m2 \
    --mount=type=bind,from=maven-seed,target=/tmp/maven-seed \
    mkdir -p /root/.m2/repository \
    && cp -a -u /tmp/maven-seed/. /root/.m2/repository/ \
    && mvn -B -q org.apache.maven.plugins:maven-dependency-plugin:3.11.0:go-offline
COPY src ./src
RUN --mount=type=cache,id=zelvo-keycloak-maven,target=/root/.m2 \
    mvn -B -q verify

# Keep the version in step with keycloak.version in pom.xml (same patch version). Keycloak
# republishes images with security fixes as "<version>-<rebuild>" (for example 26.8.2-2); the
# libraries keep the plain version. CI checks the two match (scripts/check-keycloak-version.sh).
FROM keycloak/keycloak:26.8.2-3 AS keycloak

# Operating system security updates. The upstream image (Red Hat UBI 9 micro) has no package
# manager and can lag behind fixes, so its file system is upgraded from a full UBI 9 image using
# the image's own package database (the image scan then sees the real, updated versions).
FROM redhat/ubi9:9.9 AS os-updates
COPY --from=keycloak / /mnt/rootfs
RUN dnf upgrade --installroot /mnt/rootfs --releasever 9 --setopt install_weak_deps=false --nodocs -y \
 && dnf clean all --installroot /mnt/rootfs

# Same file system, settings and user as the upstream image.
FROM scratch
COPY --from=os-updates /mnt/rootfs /
COPY --from=build --chown=1000:0 /src/target/zelvo-keycloak-extensions-*.jar /opt/keycloak/providers/zelvo-keycloak-extensions.jar
# Task M3 (ASVS V6.2.4): the common-password blocklist for the realms' passwordBlacklist policy
# (100,000 passwords of 12 to 128 characters; see password-blacklists/README.md).
COPY --chown=1000:0 password-blacklists/zelvo-common-passwords.txt /opt/keycloak/data/password-blacklists/zelvo-common-passwords.txt
ENV LANG=en_US.UTF-8 \
    KC_RUN_IN_CONTAINER=true
USER 1000
EXPOSE 8080 8443 9000
ENTRYPOINT ["/opt/keycloak/bin/kc.sh"]
