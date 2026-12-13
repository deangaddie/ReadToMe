# .NET SDK floor

`global.json` names the lowest .NET SDK that builds the repo (`sdk.version`), with
`"rollForward": "latestFeature"` so any newer 11.0 SDK, in any feature band, also works. It never
rolls to another minor version such as 11.1.

## What the floor is for

The host runs on whichever ASP.NET Core shared framework is installed beside the SDK, and each SDK
ships with a known runtime (SDK 11.0.101 carries runtime 11.0.1). A floor set to the first SDK that
carries a patched runtime keeps dev machines off a runtime with known CVEs. A machine below the floor stops with "SDK not found" instead of building
and running the host on the vulnerable runtime.

## When to raise it

Raise the floor when a .NET patch release fixes security issues: set it to the first SDK that
carries the patched runtime (the release notes list "SDKs that include … runtimes"). Leave it alone
for patch releases without security fixes. The policy was agreed in triage (#608, #615).

Example: 11.0.1 (2026-12-08) fixed 24 CVEs, 15 in ASP.NET Core, so the floor went from `11.0.100`
to `11.0.101`.

## CI

CI installs the latest `11.0.x` (`actions/setup-dotnet`, `.github/workflows/ci.yml`), so it is
always on the newest runtime whatever the floor says. The floor matters for dev machines.
