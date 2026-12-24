[CmdletBinding()]
param(
    [string]$Directory = 'artifacts/releases/0.1.0-beta.1',
    [ValidatePattern('^gst-beta-[a-zA-Z0-9._-]+$')][string]$Tag,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $assets = (Resolve-Path -LiteralPath (Join-Path $Directory 'assets')).Path
    $notes = (Resolve-Path -LiteralPath (Join-Path $Directory 'Release.md')).Path
    $repository = (Get-Content -LiteralPath (Join-Path $Directory 'repository.txt') -Raw).Trim()
    if ($repository -cnotmatch '\A[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*\z') { throw 'Invalid repository.' }
    $setup = @(Get-ChildItem -LiteralPath $assets -File -Filter '*-Setup.exe')
    if ($setup.Count -ne 1 -or $setup[0].Name -cnotmatch '\AGameStatsTracker-(\d+\.\d+\.\d+-beta\.\d+)-win-x64-Setup\.exe\z') { throw 'Expected a single beta installer.' }
    $version = $Matches[1]
    if (!$Tag) { $Tag = "gst-beta-$version" }
    $sums = Join-Path $assets 'SHA256SUMS.txt'
    $files = @($sums)
    foreach ($line in (Get-Content -LiteralPath $sums)) {
        if ($line -cnotmatch '\A([A-F0-9]{64})  (catalog\.json|desktop\.json|[a-z0-9_-]+-\d+\.\d+\.\d+\.(?:gstgame|jpg)|GameStatsTracker-\d+\.\d+\.\d+-beta\.\d+-win-x64-Setup\.exe)\z') {
            throw 'Unexpected asset name or checksum.'
        }
        $file = Join-Path $assets $Matches[2]
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -cne $Matches[1]) { throw "Hash mismatch: $file" }
        $files += $file
    }
    foreach ($required in @('catalog.json','desktop.json',$setup[0].Name)) {
        if ($files -cnotcontains (Join-Path $assets $required)) { throw "Missing asset: $required" }
    }
    if ($files.Count -ne @(Get-ChildItem -LiteralPath $assets -File).Count) { throw 'Unexpected files in the release directory.' }
    if ($CheckOnly) {
        Write-Host "Verified $($files.Count) local files for $repository ($Tag). No GitHub request made."
        return
    }
    if (!(Get-Command gh.exe -ErrorAction SilentlyContinue)) { throw 'Install GitHub CLI and run gh auth login --hostname github.com --web.' }
    $visibility = & gh.exe repo view "github.com/$repository" --json visibility --jq '.visibility'
    if ($LASTEXITCODE -or $visibility -cne 'PRIVATE') { throw 'Cannot confirm private visibility. No release created.' }
    $commit = & git rev-parse HEAD
    if ($LASTEXITCODE -or !$commit) { throw 'Cannot identify the target commit.' }
    & gh.exe release create $Tag @files --repo "github.com/$repository" --target $commit --title "GameStatsTracker $version" --notes-file $notes --draft --prerelease --latest=false
    if ($LASTEXITCODE) { throw 'GitHub release creation failed. Check that HEAD is pushed and inspect drafts before retrying.' }
} finally { Pop-Location }
