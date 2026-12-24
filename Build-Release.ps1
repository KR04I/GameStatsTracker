[CmdletBinding()]
param(
    [ValidateSet('ClosedBeta','Stable')][string]$Channel = 'ClosedBeta',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.1.0',
    [ValidateRange(1,65534)][int]$BetaNumber = 4,
    [ValidatePattern('^[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*$')][string]$Repository = 'KR04I/GameStatsTracker',
    [string]$FeedUrl,
    [string]$ReuseInstaller,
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
    $releaseApi = "https://api.github.com/repos/$Repository/releases"
    if (!$FeedUrl) { $FeedUrl = $releaseApi }
    $uri = [uri]$FeedUrl
    if (!$uri.IsAbsoluteUri -or $uri.Scheme -ne 'https' -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or $FeedUrl -match '\s') {
        throw 'Use a base HTTPS address without credentials, query parameters or fragments.'
    }
    $feed = $uri.AbsoluteUri.TrimEnd('/')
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
    $distribution = (New-Item -ItemType Directory -Path (Join-Path $Output 'feed')).FullName
    & "$PSScriptRoot/Build-Feed.ps1" -Key $Key -Output $distribution -Channel $Channel
    $setupName = "GameStatsTracker-$fullVersion-win-x64-Setup.exe"
    if ($ReuseInstaller) {
        # A new Inno build of the same version is not byte-identical to the EXE already on GitHub.
        $prior = (Resolve-Path -LiteralPath $ReuseInstaller).Path
        $priorFeed = (Get-Content -LiteralPath (Join-Path $prior 'feed-url.txt') -Raw).Trim()
        if ($priorFeed -cne $feed) { throw 'Cannot reuse an installer built for another feed.' }
        $priorSetup = Join-Path $prior "assets/$setupName"
        $checksum = (Get-FileHash -LiteralPath $priorSetup -Algorithm SHA256).Hash
        if ((Get-Content -LiteralPath (Join-Path $prior 'SHA256SUMS.txt')) -cnotcontains "$checksum  $setupName") {
            throw 'Original installer checksum mismatch.'
        }
        Copy-Item -LiteralPath $priorSetup -Destination $assets
    } else {
        $iscc = Get-Compiler $work
        & dotnet $publisher public-key $Key | Set-Content -LiteralPath $public -Encoding ASCII
        if ($LASTEXITCODE) { throw 'Public key export failed.' }
        & "$PSScriptRoot/Publish-Tracker.ps1" -Standalone -Feed $feed -PublicKey $public -Output $desktop -Channel $Channel -Version $Version -BetaNumber $BetaNumber
        if (Test-Path -LiteralPath (Join-Path $desktop 'feed')) { throw 'Installer must not contain a feed.' }
        Set-Content -LiteralPath (Join-Path $desktop 'updates.enabled') -Value $Channel -Encoding ASCII
        & $iscc /Q "/DDesktop=$desktop" "/DAssets=$assets" "/DAppVersion=$fullVersion" "/DChannel=$Channel" "/DRepository=$Repository" "$PSScriptRoot/tools/installer/GameStatsTracker.iss"
        if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
    }
    $setup = Get-Item -LiteralPath (Join-Path $assets $setupName)
    # Sign the single installer. GitHub serves it from v<version>; the feed needs only the signed descriptor.
    & dotnet $publisher sign-desktop $Channel $fullVersion $assets $Key
    if ($LASTEXITCODE) { throw 'Installer manifest signing failed.' }
    Move-Item -LiteralPath (Join-Path $assets 'desktop.json') -Destination $distribution
    if ($feed -ne $releaseApi) { Copy-Item -LiteralPath $setup.FullName -Destination $distribution }
    $files = @(Get-ChildItem -LiteralPath $distribution -File)
    if ($feed -eq $releaseApi) { $files += $setup }
    $files | Sort-Object Name | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $_.Name
    } | Set-Content -LiteralPath (Join-Path $Output 'SHA256SUMS.txt') -Encoding ASCII
    $Repository | Set-Content -LiteralPath (Join-Path $Output 'repository.txt') -Encoding ASCII
    $feed | Set-Content -LiteralPath (Join-Path $Output 'feed-url.txt') -Encoding ASCII
    $signed = Get-Content -LiteralPath (Join-Path $distribution 'catalog.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $catalog = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($signed.payload)) | ConvertFrom-Json
    $games = @($catalog.games | ForEach-Object { '- {0} {1} ({2})' -f $_.title, $_.edition, $_.version })
    $notes = Get-Content -LiteralPath 'tools/installer/Release.md' -Raw -Encoding UTF8
    $access = if ($beta) { Get-Content -LiteralPath 'tools/installer/Beta.md' -Raw -Encoding UTF8 } else { '' }
    $notes = $notes.Replace('{{ACCESS}}',[string]$access).Replace('{{GAMES}}',($games -join "`n")).Replace('{{VERSION}}',$fullVersion)
    $notes = $notes.Replace('{{INSTALLER}}',$setup.Name).Replace('{{HASH}}',(Get-FileHash $setup.FullName -Algorithm SHA256).Hash)
    $notes | Set-Content -LiteralPath (Join-Path $Output 'Release.md') -Encoding UTF8
    if ($feed -eq $releaseApi) {
        $feedNotes = Get-Content -LiteralPath 'tools/installer/Feed.md' -Raw -Encoding UTF8
        $feedNotes.Replace('{{REPOSITORY}}',$Repository).Replace('{{VERSION}}',$fullVersion) | Set-Content -LiteralPath (Join-Path $Output 'Feed.md') -Encoding UTF8
    }
    if ($beta) {
        & "$PSScriptRoot/Publish-Beta.ps1" -Directory $Output -CheckOnly
    }
    Write-Host "Release ready locally: $assets"
    if ($feed -eq $releaseApi) {
        $prefix = if ($beta) { 'gst-feed-beta-' } else { 'gst-feed-stable-' }
        Write-Host "Repository $Repository. Setup tag: v$fullVersion. Catalog pre-release: $prefix<unique number>. No upload was made."
    } else { Write-Host "Host the contents of $distribution at $feed. No upload was made." }
} finally {
    if ($work) { Remove-Item -LiteralPath $work -Recurse -Force }
    Pop-Location
}
