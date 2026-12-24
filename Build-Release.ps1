[CmdletBinding()]
param(
    [ValidateSet('ClosedBeta','Stable')][string]$Channel = 'ClosedBeta',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.1.0',
    [ValidateRange(1,65534)][int]$BetaNumber = 1,
    [ValidatePattern('^[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*$')][string]$Repository = 'KR04I/GameStatsTracker',
    [string]$Key,
    [switch]$NewKey,
    [string]$Output,
    [string]$Compiler
)
$ErrorActionPreference = 'Stop'

function Get-Compiler([string]$Work) {
    if ($Compiler) { return (Resolve-Path -LiteralPath $Compiler).Path }
    # Use a pinned compiler without installing system components. Extract only the verified archive.
    $package = 'tools.innosetup.6.7.3.nupkg'
    $archive = Join-Path $PSScriptRoot "artifacts/$package"
    if (!(Test-Path -LiteralPath $archive)) {
        Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.7.3/$package" -OutFile $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne 'F780898E402FF80612CC8D9FCB8C6E02932BD1CB4C900FFDAA31F9341CFB49F4') {
        throw "Unexpected Inno Setup package hash. Check or remove $archive."
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, (Join-Path $Work 'inno'))
    return (Join-Path $Work 'inno/tools/ISCC.exe')
}

$work = $null
Push-Location $PSScriptRoot
try {
    $beta = $Channel -eq 'ClosedBeta'
    $Channel = if ($beta) { 'ClosedBeta' } else { 'Stable' }
    if (([version]$Version).ToString() -cne $Version) { throw 'Use a canonical version x.y.z.' }
    $fullVersion = if ($beta) { "$Version-beta.$BetaNumber" } else { $Version }
    $feed = if ($beta) { "github-private:$Repository" } else { "https://github.com/$Repository/releases/latest/download" }
    if (!$Output) { $Output = "artifacts/releases/$fullVersion" }
    if (Test-Path -LiteralPath $Output) { throw 'Choose a new -Output directory.' }
    if (!$Key) { $Key = Join-Path $env:LOCALAPPDATA "GameStatsTracker.Publisher/$Channel.pem" }
    if (!$NewKey -and !(Test-Path -LiteralPath $Key -PathType Leaf)) { throw "Specify -Key or use -NewKey once for the first release. Expected: $Key" }
    if ($NewKey -and (Test-Path -LiteralPath $Key)) { throw 'The publisher key already exists. Omit -NewKey to keep it.' }
    if ($NewKey -and $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Key).StartsWith("$PSScriptRoot\", [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Keep new signing keys outside the repository.'
    }
    New-Item -ItemType Directory -Path 'artifacts' -Force | Out-Null
    $work = (New-Item -ItemType Directory -Path ('artifacts/build-' + [guid]::NewGuid().ToString('N'))).FullName
    $iscc = Get-Compiler $work
    $desktop = Join-Path $work 'desktop'
    $public = Join-Path $work 'public.pem'
    $publisher = 'tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll'
    if ($NewKey) {
        & dotnet build tools/GST.Publisher -c Release
        if ($LASTEXITCODE) { throw 'Publisher build failed.' }
        & dotnet $publisher new-key $Key
        if ($LASTEXITCODE) { throw 'Key creation failed.' }
        Write-Host "Keep a secure backup of the signing key outside the repository: $Key"
    }
    $Key = (Resolve-Path -LiteralPath $Key).Path
    $assets = (New-Item -ItemType Directory -Path (Join-Path $Output 'assets')).FullName
    & "$PSScriptRoot/Build-Feed.ps1" -Key $Key -Output $assets -Channel $Channel
    & dotnet $publisher public-key $Key | Set-Content -LiteralPath $public -Encoding ASCII
    if ($LASTEXITCODE) { throw 'Public key export failed.' }
    & "$PSScriptRoot/Publish-Tracker.ps1" -Standalone -Feed $feed -PublicKey $public -Output $desktop -Channel $Channel -Version $Version -BetaNumber $BetaNumber
    if (Test-Path -LiteralPath (Join-Path $desktop 'feed')) { throw 'Installer must not contain a feed.' }
    Set-Content -LiteralPath (Join-Path $desktop 'updates.enabled') -Value $Channel -Encoding ASCII
    & $iscc /Q "/DDesktop=$desktop" "/DAssets=$assets" "/DAppVersion=$fullVersion" "/DChannel=$Channel" "/DRepository=$Repository" "$PSScriptRoot/tools/installer/GameStatsTracker.iss"
    if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
    & dotnet $publisher sign-desktop $Channel $fullVersion $assets $Key
    if ($LASTEXITCODE) { throw 'Installer manifest signing failed.' }
    Get-ChildItem -LiteralPath $assets -File | Sort-Object Name | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $_.Name
    } | Set-Content -LiteralPath (Join-Path $assets 'SHA256SUMS.txt') -Encoding ASCII
    $Repository | Set-Content -LiteralPath (Join-Path $Output 'repository.txt') -Encoding ASCII
    $setup = Get-Item -LiteralPath (Join-Path $assets "GameStatsTracker-$fullVersion-win-x64-Setup.exe")
    $signed = Get-Content -LiteralPath (Join-Path $assets 'catalog.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $catalog = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($signed.payload)) | ConvertFrom-Json
    $games = @($catalog.games | ForEach-Object { '- {0} {1} ({2})' -f $_.title, $_.edition, $_.version })
    $notes = Get-Content -LiteralPath 'tools/installer/Release.md' -Raw -Encoding UTF8
    $access = if ($beta) { Get-Content -LiteralPath 'tools/installer/Beta.md' -Raw -Encoding UTF8 } else { '' }
    $notes = $notes.Replace('{{ACCESS}}',[string]$access).Replace('{{GAMES}}',($games -join "`n")).Replace('{{VERSION}}',$fullVersion)
    $notes = $notes.Replace('{{INSTALLER}}',$setup.Name).Replace('{{HASH}}',(Get-FileHash $setup.FullName -Algorithm SHA256).Hash)
    $notes | Set-Content -LiteralPath (Join-Path $Output 'Release.md') -Encoding UTF8
    Write-Host "Release ready locally: $assets"
    Write-Host "Source: $feed"
} finally {
    if ($work) { Remove-Item -LiteralPath $work -Recurse -Force }
    Pop-Location
}
