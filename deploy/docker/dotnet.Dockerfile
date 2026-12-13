# syntax=docker/dockerfile:1
# One recipe for every .NET service. PROJECT picks the project under backend/src, for example
#   docker build -f deploy/docker/dotnet.Dockerfile --build-arg PROJECT=TradeStation.Api .
# The runtime image is Microsoft's ASP.NET image running as its built-in non-root "app" user.

ARG DOTNET_VERSION=8.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG PROJECT
WORKDIR /src
COPY backend/global.json backend/Directory.Build.props backend/Directory.Packages.props backend/.editorconfig ./
COPY backend/src/ ./src/
RUN test -n "${PROJECT}" || (echo "Set --build-arg PROJECT=<project name>" >&2; exit 1)
# Optional: behind a TLS-inspecting proxy, pass its CA so NuGet can connect. It is used for this
# step only and never stored in the image:
#   docker build --secret id=extra_ca,src=/path/to/corporate-ca.pem ...
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    --mount=type=secret,id=extra_ca,required=false \
    if grep -q "BEGIN CERTIFICATE" /run/secrets/extra_ca 2>/dev/null; then \
      cat /etc/ssl/certs/ca-certificates.crt /run/secrets/extra_ca > /tmp/ca.crt; \
      export SSL_CERT_FILE=/tmp/ca.crt; \
    fi; \
    dotnet restore "src/${PROJECT}/${PROJECT}.csproj"
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish "src/${PROJECT}/${PROJECT}.csproj" -c Release --no-restore -o /app /p:UseAppHost=false \
 && printf '#!/bin/sh\nexec dotnet /app/%s.dll "$@"\n' "${PROJECT}" > /app/entrypoint.sh \
 && chmod 0755 /app/entrypoint.sh

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime
ARG PROJECT
ARG VERSION=0.1.0
LABEL org.opencontainers.image.title="Chenthur TradeStation ${PROJECT}" \
      org.opencontainers.image.vendor="Chenthur Info Tech" \
      org.opencontainers.image.version="${VERSION}"
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /app
COPY --from=build /app ./
COPY --chmod=0755 deploy/docker/healthcheck.sh /usr/local/bin/healthcheck
USER app
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=5 CMD ["healthcheck", "/health/live"]
ENTRYPOINT ["/app/entrypoint.sh"]
