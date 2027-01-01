<#
.SYNOPSIS
Script-level tests for e2e-stage.ps1, which runs the E2E test app for check.ps1's two E2E stages.

.DESCRIPTION
Each test calls Invoke-E2eApp, as check.ps1 does, on a fake test app in a throwaway folder (its path has a space) and
checks what it prints, throws and leaves behind. The fake writes the results file it is told to, in the shape xunit.v3
4.0.4 wrote for real passing, failing and empty runs of the E2E app. Offline; exits 1 on any failure.

.EXAMPLE
pwsh scripts/e2e-stage.tests.ps1
#>
#Requires -Version 7
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'e2e-stage.ps1')
$failures = [System.Collections.Generic.List[string]]::new()
$passed = 0

$passingRun = '<assemblies schema-version="3"><assembly name="Read2Me.E2eTests.dll" errors="0" failed="0" not-run="1" passed="399" skipped="0" total="400" /></assemblies>'
$emptyRun = '<assemblies schema-version="3"><assembly name="Read2Me.E2eTests.dll" errors="0" failed="0" not-run="0" passed="0" skipped="0" total="0" /></assemblies>'
$skippedRun = '<assemblies schema-version="3"><assembly name="Read2Me.E2eTests.dll" errors="0" failed="0" not-run="0" passed="0" skipped="29" total="29" /></assemblies>'
$failingRun = @'
<assemblies schema-version="3"><assembly name="Read2Me.E2eTests.dll" errors="0" failed="1" not-run="0" passed="1" skipped="0" total="2"><collection name="c" failed="1" passed="1" total="2"><test name="Books.Opens_the_book" result="Fail"><failure exception-type="Xunit.Sdk.EqualException"><message>Assert.Equal() Failure: Strings differ
Expected: "a &lt;b&gt;"</message><stack-trace>   at Books.Opens_the_book() in Books.cs:line 4</stack-trace></failure></test><test name="Books.Closes_the_book" result="Pass" /></collection></assembly></assemblies>
'@
$erroringRun = '<assemblies schema-version="3"><assembly name="Read2Me.E2eTests.dll" errors="1" failed="0" not-run="0" passed="1" skipped="0" total="1"><errors><error name="Books" type="test-class-cleanup"><failure exception-type="X"><message>cleanup broke</message><stack-trace>at BadFixture.Dispose()</stack-trace></failure></error></errors></assembly></assemblies>'

# Plays the test app: logs to stdout and stderr, notes its arguments, then sticks (with a child process) or writes the
# results and exits.
$fakeApp = @'
$plan = Get-Content -Raw (Join-Path $PSScriptRoot 'plan.json') | ConvertFrom-Json
'info: host log line'
[Console]::Error.WriteLine('driver noise')
ConvertTo-Json @($args) | Set-Content (Join-Path $PSScriptRoot 'args.json')
if ($plan.Stuck) {
    $PID | Set-Content (Join-Path $PSScriptRoot 'child.pid')
    Start-Sleep 300
}
if ($plan.Results) { Set-Content -LiteralPath $args[[array]::IndexOf($args, '-result-xml') + 1] $plan.Results }
exit $plan.Exit
'@

# -Throws: the failure's text, or none for a pass. -Prints and -Hides: text the console must and must not show.
# -Check: more checks, given the fake app's folder and the artifacts folder.
function Test-Case {
    param([string]$Name, [hashtable]$Plan, [string[]]$Arguments = @(), [int]$TimeoutSeconds = 60, [string]$Throws,
        [string[]]$Prints = @(), [string[]]$Hides = @(), [scriptblock]$Check)
    $root = Join-Path ([System.IO.Path]::GetTempPath()) "r2m e2e-stage-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    $artifacts = Join-Path $root 'artifacts'
    New-Item -ItemType Directory $root | Out-Null
    try {
        Set-Content (Join-Path $root 'fake.ps1') $fakeApp
        $Plan | ConvertTo-Json | Set-Content (Join-Path $root 'plan.json')
        # The fake is a script behind a launcher, so the stuck app's work is in a child process, as browsers are.
        if ($IsWindows) {
            $app = Join-Path $root 'app.cmd'
            Set-Content $app "@pwsh -NoProfile -File `"%~dp0fake.ps1`" %*`r`n@exit /b %errorlevel%"
        }
        else {
            $app = Join-Path $root 'app'
            Set-Content $app "#!/bin/sh`npwsh -NoProfile -File `"`$(dirname `"`$0`")/fake.ps1`" `"`$@`""
            chmod +x $app
        }
        # Left by an earlier run: must not be taken for this run's.
        New-Item -ItemType Directory (Join-Path $artifacts 'run') | Out-Null
        Set-Content (Join-Path $artifacts 'run/results.xml') $passingRun

        $thrown = $null
        $printed = [System.Collections.Generic.List[string]]::new()
        try {
            Invoke-E2eApp -App $app -Arguments $Arguments -ArtifactsDir $artifacts -Timeout ([timespan]::FromSeconds($TimeoutSeconds)) 6>&1 |
                ForEach-Object { $printed.Add("$_") }
        }
        catch { $thrown = $_.Exception.Message }
        $text = $printed -join "`n"

        if ($Throws -and -not $thrown) { throw "expected a failure, but it passed:`n$text" }
        if ($Throws -and -not $thrown.Contains($Throws)) { throw "expected the failure to say '$Throws', got: $thrown" }
        if (-not $Throws -and $thrown) { throw "expected a pass, got: $thrown`n$text" }
        foreach ($want in $Prints) { if (-not $text.Contains($want)) { throw "expected '$want' in:`n$text" } }
        foreach ($unwanted in $Hides) { if ($text.Contains($unwanted)) { throw "did not expect '$unwanted' in:`n$text" } }
        if ((Get-Content -Raw (Join-Path $artifacts 'run/app-output.txt')) -notmatch 'host log line') { throw 'app-output.txt lacks the host log' }
        if ((Get-Content -Raw (Join-Path $artifacts 'run/app-errors.txt')) -notmatch 'driver noise') { throw 'app-errors.txt lacks stderr' }
        if ($Check) { & $Check $root $artifacts }
        $script:passed++
        Write-Host "  PASS  $Name" -ForegroundColor Green
    }
    catch {
        $script:failures.Add($Name)
        Write-Host "  FAIL  $Name`n        $($_.Exception.Message)" -ForegroundColor Red
    }
    finally {
        Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue
    }
}

Test-Case 'a passing run prints its totals and not the host log' @{ Exit = 0; Results = $passingRun } `
    -Prints 'Total: 400, passed: 399, failed: 0, skipped: 0, not run (explicit): 1' -Hides 'host log line', 'driver noise', 'FAILED'

Test-Case 'the selection reaches the app as given' @{ Exit = 0; Results = $passingRun } -Arguments '-namespace', 'Tests.Web*' -Check {
    param($root)
    $seen = Get-Content -Raw (Join-Path $root 'args.json') | ConvertFrom-Json
    if ($seen[0] -ne '-namespace' -or $seen[1] -ne 'Tests.Web*') { throw "the app got: $seen" }
}

# What an empty `if` branch in the caller yields is null, which must not reach the app as an empty argument.
Test-Case 'a run with no selection passes the app only the results option' @{ Exit = 0; Results = $passingRun } -Arguments $null -Check {
    param($root)
    $seen = @(Get-Content -Raw (Join-Path $root 'args.json') | ConvertFrom-Json)
    if ($seen.Count -ne 2 -or $seen[0] -ne '-result-xml') { throw "the app got $($seen.Count) argument(s): $($seen -join ' | ')" }
}

Test-Case 'a failed test fails the run and shows its name, message and stack trace' @{ Exit = 1; Results = $failingRun } `
    -Throws '1 test(s) failed' -Hides 'host log line', 'Closes_the_book' `
    -Prints 'Books.Opens_the_book', 'Expected: "a <b>"', 'at Books.Opens_the_book() in Books.cs:line 4'

Test-Case 'an error outside a test fails the run and is shown' @{ Exit = 1; Results = $erroringRun } `
    -Throws '1 error(s) outside a test' -Prints 'test-class-cleanup Books', 'cleanup broke', 'at BadFixture.Dispose()'

Test-Case 'a non-zero exit fails the run even when every test passed' @{ Exit = 7; Results = $passingRun } -Throws 'exited 7'

Test-Case 'a run that selects no tests fails' @{ Exit = 0; Results = $emptyRun } -Throws 'no E2E test ran'

Test-Case 'a run that skips every test fails' @{ Exit = 0; Results = $skippedRun } -Throws 'no E2E test ran'

Test-Case 'an app that dies without results fails, and the end of its output is shown' @{ Exit = 3 } `
    -Throws 'exited 3 without results' -Prints 'host log line', 'driver noise'

Test-Case 'an app that exits 0 without results fails' @{ Exit = 0 } -Throws 'without results'

Test-Case 'a stuck app is killed with its children, and the process table is kept' @{ Stuck = $true } -TimeoutSeconds 8 `
    -Throws '#725' -Check {
    param($root, $artifacts)
    $child = [int](Get-Content (Join-Path $root 'child.pid'))
    if (-not (Select-String -Path (Join-Path $artifacts 'hang/processes.txt') -Pattern "\b$child\b" -Quiet)) { throw "the process table lacks the app's child $child" }
    for ($i = 0; $i -lt 20 -and (Get-Process -Id $child -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 100 }
    if (Get-Process -Id $child -ErrorAction SilentlyContinue) { throw "the app's child $child is still running" }
}

Write-Host ''
if ($failures.Count) {
    Write-Host "$($failures.Count) failed, $passed passed." -ForegroundColor Red
    exit 1
}
Write-Host "All $passed passed." -ForegroundColor Green
