[CmdletBinding(DefaultParameterSetName='Feed')]
param(
    [Parameter(Mandatory,ParameterSetName='Feed')][string]$Feed,
    [Parameter(Mandatory,ParameterSetName='Feed')][string]$PublicKey,
    [Parameter(ParameterSetName='Feed')]
    [Parameter(Mandatory,ParameterSetName='Standalone')][switch]$Standalone,
    [Parameter(Mandatory,ParameterSetName='Standalone')][string]$Key,
    [ValidateSet('ClosedBeta','Stable')][string]$Channel = 'ClosedBeta',
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [ValidateRange(1,65534)][int]$BetaNumber = 1,
    [string]$Output = 'artifacts/tracker'
)
$ErrorActionPreference = 'Stop'

# Use the exact packages restored for Desktop, before Build-Feed restores other projects.
function Copy-DependencyNotices([string]$Destination) {
    $assets = Get-Content -LiteralPath 'GameStatsTracker.Desktop/obj/project.assets.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    $paths = @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object { $_.Value.path })
    if ($Standalone) {
        $config = Get-Content -LiteralPath (Join-Path $Destination 'GameStatsTracker.Desktop.runtimeconfig.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        $runtime = $config.runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
        if (!$runtime.version) { throw 'Could not determine the bundled .NET runtime version.' }
        $paths += "microsoft.netcore.app.runtime.win-x64/$($runtime.version)"
    }
    foreach ($path in $paths) {
        if ($Standalone -and $path -match '^.+\.nativeassets\.(linux|macos|webassembly)/') { continue }
        $folder = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $path } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (!$folder) { throw "Missing restored package: $path" }
        $notices = Get-ChildItem -LiteralPath $folder -File | Where-Object {
            $_.Name -match '^(license|third[-.]?party[-.]?notices)(\.(txt|md))?$'
        }
        if ($notices) {
            $target = Join-Path $Destination ('licenses/' + $path.Replace('/', '-'))
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            $notices | Copy-Item -Destination $target
        }
    }
}

Push-Location $PSScriptRoot
try {
    if (Test-Path -LiteralPath $Output) { throw 'Select a new output directory for a clean publication.' }
    $options = @('publish','GameStatsTracker.Desktop','-c','Release','-o',$Output,"-p:GSTChannel=$Channel")
    if ($Version) { $options += "-p:GSTVersion=$Version" }
    if ($Channel -eq 'ClosedBeta') { $options += "-p:GSTBetaNumber=$BetaNumber" }
    $bundleFeed = $PSCmdlet.ParameterSetName -eq 'Standalone'
    if ($Standalone) {
        $options += @('-r','win-x64','--self-contained','true','-p:PublishTrimmed=false')
    }
    if ($bundleFeed) {
        $Key = (Resolve-Path -LiteralPath $Key).Path
    } else {
        $privateBeta = $Channel -eq 'ClosedBeta' -and $Feed -cmatch '\Agithub-private:[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*\z'
        if (!$privateBeta -and $Feed -notmatch '^https://' -and ![IO.Path]::IsPathRooted($Feed)) {
            throw 'Specify an HTTPS feed directory, an absolute local directory or github-private:owner/repo (ClosedBeta only).'
        }
        $pem = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $PublicKey).Path).Trim()
    }
    & dotnet @options
    if ($LASTEXITCODE) { throw 'Desktop publication failed.' }
    Get-ChildItem -LiteralPath $Output -Filter '*.pdb' -File -Recurse | Remove-Item
    $files = Get-ChildItem -LiteralPath $Output -File -Recurse | Where-Object {
        $_.Name -match 'DevTools|GST\.Publisher|GameStatsTracker\.Games\.|^GST\.|\.gst(game|map|proj)$|\.pem$'
    }
    if ($files) { throw "Unexpected content in the publication: $files" }
    Copy-DependencyNotices $Output
    if ($bundleFeed) {
        & "$PSScriptRoot/Build-Feed.ps1" -Channel $Channel -Key $Key -Output (Join-Path $Output 'feed')
        $publisher = 'tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll'
        $pem = (& dotnet $publisher public-key $Key) -join "`n"
        if ($LASTEXITCODE) { throw 'Could not export the publisher public key.' }
    }
    if ($pem -notmatch '\A-----BEGIN PUBLIC KEY-----[A-Za-z0-9+/=\s]+-----END PUBLIC KEY-----\z') {
        throw 'Only a public SPKI PEM key may be included in Desktop.'
    }
    $pem | Set-Content -LiteralPath (Join-Path $Output 'publisher.pem') -Encoding ASCII
    if (!$bundleFeed) { $Feed | Set-Content -LiteralPath (Join-Path $Output 'feed.txt') -Encoding UTF8 }
} finally { Pop-Location }
