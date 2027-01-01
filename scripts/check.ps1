<#
.SYNOPSIS
The PR gate: runs the stages CI runs, in the same order, and stops at the first failure.

.DESCRIPTION
Stages, in order (each one is a separate named step in .github/workflows/ci.yml):

  1. dotnet build              the whole solution
  2. API contract              api-types.ps1 -NoBuild: the host's OpenAPI document into src/Read2Me.Web/src/app/api/
                               openapi.json, then schema.d.ts from it (ADR 0017); prints when either file changed,
                               and the web check's typecheck then fails any web code the change breaks
  3. build-web.ps1 -Check      format:check + lint + typecheck + icons:check + help:check + bun tests + build into wwwroot/app
  4. unit tests                src/Read2Me.Tests
  5. E2E in Chromium           src/Read2Me.E2eTests with R2M_E2E_BROWSER=chromium, the whole suite; the test that writes
                               openapi.json is xunit-explicit, so only stage 2 (--explicit only) runs it
  6. E2E in Firefox            the browser tests only (Tests/Web) with R2M_E2E_BROWSER=firefox; the API and
                               host tests never open a browser, so Chromium's pass already covers them

Both E2E stages start the built test app itself (scripts/e2e-stage.ps1), not `dotnet test`, whose link to the app is
where the gate used to hang (#725). CI, the unit tests and the API contract still use `dotnet test`. The console shows
the totals and any failed tests; the app's full output, host log lines included, goes to a file.

Before any stage it compares the working tree and branch with main's merge base and, when a dependency file changed
(package.json, a lockfile, bunfig.toml, .npmrc, nuget.config, Directory.Packages.props, requirements.txt, uv.lock, a
Dockerfile or compose digest; the list is in scripts/dependency-files.ps1), prints a prominent warning to run
scripts/review-deps.ps1 first, then carries on. A warning only, never a block.

Before any stage it also removes credential-looking environment variables (TOKEN, SECRET, GH_*, NPM_*, ... ; the list is
in scripts/credential-variables.ps1) from its own process, so no stage inherits them, prints how many and their names, and puts them back at the end.

Before the E2E stages it installs any Playwright browser the driver wants that is not in the Playwright cache
yet (Firefox on first use; Chromium too on a fresh machine). The cache is PLAYWRIGHT_BROWSERS_PATH when set,
else Playwright's per-OS default.

One deliberate difference from CI: this builds Debug by default (what the IDE builds) while CI builds Release.
Pass -Configuration Release to match CI exactly.

Pass -SkipInstall to skip `bun install` when node_modules is already current (local loops).

When an E2E stage fails, the traces and screenshots its failing tests left under the test bin's
artifacts/ folder are copied to .artifacts/e2e/<yyyyMMdd-HHmmss>-<browser>/ at the repo root (git-ignored), and
the path is printed. The copies outlive later test runs and builds; only the newest 10 run folders are kept.
A failed stage also keeps the app's full output and xunit's results, in run/.

An E2E stage still running after -E2eTimeoutMinutes (default 3; a stage takes about half a minute) is a hang: the
gate saves the process table, and with dotnet-dump installed a dump of the test app, into hang/ beside them; then it
kills the app and its child processes and fails the stage (#725). When dotnet-dump is missing, the gate says so before
the first stage and carries on.

.EXAMPLE
pwsh scripts/check.ps1                 # before opening a PR

.EXAMPLE
pwsh scripts/check.ps1 -SkipInstall    # the local loop, dependencies already installed
#>
#Requires -Version 7
[CmdletBinding()]
param(
    [switch]$SkipInstall,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [ValidateRange(1, 120)]
    [int]$E2eTimeoutMinutes = 3
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'src/Read2Me.slnx'
$unitTests = Join-Path $repoRoot 'src/Read2Me.Tests'
$e2eTests = Join-Path $repoRoot 'src/Read2Me.E2eTests'
$e2eBin = Join-Path $e2eTests "bin/$Configuration/net11.0"
$e2eApp = Join-Path $e2eBin "Read2Me.E2eTests$($IsWindows ? '.exe' : '')"
$playwrightDriver = Join-Path $e2eBin 'playwright.ps1'
$browsersManifest = Join-Path $e2eBin '.playwright/package/browsers.json'
$e2eBinArtifacts = Join-Path $e2eBin 'artifacts'
$keptE2eRuns = Join-Path $repoRoot '.artifacts/e2e'
$keptRunLimit = 10

$stages = @()
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

# Runs one named stage. The scriptblock either throws or leaves $LASTEXITCODE set by the native command it ran;
# both end the gate here, naming the stage.
function Invoke-Stage {
    param([string]$Name, [scriptblock]$Body)
    $n = $script:stages.Count + 1
    Write-Host ''
    Write-Host "== [$n] $Name" -ForegroundColor Cyan
    $started = $script:stopwatch.Elapsed
    $global:LASTEXITCODE = 0
    $reason = $null
    try {
        & $Body
        if ($LASTEXITCODE -ne 0) { $reason = "exit $LASTEXITCODE" }
    }
    catch {
        $reason = $_.Exception.Message
    }
    $elapsed = ($script:stopwatch.Elapsed - $started).ToString('mm\:ss')
    if ($reason) { throw "Stage [$n] $Name failed after ${elapsed}: $reason" }
    $script:stages += "[$n] $Name ($elapsed)"
}

# Where Playwright keeps its browsers: the override, or the per-OS default the driver uses.
function Get-PlaywrightBrowsersPath {
    if ($env:PLAYWRIGHT_BROWSERS_PATH) { return $env:PLAYWRIGHT_BROWSERS_PATH }
    if ($IsWindows) { return Join-Path $env:LOCALAPPDATA 'ms-playwright' }
    if ($IsMacOS) { return Join-Path $HOME 'Library/Caches/ms-playwright' }
    return Join-Path $HOME '.cache/ms-playwright'
}

# Installs every browser the gate launches whose revision folder is missing from the cache. The revision
# comes from the driver's own browsers.json, so a Microsoft.Playwright upgrade re-installs on its first run.
function Install-MissingPlaywrightBrowsers {
    param([string[]]$Browsers)
    foreach ($file in $playwrightDriver, $browsersManifest) {
        if (-not (Test-Path $file)) { throw "$file is missing; the dotnet build stage should have produced it." }
    }
    $manifest = Get-Content -Raw $browsersManifest | ConvertFrom-Json
    $cache = Get-PlaywrightBrowsersPath
    $missing = @()
    foreach ($name in $Browsers) {
        $entry = $manifest.browsers | Where-Object name -eq $name
        if (-not $entry) { throw "browsers.json has no '$name' entry: $browsersManifest" }
        if (-not (Test-Path (Join-Path $cache "$name-$($entry.revision)"))) { $missing += $name }
    }
    if ($missing.Count -eq 0) {
        Write-Host "Playwright browsers present in $cache ($($Browsers -join ', '))."
        return
    }
    Write-Host ">> playwright install $($missing -join ' ')  (first use; into $cache)"
    & $playwrightDriver install @missing
    if ($LASTEXITCODE -ne 0) { throw "playwright install $($missing -join ' ') failed ($LASTEXITCODE)" }
}

# Copies the artifact files a failed E2E run wrote to a timestamped run folder under .artifacts/e2e, keeping their
# paths (a test's are in <browser>-<process id>/<test name>/), then prunes to the newest $keptRunLimit run folders. Only
# files written since the run started go: each test process has its own folder, so earlier runs' files are still there.
function Save-E2eArtifacts {
    param([string]$Browser, [datetime]$Since)
    $runFiles = @(Get-ChildItem $e2eBinArtifacts -File -Recurse -ErrorAction SilentlyContinue |
        Where-Object LastWriteTime -ge $Since)
    if ($runFiles.Count -eq 0) {
        Write-Host "No E2E artifacts to keep: nothing under $e2eBinArtifacts from this run." -ForegroundColor Yellow
        return
    }
    $run = Join-Path $keptE2eRuns "$($Since.ToString('yyyyMMdd-HHmmss'))-$Browser"
    foreach ($file in $runFiles) {
        $target = Join-Path $run ([System.IO.Path]::GetRelativePath($e2eBinArtifacts, $file.FullName))
        New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
        # One file still locked by a process that outlived the app must not lose the rest.
        try { Copy-Item $file.FullName $target -Force }
        catch { Write-Host "Could not keep $($file.FullName): $($_.Exception.Message)" -ForegroundColor Yellow }
    }
    Write-Host "E2E failure artifacts (app output, traces, screenshots) kept in: $run" -ForegroundColor Yellow
    # Run folders are named by start time, so name order is age order. Anything else in there is left alone.
    Get-ChildItem $keptE2eRuns -Directory | Where-Object Name -match '^\d{8}-\d{6}-' |
        Sort-Object Name -Descending | Select-Object -Skip $keptRunLimit | Remove-Item -Recurse -Force
}

. (Join-Path $PSScriptRoot 'e2e-stage.ps1')

# Runs the E2E suite in one browser; with -Namespace (xunit's -namespace, * wildcard), only the tests it selects.
function Invoke-E2e {
    param([string]$Browser, [string]$Namespace)
    $previous = $env:R2M_E2E_BROWSER
    $started = Get-Date
    try {
        $env:R2M_E2E_BROWSER = $Browser
        $arguments = @(if ($Namespace) { '-namespace', $Namespace })
        Invoke-E2eApp -App $e2eApp -Arguments $arguments -ArtifactsDir $e2eBinArtifacts -Timeout ([timespan]::FromMinutes($E2eTimeoutMinutes))
    }
    catch {
        # A failed save only warns, so the stage still fails for the run's own reason, not for the copy.
        try { Save-E2eArtifacts -Browser $Browser -Since $started }
        catch { Write-Host "Could not keep the E2E artifacts: $($_.Exception.Message)" -ForegroundColor Yellow }
        throw
    }
    finally {
        $env:R2M_E2E_BROWSER = $previous
    }
}

# Warns, before any stage, when a dependency file differs from main's merge base (#420): the pre-merge review
# (review-deps.ps1) has to read a dependency change before this gate builds and runs it. A warning only; a check that
# cannot run prints a note and never fails the gate.
. (Join-Path $PSScriptRoot 'dependency-files.ps1')
Write-DependencyFileWarning -RepoRoot $repoRoot

# Warns when a hung E2E stage would leave no dump (#725).
Write-DotnetDumpWarning

# Removes from this process's environment, and so from every stage it starts, each variable whose name looks like
# a credential. The gate runs third-party code (NuGet .targets, Bun and npm packages, test and app code) as the
# developer, and a hijacked dependency release typically posts credential-looking variables out; the gate needs no
# credentials (every package source and image is public). A backstop only: credential files (~/.npmrc, ~/.nuget,
# gh's config) and the OS credential store stay readable. Prints how many went and their names, never values.
# Returns name -> value, so the end of the script can put them back for a caller that ran it in its own session.
# The list of patterns lives in credential-variables.ps1, shared with review-deps.ps1.
. (Join-Path $PSScriptRoot 'credential-variables.ps1')
$removedVariables = Remove-CredentialVariables
$removedNames = if ($removedVariables.Count -gt 0) { ": $($removedVariables.Keys -join ', ')" } else { '' }
Write-Host "Removed $($removedVariables.Count) credential-looking environment variable(s) before the stages$removedNames."

$skip = @{}
if ($SkipInstall) { $skip.SkipInstall = $true }

try {
    Invoke-Stage "dotnet build ($Configuration)" {
        dotnet build $solution --configuration $Configuration
    }
    Invoke-Stage 'API contract (api-types.ps1)' {
        & (Join-Path $PSScriptRoot 'api-types.ps1') -NoBuild -Configuration $Configuration @skip
    }
    Invoke-Stage 'Web check and build (build-web.ps1 -Check)' {
        & (Join-Path $PSScriptRoot 'build-web.ps1') -Check @skip
    }
    Invoke-Stage 'Unit tests' {
        dotnet test $unitTests --configuration $Configuration --no-build
    }
    Invoke-Stage 'Playwright browsers' {
        Install-MissingPlaywrightBrowsers -Browsers @('chromium', 'firefox')
    }
    Invoke-Stage 'E2E tests (Chromium)' { Invoke-E2e 'chromium' }
    # Tests.Web and any sub-namespace; Tests.WebHostingTests (no browser) is a class in Tests, so it stays out.
    Invoke-Stage 'E2E browser tests (Firefox)' { Invoke-E2e 'firefox' -Namespace 'Read2Me.E2eTests.Tests.Web*' }
}
catch {
    Write-Host ''
    Write-Host "PR gate FAILED: $($_.Exception.Message)" -ForegroundColor Red
    if ($stages.Count -gt 0) { Write-Host "Passed: $($stages -join '; ')" -ForegroundColor DarkGray }
    exit 1
}
finally {
    # Only matters when the caller ran the script in its own session (./scripts/check.ps1 from pwsh); finally
    # also runs after the exit above.
    Restore-CredentialVariables $removedVariables
}

Write-Host ''
Write-Host "PR gate passed in $($stopwatch.Elapsed.ToString('mm\:ss')):" -ForegroundColor Green
$stages | ForEach-Object { Write-Host "  $_" -ForegroundColor Green }
