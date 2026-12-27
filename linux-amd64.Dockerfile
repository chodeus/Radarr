# syntax=docker/dockerfile:1@sha256:572cebbc2b15e6f84c077742952674889cb63cd5e9b80abdffcbe587b6f19183
# check=skip=InvalidDefaultArgInFrom
ARG UPSTREAM_IMAGE
ARG UPSTREAM_TAG
ARG UPSTREAM_DIGEST

FROM ${UPSTREAM_IMAGE}:${UPSTREAM_TAG}@${UPSTREAM_DIGEST}
EXPOSE 7878
ARG IMAGE_STATS
ENV IMAGE_STATS=${IMAGE_STATS}
# Radarr reads its settings from Radarr__ variables: errors in this build never go to its developers.
ENV Radarr__Log__AnalyticsEnabled=false

RUN apk add --no-cache libintl sqlite-libs icu-libs

ARG VERSION
ARG VERSION_BRANCH
ARG PACKAGE_VERSION=${VERSION}

# radarr.tar.gz comes from ./build.sh compile.
RUN --mount=type=bind,source=radarr.tar.gz,target=/tmp/radarr.tar.gz \
    mkdir "${APP_DIR}/bin" && \
    tar xzf /tmp/radarr.tar.gz -C "${APP_DIR}/bin" --strip-components=1 && \
    rm -rf "${APP_DIR}/bin/Radarr.Update" && \
    echo -e "PackageVersion=${PACKAGE_VERSION}\nPackageAuthor=[chodeus](https://github.com/chodeus)\nUpdateMethod=Docker\nBranch=${VERSION_BRANCH}" > "${APP_DIR}/package_info" && \
    chmod -R u=rwX,go=rX "${APP_DIR}"

COPY root/ /
RUN find /etc/s6-overlay/s6-rc.d -name "run*" -execdir chmod +x {} +
