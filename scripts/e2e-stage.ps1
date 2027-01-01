<#
Runs the built E2E test app itself, for the PR gate's E2E stages (#725): no `dotnet test`, and no pipe from it to stall
on. Dot-source it; it defines Invoke-E2eApp and Write-DotnetDumpWarning.

Everything a run leaves goes under -ArtifactsDir, where the gate finds it with the traces and screenshots:
  run/app-output.txt, run/app-errors.txt   the app's whole stdout (every host log line) and stderr
  run/results.xml                          xunit's results; the totals and failures printed come from it
  hang/                                    only after a hang: the process table, and a dump with dotnet-dump installed
#>

$script:dotnetDumpInstall = 'dotnet tool install -g dotnet-dump'

# Warns, before any stage, that a hang would leave no dump. Installing it is the developer's call.
function Write-DotnetDumpWarning {
    if (Get-Command dotnet-dump -ErrorAction SilentlyContinue) { return }
    Write-Host "WARNING: dotnet-dump is not installed, so a hung E2E stage would leave no memory dump (#725). Install it: $dotnetDumpInstall" -ForegroundColor Yellow
}

# What a hung run leaves for diagnosis: the whole process table, not just the app's tree, since a grandchild whose
# parent died is no longer anyone's child; and, when dotnet-dump is installed, a dump of the app. Then kills the app
# and its children, even when saving any of that failed.
function Stop-HungE2eApp {
    param([System.Diagnostics.Process]$App, [string]$HangDir)
    try {
        New-Item -ItemType Directory -Force $HangDir | Out-Null
        $table = if ($IsWindows) {
            Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, Name, CreationDate,
                @{ n = 'CpuSeconds'; e = { [math]::Round(($_.KernelModeTime + $_.UserModeTime) / 1e7, 1) } }, CommandLine
        }
        else {
            Get-Process | Select-Object Id, ProcessName, StartTime, CPU, Path
        }
        $table | Format-Table -AutoSize -Wrap | Out-String -Width 400 | Set-Content (Join-Path $HangDir 'processes.txt')
        Write-Host "Hung E2E run: process table in $HangDir" -ForegroundColor Yellow

        if (Get-Command dotnet-dump -ErrorAction SilentlyContinue) {
            # Heap, not Mini: the managed stacks are what show what the app was waiting on.
            dotnet-dump collect -p $App.Id --type Heap -o (Join-Path $HangDir "$($App.ProcessName)-$($App.Id).dmp") | Out-Host
            if ($LASTEXITCODE -ne 0) { Write-Host "dotnet-dump failed ($LASTEXITCODE): no dump." -ForegroundColor Yellow }
        }
        else {
            Write-Host "No dump: dotnet-dump is not installed ($dotnetDumpInstall)." -ForegroundColor Yellow
        }
    }
    catch {
        Write-Host "Could not save everything about the hung run: $($_.Exception.Message)" -ForegroundColor Yellow
    }
    finally {
        try { $App.Kill($true) }
        catch { Write-Host "Could not kill all of the hung run: $($_.Exception.Message)" -ForegroundColor Yellow }
        # Its output files stay locked until it is gone, and the gate copies them next.
        $App.WaitForExit(10000) | Out-Null
    }
}

# Prints each failed test, and each error outside a test (a fixture's cleanup, say), with its message and stack trace.
function Write-E2eFailures {
    param([xml]$Results)
    foreach ($node in $Results.SelectNodes('//test[@result="Fail"] | //errors/error')) {
        $name = if ($node.LocalName -eq 'test') { $node.GetAttribute('name') } else { "$($node.GetAttribute('type')) $($node.GetAttribute('name'))".Trim() }
        Write-Host ''
        Write-Host "FAILED  $name" -ForegroundColor Red
        foreach ($part in 'failure/message', 'failure/stack-trace') {
            $text = $node.SelectSingleNode($part)?.InnerText
            if ($text) { Write-Host (($text.Trim() -split '\r?\n' | ForEach-Object { "    $_" }) -join "`n") }
        }
    }
    Write-Host ''
}

# Runs the test app and returns when the run passed: prints its totals, none of its output. Throws when a test failed,
# the app exited non-zero, no test ran (the app itself calls that a pass), or it outlived -Timeout.
function Invoke-E2eApp {
    param(
        [string]$App,
        # xunit's own command line (the app's -? lists it), not the one dotnet test takes.
        [string[]]$Arguments = @(),
        [string]$ArtifactsDir,
        [timespan]$Timeout
    )
    $run = Join-Path $ArtifactsDir 'run'
    $hang = Join-Path $ArtifactsDir 'hang'
    # An earlier run's files must not pass for this one's, and a dump is hundreds of MB.
    foreach ($old in $run, $hang) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
    New-Item -ItemType Directory -Force $run | Out-Null
    $output = Join-Path $run 'app-output.txt'
    $errors = Join-Path $run 'app-errors.txt'
    $resultsFile = Join-Path $run 'results.xml'

    Write-Host "Running $App $($Arguments -join ' ')"
    Write-Host "Its output goes to $output"
    # Start-Process joins the arguments with spaces, so each is quoted here.
    $quoted = @($Arguments) + @('-result-xml', $resultsFile) | Where-Object { $_ } | ForEach-Object { "`"$_`"" }
    $process = Start-Process $App -ArgumentList $quoted -WorkingDirectory (Split-Path -Parent $App) -NoNewWindow -PassThru `
        -RedirectStandardOutput $output -RedirectStandardError $errors
    $null = $process.Handle    # held, or ExitCode is unreadable once the process is gone

    $finished = $false
    try {
        # Short waits, since Ctrl+C only takes effect between them.
        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not ($finished = $process.WaitForExit(500)) -and $clock.Elapsed -lt $Timeout) { }
        if (-not $finished) {
            Stop-HungE2eApp -App $process -HangDir $hang
            throw "the E2E test app was still running after $($Timeout.TotalMinutes) min, so it was killed (a hang: #725)"
        }
    }
    finally {
        # Ctrl+C lands here with the app still running.
        if (-not $process.HasExited) { $process.Kill($true) }
    }

    $exitCode = $process.ExitCode
    $results = $null
    try { $results = [xml](Get-Content -Raw $resultsFile -ErrorAction Stop) } catch { }
    if (-not $results) {
        Write-Host 'The test app left no readable results. The end of its output:' -ForegroundColor Red
        Get-Content $output, $errors -Tail 40 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "    $_" }
        throw "the E2E test app exited $exitCode without results"
    }

    $sum = @{}
    foreach ($key in 'total', 'passed', 'failed', 'skipped', 'not-run', 'errors') {
        $sum[$key] = [int]($results.SelectNodes('/assemblies/assembly') | ForEach-Object { [int]$_.GetAttribute($key) } | Measure-Object -Sum).Sum
    }
    if ($exitCode -ne 0 -or $sum.failed -or $sum.errors) { Write-E2eFailures $results }
    Write-Host ("Total: {0}, passed: {1}, failed: {2}, skipped: {3}, not run (explicit): {4}, errors: {5}" -f
        $sum.total, $sum.passed, $sum.failed, $sum.skipped, $sum.'not-run', $sum.errors)
    if ($sum.failed -or $sum.errors) { throw "$($sum.failed) test(s) failed, $($sum.errors) error(s) outside a test (exit $exitCode)" }
    if ($exitCode -ne 0) { throw "the E2E test app exited $exitCode" }
    if ($sum.passed -eq 0) { throw 'no E2E test ran' }
}
