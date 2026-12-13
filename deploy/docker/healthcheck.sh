#!/bin/bash
# Container health probe for the .NET services. The ASP.NET runtime image ships neither curl nor
# wget, so this speaks just enough HTTP over bash's /dev/tcp to read the status line.
# Usage: healthcheck [/health/live|/health/ready]
set -euo pipefail
path="${1:-/health/live}"
port="${ASPNETCORE_HTTP_PORTS:-8080}"
port="${port%%[;,]*}"
exec 3<>"/dev/tcp/127.0.0.1/${port}"
printf 'GET %s HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' "${path}" >&3
IFS= read -r -t 5 status <&3
[[ "${status}" == *" 200 "* ]]
