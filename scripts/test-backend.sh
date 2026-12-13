#!/usr/bin/env bash
# Backend quality gate: build (warnings as errors), all test suites, format check, EF drift check.
# Same steps as CI. Usage:
#   scripts/test-backend.sh                  # uses TS_TEST_POSTGRES or localhost:5432 postgres/postgres
#   scripts/test-backend.sh --start-postgres # throwaway PostgreSQL 16 container on 127.0.0.1:55432
#   scripts/test-backend.sh --skip-db        # unit tests, format and drift checks only
set -euo pipefail

start_pg=0; skip_db=0
for arg in "$@"; do
  case "$arg" in
    --start-postgres) start_pg=1 ;;
    --skip-db) skip_db=1 ;;
    *) echo "unknown option: $arg" >&2; exit 2 ;;
  esac
done

cd "$(dirname "$0")/../backend"
command -v dotnet >/dev/null || { echo "Install the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0" >&2; exit 1; }
dotnet --list-sdks | grep -Eq '^8\.0\.[4-9][0-9]{2}' || { echo ".NET 8 SDK 8.0.400+ required. Installed:" >&2; dotnet --list-sdks >&2; exit 1; }

if [[ $start_pg == 1 ]]; then
  docker rm -f ts-test-postgres >/dev/null 2>&1 || true
  docker run -d --name ts-test-postgres -e POSTGRES_PASSWORD=postgres -p 127.0.0.1:55432:5432 postgres:16-alpine >/dev/null
  trap 'docker rm -f ts-test-postgres >/dev/null 2>&1 || true' EXIT
  for _ in $(seq 60); do docker exec ts-test-postgres pg_isready -U postgres >/dev/null 2>&1 && break; sleep 1; done
  export TS_TEST_POSTGRES="Host=localhost;Port=55432;Username=postgres;Password=postgres;Database=postgres"
fi
export TS_TEST_POSTGRES="${TS_TEST_POSTGRES:-Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=postgres}"

results=()
step() {
  local name="$1"; shift
  echo; echo "==> $name"
  local start=$SECONDS
  if "$@"; then results+=("PASS  $name ($((SECONDS - start))s)"); else
    results+=("FAIL  $name"); printf '%s\n' "${results[@]}"; exit 1; fi
}

step "Restore local tools (dotnet-ef)" dotnet tool restore
step "Build, Release, warnings as errors" dotnet build TradeStation.sln -c Release --nologo
step "Unit tests" dotnet test tests/TradeStation.UnitTests -c Release --no-build --nologo
if [[ $skip_db == 0 ]]; then
  step "Integration tests (PostgreSQL)" dotnet test tests/TradeStation.IntegrationTests -c Release --no-build --nologo
  step "Security tests (PostgreSQL)" dotnet test tests/TradeStation.SecurityTests -c Release --no-build --nologo
  step "Contract tests (PostgreSQL)" dotnet test tests/TradeStation.ContractTests -c Release --no-build --nologo
fi
step "Formatting (dotnet format --verify-no-changes)" dotnet format TradeStation.sln --verify-no-changes --no-restore
step "EF Core model matches migrations" dotnet ef migrations has-pending-model-changes \
  --project src/TradeStation.Infrastructure --startup-project src/TradeStation.Infrastructure

echo; echo "Backend gate passed:"; printf '  %s\n' "${results[@]}"
