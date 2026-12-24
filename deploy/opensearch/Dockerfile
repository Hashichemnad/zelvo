# syntax=docker/dockerfile:1
# Zelvo's OpenSearch: the official image plus the official ICU analysis plugin, which the Arabic
# and English analysers need (Unicode normalisation and folding: diacritics, letter forms,
# Arabic-Indic digits). See docs/architecture/search.md.
#
# The plugin is downloaded from the OpenSearch artifact repository by default. For mirrored or
# offline builds, put the plugin zip at plugins/analysis-icu.zip (git-ignored); it must be the
# build for this exact OpenSearch version.

FROM opensearchproject/opensearch:3.10.1
COPY plugins/ /tmp/zelvo-plugins/
RUN if [ -f /tmp/zelvo-plugins/analysis-icu.zip ]; then \
      /usr/share/opensearch/bin/opensearch-plugin install --batch file:///tmp/zelvo-plugins/analysis-icu.zip; \
    else \
      /usr/share/opensearch/bin/opensearch-plugin install --batch analysis-icu; \
    fi

# OpenSearch 3.10.1 ships kafka-clients 4.3.1 in its security plugin, with two critical advisories
# (GHSA-ppj6-m59w-vr92, GHSA-7xcv-9qfj-9q57) fixed in 4.3.2. Zelvo does not use the Kafka audit
# sink it is there for, but the image must not carry the library. Remove this block when an
# OpenSearch release brings 4.3.2 or newer: the rm fails the build then, as a reminder.
ADD --chown=1000:1000 --chmod=644 \
    --checksum=sha256:edaf0818414a61a98d1d2e58d6966be8c9f780cef6ded2ffbab10dd841b2bfb8 \
    https://repo1.maven.org/maven2/org/apache/kafka/kafka-clients/4.3.2/kafka-clients-4.3.2.jar \
    /usr/share/opensearch/plugins/opensearch-security/
RUN rm /usr/share/opensearch/plugins/opensearch-security/kafka-clients-4.3.1.jar
