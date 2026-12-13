<#
.SYNOPSIS
    Backs up the TradeStation database of a running Docker Compose install (Windows).
.DESCRIPTION
    Writes a PostgreSQL custom-format dump. The dump does NOT contain the encryption keys: keep a copy
    of .env (separately protected) with your backups, or the restored data is unreadable.
.EXAMPLE
    .\scripts\backup.ps1                       # backups\tradestation-<UTC timestamp>.dump
.EXAMPLE
    .\scripts\backup.ps1 -Path D:\backups\ts.dump
#>
[CmdletBinding()]
param([string]$Path)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
if (-not $Path) { $Path = Join-Path 'backups' ("tradestation-{0}.dump" -f (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')) }
$folder = Split-Path -Parent $Path
if ($folder -and -not (Test-Path $folder)) { New-Item -ItemType Directory -Path $folder | Out-Null }
$tmp = "/tmp/backup-$PID.dump"

# The dump is copied out with 'docker compose cp': piping binary output through PowerShell corrupts it.
docker compose exec -T postgres pg_dump -U postgres -d tradestation --format=custom "--file=$tmp"
if ($LASTEXITCODE -ne 0) { throw 'pg_dump failed. Is the stack running? (docker compose ps)' }
docker compose cp "postgres:$tmp" $Path | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Copying the dump out of the container failed.' }
docker compose exec -T postgres rm -f $tmp | Out-Null
$size = [math]::Round((Get-Item $Path).Length / 1KB, 1)
Write-Host "Backup written: $Path ($size KB)"
Write-Host 'Reminder: back up .env too (it holds the keys that decrypt stored credentials).'
