[CmdletBinding()]
param(
    [string]$Directory = 'artifacts/releases/0.1.0-beta.4',
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $assets = (Resolve-Path -LiteralPath (Join-Path $Directory 'assets')).Path
    $distribution = (Resolve-Path -LiteralPath (Join-Path $Directory 'feed')).Path
    $notes = (Resolve-Path -LiteralPath (Join-Path $Directory 'Release.md')).Path
    $repository = (Get-Content -LiteralPath (Join-Path $Directory 'repository.txt') -Raw).Trim()
    if ($repository -cnotmatch '\A[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*\z') { throw 'Invalid repository.' }
    $setup = @(Get-ChildItem -LiteralPath $assets -File -Filter '*-Setup.exe')
    if ($setup.Count -ne 1 -or $setup[0].Name -cnotmatch '\AGameStatsTracker-(\d+\.\d+\.\d+-beta\.\d+)-win-x64-Setup\.exe\z') { throw 'Expected a single beta installer.' }
    $version = $Matches[1]
    $Tag = "v$version"
    $feed = (Get-Content -LiteralPath (Join-Path $Directory 'feed-url.txt') -Raw).Trim()
    $github = $feed -eq "https://api.github.com/repos/$repository/releases"
    if (@(Get-ChildItem -LiteralPath $assets -Force).Count -ne 1) { throw 'Only the installer belongs in assets.' }
    $sums = Join-Path $Directory 'SHA256SUMS.txt'
    $files = @()
    foreach ($line in (Get-Content -LiteralPath $sums)) {
        if ($line -cnotmatch '\A([A-F0-9]{64})  (catalog\.json|desktop\.json|[a-z0-9_-]+-\d+\.\d+\.\d+\.(?:gstgame|jpg)|GameStatsTracker-\d+\.\d+\.\d+-beta\.\d+-win-x64-Setup\.exe)\z') {
            throw 'Unexpected asset name or checksum.'
        }
        $file = if ($github -and $Matches[2] -ceq $setup[0].Name) { $setup[0].FullName } else { Join-Path $distribution $Matches[2] }
        if ($files -contains $file) { throw 'Duplicate file in SHA256SUMS.txt.' }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -cne $Matches[1]) { throw "Hash mismatch: $file" }
        $files += $file
    }
    foreach ($required in @('catalog.json','desktop.json')) {
        if ($files -cnotcontains (Join-Path $distribution $required)) { throw "Missing asset: $required" }
    }
    $feedCount = @(Get-ChildItem -LiteralPath $distribution -Force).Count
    if ($files.Count -ne ($feedCount + [int]$github)) { throw 'Unexpected files in the feed directory.' }
    if ($github -and $files -cnotcontains $setup[0].FullName) { throw 'Missing installer checksum.' }
    if (!$github -and (Get-FileHash -LiteralPath $setup[0].FullName).Hash -cne (Get-FileHash -LiteralPath (Join-Path $distribution $setup[0].Name)).Hash) {
        throw 'The installer in assets is different from the signed update.'
    }
    if ($CheckOnly) {
        Write-Host "Verified one installer and $feedCount feed files for $repository ($Tag). No GitHub request made."
        return
    }
    # Publication stays in the browser. The operator reviews the target and decides who gets access.
    Write-Host "Paste the text from $notes and attach the single installer. Check visibility and pre-release status before publishing."
    if ($github) { Write-Host "Publish the files from $distribution under a separate gst-feed-beta-<number> pre-release in the same repository." }
    Start-Process -FilePath $assets
    Start-Process -FilePath "https://github.com/$repository/releases/new?tag=$Tag&title=GameStatsTracker%20v$version&prerelease=1"
} finally { Pop-Location }
