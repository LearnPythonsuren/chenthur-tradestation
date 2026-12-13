# 0008. Stay on .NET 8 as specified; plan the move to .NET 10 LTS

- Status: Accepted, review due before the first production release
- Date: 2026-12-12

## Context

The product spec mandates .NET 8. Microsoft ended support for .NET 8 (and .NET 9) on
10 November 2026: there are no further security patches. .NET 10 is the current long-term support
release, supported until November 2028.

Sources:
- Microsoft .NET blog, ".NET 8 and .NET 9 end of support":
  https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/
- .NET support policy: https://dotnet.microsoft.com/platform/support/policy

## Decision

- Build Phase 0/1 on .NET 8 (SDK 8.0.4xx, ASP.NET Core 8, EF Core 8), as the spec requires.
- Keep the target framework in one place (`backend/Directory.Build.props`) and package versions in
  `backend/Directory.Packages.props`, so the upgrade is a small, reviewable change.
- Ask the product owner to approve moving to .NET 10 LTS before any production deployment.

## Consequences

- Until the upgrade, runtime vulnerabilities found after November 2026 will not be patched by
  Microsoft. Do not expose a .NET 8 deployment to the internet for production use.
- The upgrade touches: target framework, ASP.NET Core/EF Core/Npgsql package versions, the Docker
  base images (`mcr.microsoft.com/dotnet/*:10.0`), `global.json`, and CI. The test suites
  (194 backend tests, end-to-end checks) are the safety net.
