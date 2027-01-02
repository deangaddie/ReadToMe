<#
.SYNOPSIS
Checks that the running audio.cpp server declares every option the app sends it.

.DESCRIPTION
For each model in audiocpp/server.json, compares the options in audiocpp/app-options.json (what the app sends; a unit
test holds that file to the clients) with the ones the server declares on GET /v1/models?include_params=true. That GET
is the only request: it generates no audio and loads no model. Run it when adding a model or moving the audio.cpp pin
(Infra/README.md, "Adding a TTS model").

An undeclared option may still be accepted, as a legacy name, or be ignored without an error.

Exit 0: every option is declared. 1: an option isn't declared, or a model can't be compared. 2: the server didn't answer.

.EXAMPLE
pwsh Infra/scripts/audiocpp-options.ps1
#>
#Requires -Version 7
[CmdletBinding()]
param(
  [string]$BaseUrl = 'http://127.0.0.1:8004',
  # Holds server.json and app-options.json.
  [string]$ConfigFolder = (Join-Path (Split-Path -Parent $PSScriptRoot) 'audiocpp')
)
$ErrorActionPreference = 'Stop'

$served = (Get-Content (Join-Path $ConfigFolder 'server.json') -Raw | ConvertFrom-Json).models
$sent = Get-Content (Join-Path $ConfigFolder 'app-options.json') -Raw | ConvertFrom-Json -AsHashtable

$url = "$($BaseUrl.TrimEnd('/'))/v1/models?include_params=true"
try { $listed = (Invoke-RestMethod $url -TimeoutSec 10).data } catch {
  Write-Host "GET $url failed: $($_.Exception.Message)" -ForegroundColor Red
  exit 2
}

$failed = $false
function Write-Problem([string]$Message) {
  Write-Host "FAIL  $Message" -ForegroundColor Red
  $script:failed = $true
}

if (-not $served) { Write-Problem 'server.json names no models' }
foreach ($id in $served.id) {
  $model = $listed | Where-Object id -EQ $id
  if (-not $sent.ContainsKey($id)) { Write-Problem "${id}: app-options.json doesn't list it"; continue }
  if (-not $model) { Write-Problem "${id}: the server doesn't list it; restart audiocpp if server.json changed"; continue }
  if (-not $model.params) { Write-Problem "${id}: the server declares no options for it"; continue }

  $undeclared = @($sent[$id] | Where-Object { $_ -cnotin $model.params.name })
  if ($undeclared) { Write-Problem "${id}: the server doesn't declare $($undeclared -join ', ')" }
  else { Write-Host "OK    ${id}: $($sent[$id] -join ', ')" -ForegroundColor Green }
}
exit ($failed ? 1 : 0)
