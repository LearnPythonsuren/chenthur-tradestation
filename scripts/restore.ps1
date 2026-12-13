<#
.SYNOPSIS
    Restores a dump made by backup.ps1 or backup.sh into the running Docker Compose install (Windows).
.DESCRIPTION
    REPLACES all current data. Use the .env that belongs to the backup: data encrypted with other keys
    cannot be read, and sessions signed with other keys are invalid.
.EXAMPLE
    .\scripts\restore.ps1 backups\tradestation-20261213T040000Z.dump
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Path,
    [switch]$Yes
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Path)) { throw "Backup file not found: $Path" }
$Path = (Resolve-Path $Path).Path
Set-Location (Split-Path -Parent $PSScriptRoot)
if (-not $Yes) {
    $answer = Read-Host "Replace ALL current TradeStation data with $Path? Type 'restore' to continue"
    if ($answer -ne 'restore') { Write-Host 'Cancelled.'; exit 1 }
}

$appServices = @('api', 'realtime', 'marketdata-worker', 'history-worker', 'analytics-worker', 'strategy-worker', 'execution-worker', 'frontend')
$tmp = "/tmp/restore-$PID.dump"
Write-Host 'Stopping application services...'
docker compose stop @appServices | Out-Null
docker compose cp $Path "postgres:$tmp" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Copying the backup into the container failed.' }
Write-Host 'Restoring...'
docker compose exec -T postgres pg_restore -U postgres -d tradestation --clean --if-exists --single-transaction --exit-on-error $tmp
if ($LASTEXITCODE -ne 0) { throw 'pg_restore failed; the database was left unchanged (single transaction). Start the stack again with: docker compose up -d' }
docker compose exec -T postgres rm -f $tmp | Out-Null
Write-Host 'Starting the stack...'
docker compose up -d --no-build --wait --wait-timeout 300 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The stack did not become healthy after the restore. Check: docker compose ps' }
Write-Host 'Restore complete.'
