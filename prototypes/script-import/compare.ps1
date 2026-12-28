<#
Compares what import produces now with the baseline from before script detection (#673).

    pwsh prototypes/script-import/compare.ps1            # the seven Gutenberg epubs, plus the owner's local novels when listed
    pwsh prototypes/script-import/compare.ps1 -Update    # rewrite the baselines; only from an unchanged import

Local novels are listed in .scratch/script-import/local-books.txt in the main checkout (git-ignored), and their
dumps stay beside that list. Exit 1 on any difference.
#>
param([switch]$Update, [switch]$NoBuild, [ValidateSet('Gutenberg', 'Local')][string]$Only)
$ErrorActionPreference = 'Stop'
$repo = Resolve-Path "$PSScriptRoot/../.."
$mainCheckout = Split-Path (git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir)
$local = Join-Path $mainCheckout '.scratch/script-import'
$list = Join-Path $local 'local-books.txt'

$sets = @(@{ Name = 'Gutenberg'; Books = @(Get-ChildItem "$repo/tools/browse/books/*.epub" | ForEach-Object FullName)
             Baseline = "$PSScriptRoot/baseline"; Now = "$PSScriptRoot/out/baseline" })
if (Test-Path -LiteralPath $list) {
    $books = @(Get-Content -LiteralPath $list | Where-Object { $_ -and $_ -notlike '#*' })
    $sets += @{ Name = 'Local'; Books = $books; Baseline = "$local/baseline"; Now = "$local/now" }
}
else { Write-Warning "No local novels: $list does not exist." }

if ($Only) { $sets = @($sets | Where-Object Name -eq $Only) }
if (-not $NoBuild) { dotnet build -v q --nologo "$PSScriptRoot/ImportDump"; if ($LASTEXITCODE) { exit 2 } }
$exe = "$PSScriptRoot/ImportDump/bin/Debug/net11.0/ImportDump.dll"

$different = $false
foreach ($set in $sets) {
    $target = $Update ? $set.Baseline : $set.Now
    if (Test-Path -LiteralPath $target) { Get-ChildItem -LiteralPath $target -Filter *.dump | Remove-Item }
    dotnet $exe $target @($set.Books)
    if ($LASTEXITCODE) { exit 2 }
    if ($Update) { continue }
    git diff --no-index --stat --exit-code -- $set.Baseline $set.Now
    if ($LASTEXITCODE) {
        $different = $true
        Write-Host "$($set.Name): DIFFERENT. See: git diff --no-index '$($set.Baseline)' '$($set.Now)'"
    }
    else { Write-Host "$($set.Name): $($set.Books.Count) books, no difference" }
}
exit [int]$different
