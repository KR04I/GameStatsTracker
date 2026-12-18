param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][string]$PublicKey,
    [string]$Output = 'artifacts/tracker'
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if ($Feed -notmatch '^https://' -and ![IO.Path]::IsPathRooted($Feed)) {
        throw 'Specify the HTTPS feed directory or an absolute local directory.'
    }
    $pem = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $PublicKey).Path).Trim()
    if ($pem -notmatch '\A-----BEGIN PUBLIC KEY-----[A-Za-z0-9+/=\s]+-----END PUBLIC KEY-----\z') {
        throw 'Only a public SPKI PEM key may be included in Desktop.'
    }
    if (Test-Path $Output) { throw 'Select a new output directory for a clean publication.' }
    dotnet publish GameStatsTracker.Desktop -c Release -o $Output -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Desktop publication failed.' }
    $files = Get-ChildItem $Output -File -Recurse | Where-Object {
        $_.Name -match 'DevTools|GST\.Publisher|GameStatsTracker\.Games\.|^GST\.|\.gst(game|map|proj)$|\.pem$'
    }
    if ($files) { throw "Unexpected content in the publication: $files" }
    $pem | Set-Content -LiteralPath (Join-Path $Output 'publisher.pem') -Encoding ASCII
    $Feed | Set-Content -LiteralPath (Join-Path $Output 'feed.txt') -Encoding UTF8
} finally { Pop-Location }
