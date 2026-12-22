param([string]$Key, [string]$Output, [string[]]$Games = @(), [switch]$Development)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Build([string[]]$Parameters) {
        & dotnet @Parameters
        if ($LASTEXITCODE) { throw "dotnet failed: $Parameters" }
    }
    $channel = 'release'
    if ($Development) {
        if ($Key -or $Output) { throw 'Development uses only the local key and artifacts/feed.' }
        $channel = 'development'
        $Output = 'artifacts/feed'
    } else {
        if (!$Output) { $Output = 'artifacts/release-feed' }
        if ((Test-Path -LiteralPath $Output) -and (Get-ChildItem -LiteralPath $Output -Force)) {
            throw 'Select a new, empty -Output directory to avoid publishing stale packages.'
        }
    }
    Build @('build','tools/GST.Publisher/GST.Publisher.csproj','-c','Release')
    $publisher = 'tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll'
    $modules = @(Build (@($publisher,'modules',$channel) + $Games))
    if (!$Key) {
        Build @($publisher,'dev-key','artifacts')
        $Key = 'artifacts/local-only.pem'
    }
    foreach ($game in $modules) {
        Build @('build',"Modules/$game/GST.$game.csproj",'-c','Release')
    }
    Build (@($publisher,'build-feed',$channel,$Output,$Key) + $Games)
} finally { Pop-Location }
