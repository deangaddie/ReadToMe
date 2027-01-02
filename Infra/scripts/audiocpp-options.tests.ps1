<#
.SYNOPSIS
Tests for audiocpp-options.ps1, against a fake audio.cpp server on a local port (offline). Exits 1 on any failure.

.EXAMPLE
pwsh Infra/scripts/audiocpp-options.tests.ps1
#>
#Requires -Version 7
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'audiocpp-options.ps1'
$work = Join-Path ([System.IO.Path]::GetTempPath()) "audiocpp-options-tests-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
Set-Content (Join-Path $work 'server.json') '{ "models": [{ "id": "breeze" }] }'

$probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$probe.Start(); $port = $probe.LocalEndpoint.Port; $probe.Stop()
$baseUrl = "http://localhost:$port"

$failures = 0
# Runs the script with the app sending -Sends, against a server answering -Models (none when null), then checks the exit code, the output and that one GET was all it sent.
function Test-Case([string]$Name, [string]$Sends, [string]$Models, [int]$Exit, [string]$Output) {
  Set-Content (Join-Path $work 'app-options.json') $Sends
  $requests = [System.Collections.Concurrent.ConcurrentQueue[string]]::new()
  $listener = $null
  if ($Models) {
    $listener = [System.Net.HttpListener]::new()
    $listener.Prefixes.Add("$baseUrl/")
    $listener.Start()
    $server = Start-ThreadJob {
      $listener = $using:listener; $requests = $using:requests
      while ($listener.IsListening) {
        try { $context = $listener.GetContext() } catch { return }
        $requests.Enqueue("$($context.Request.HttpMethod) $($context.Request.RawUrl)")
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($using:Models)
        $context.Response.ContentType = 'application/json'
        $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
        $context.Response.Close()
      }
    }
  }
  try {
    $text = (& pwsh -NoProfile -File $script -BaseUrl $baseUrl -ConfigFolder $work *>&1 | Out-String)
    $code = $LASTEXITCODE
  } finally {
    if ($listener) { $listener.Stop(); $server | Wait-Job -Timeout 5 | Out-Null; $server | Remove-Job -Force }
  }
  $expected = $Models ? 'GET /v1/models?include_params=true' : ''
  $problems = @(
    if ($code -ne $Exit) { "exit $code, expected $Exit" }
    if (-not $text.Contains($Output)) { "output lacks '$Output': $text" }
    if (($requests.ToArray() -join '; ') -ne $expected) { "sent '$($requests.ToArray() -join '; ')'" }
  )
  if ($problems) { $script:failures++; Write-Host "  FAIL  $Name`n        $($problems -join "`n        ")" -ForegroundColor Red }
  else { Write-Host "  PASS  $Name" -ForegroundColor Green }
}

try {
  $declared = '{ "data": [{ "id": "breeze", "params": [{ "name": "instruct" }, { "name": "seed" }] }] }'
  Test-Case 'passes when every option is declared' '{ "breeze": ["instruct", "seed"] }' $declared 0 'OK    breeze: instruct, seed'
  Test-Case 'names an undeclared option' '{ "breeze": ["instruction", "seed", "warmth"] }' $declared 1 "breeze: the server doesn't declare instruction, warmth"
  Test-Case 'names a model the server does not list' '{ "breeze": ["seed"] }' '{ "data": [{ "id": "breeze-q8", "params": [{ "name": "seed" }] }] }' 1 "breeze: the server doesn't list it"
  Test-Case 'names a model the server declares nothing for' '{ "breeze": ["seed"] }' '{ "data": [{ "id": "breeze" }] }' 1 'breeze: the server declares no options'
  Test-Case 'names a model missing from app-options.json' '{}' $declared 1 "breeze: app-options.json doesn't list it"
  Set-Content (Join-Path $work 'server.json') '{ "models": [] }'
  Test-Case 'fails when server.json names no models' '{}' $declared 1 'server.json names no models'
  Test-Case 'exits 2 when the server does not answer' '{ "breeze": ["seed"] }' '' 2 'failed'
} finally {
  Remove-Item -Recurse -Force $work
}
Write-Host ($failures ? "$failures failed" : 'All passed')
exit ($failures ? 1 : 0)
