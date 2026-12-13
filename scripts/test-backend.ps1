<#
.SYNOPSIS
  Runs the backend quality gate: build (warnings as errors), all test suites, format check and
  EF model/migration drift check. Same steps as CI.

.DESCRIPTION
  Requirements:
    - .NET 8 SDK 8.0.400 or later 8.0.x (https://dotnet.microsoft.com/download/dotnet/8.0)
    - PostgreSQL 16 for the integration, security and contract tests. Either:
        * pass -StartPostgres to run a throwaway container with Docker Desktop, or
        * point TS_TEST_POSTGRES (or -PostgresConnection) at a server where the user may CREATE DATABASE.
      Each test class creates and drops its own database (named ts_test_*).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\test-backend.ps1 -StartPostgres

.EXAMPLE
  $env:TS_TEST_POSTGRES = "Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=postgres"
  pwsh scripts/test-backend.ps1
#>
[CmdletBinding()]
param(
    [switch]$StartPostgres,
    [string]$PostgresConnection = $env:TS_TEST_POSTGRES,
    [switch]$SkipDatabaseTests
)

$ErrorActionPreference = 'Stop'
$backend = Join-Path (Join-Path $PSScriptRoot '..') 'backend'
Set-Location $backend
$results = New-Object System.Collections.Generic.List[string]

function Invoke-Step([string]$Name, [scriptblock]$Command) {
    Write-Host ""
    Write-Host "==> $Name" -ForegroundColor Cyan
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Command
    if ($LASTEXITCODE -ne 0) {
        $results.Add("FAIL  $Name")
        Write-Host ""
        $results | ForEach-Object { Write-Host $_ }
        throw "$Name failed (exit code $LASTEXITCODE)."
    }
    $results.Add(("PASS  {0} ({1:N0}s)" -f $Name, $watch.Elapsed.TotalSeconds))
}

# --- Prerequisites -------------------------------------------------------------------------------
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The dotnet CLI was not found. Install the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0"
}
$sdks = (& dotnet --list-sdks) -join "`n"
if ($sdks -notmatch '(?m)^8\.0\.([4-9]\d\d)') {
    throw "A .NET 8 SDK 8.0.400 or later is required (see backend/global.json). Installed SDKs:`n$sdks"
}

if ($StartPostgres) {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw "-StartPostgres needs Docker Desktop." }
    & docker rm -f ts-test-postgres 2>$null | Out-Null
    Invoke-Step 'Start PostgreSQL 16 test container (port 55432)' {
        docker run -d --name ts-test-postgres -e POSTGRES_PASSWORD=postgres -p 127.0.0.1:55432:5432 postgres:16-alpine | Out-Null
    }
    $PostgresConnection = 'Host=localhost;Port=55432;Username=postgres;Password=postgres;Database=postgres'
    $ready = $false
    for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
        & docker exec ts-test-postgres pg_isready -U postgres 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $ready = $true } else { Start-Sleep -Seconds 1 }
    }
    if (-not $ready) { throw "PostgreSQL did not become ready within 60 seconds." }
}

if (-not $PostgresConnection) {
    $PostgresConnection = 'Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=postgres'
}
$env:TS_TEST_POSTGRES = $PostgresConnection

if (-not $SkipDatabaseTests) {
    $hostName = 'localhost'; $port = 5432
    if ($PostgresConnection -match '(?i)Host=([^;]+)') { $hostName = $Matches[1] }
    if ($PostgresConnection -match '(?i)Port=(\d+)') { $port = [int]$Matches[1] }
    $tcp = New-Object System.Net.Sockets.TcpClient
    try {
        $connected = $tcp.ConnectAsync($hostName, $port).Wait(3000)
    } catch { $connected = $false } finally { $tcp.Dispose() }
    if (-not $connected) {
        throw "Cannot reach PostgreSQL at ${hostName}:${port}. Use -StartPostgres, set TS_TEST_POSTGRES, or pass -SkipDatabaseTests."
    }
}

# --- Gate ----------------------------------------------------------------------------------------
Invoke-Step 'Restore local tools (dotnet-ef)' { dotnet tool restore }
Invoke-Step 'Build, Release, warnings as errors' { dotnet build TradeStation.sln -c Release --nologo }
Invoke-Step 'Unit tests' { dotnet test tests/TradeStation.UnitTests -c Release --no-build --nologo }
if (-not $SkipDatabaseTests) {
    Invoke-Step 'Integration tests (PostgreSQL)' { dotnet test tests/TradeStation.IntegrationTests -c Release --no-build --nologo }
    Invoke-Step 'Security tests (PostgreSQL)' { dotnet test tests/TradeStation.SecurityTests -c Release --no-build --nologo }
    Invoke-Step 'Contract tests (PostgreSQL)' { dotnet test tests/TradeStation.ContractTests -c Release --no-build --nologo }
}
Invoke-Step 'Formatting (dotnet format --verify-no-changes)' { dotnet format TradeStation.sln --verify-no-changes --no-restore }
Invoke-Step 'EF Core model matches migrations' {
    dotnet ef migrations has-pending-model-changes --project src/TradeStation.Infrastructure --startup-project src/TradeStation.Infrastructure
}

if ($StartPostgres) { & docker rm -f ts-test-postgres 2>$null | Out-Null }

Write-Host ""
Write-Host "Backend gate passed:" -ForegroundColor Green
$results | ForEach-Object { Write-Host "  $_" }
