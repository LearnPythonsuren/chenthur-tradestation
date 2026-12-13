# syntax=docker/dockerfile:1
# Builds the React app and serves it with unprivileged nginx, which also proxies /api and /hubs
# so the browser talks to a single origin (same-site refresh cookie, no CORS).

FROM node:22-alpine AS build
WORKDIR /src
COPY frontend/package.json frontend/package-lock.json ./
# Optional corporate proxy CA for this step only (see dotnet.Dockerfile).
RUN --mount=type=cache,id=npm,target=/root/.npm \
    --mount=type=secret,id=extra_ca,required=false \
    if grep -q "BEGIN CERTIFICATE" /run/secrets/extra_ca 2>/dev/null; then \
      export NODE_EXTRA_CA_CERTS=/run/secrets/extra_ca; \
    fi; \
    npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build && find dist -name '*.map' -delete

FROM nginxinc/nginx-unprivileged:1.30-alpine AS runtime
ARG VERSION=0.1.0
LABEL org.opencontainers.image.title="Chenthur TradeStation web" \
      org.opencontainers.image.vendor="Chenthur Info Tech" \
      org.opencontainers.image.version="${VERSION}"
# Only TS_* variables are substituted into the template, so nginx's own $variables are untouched.
ENV NGINX_ENVSUBST_FILTER=^TS_ \
    TS_TRUSTED_PROXY_CIDR=127.0.0.1/32 \
    TS_API_UPSTREAM=http://api:8080 \
    TS_REALTIME_UPSTREAM=http://realtime:8080
COPY deploy/nginx/templates/ /etc/nginx/templates/
COPY deploy/nginx/security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY deploy/nginx/proxy.conf /etc/nginx/snippets/proxy.conf
COPY --from=build /src/dist /usr/share/nginx/html
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=3 CMD ["wget", "-q", "-O", "/dev/null", "http://127.0.0.1:8080/healthz"]
