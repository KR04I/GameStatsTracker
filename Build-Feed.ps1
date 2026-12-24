param([string]$Key, [string]$Output, [string[]]$Games = @(), [switch]$Development,
      [ValidateSet('ClosedBeta','Stable')][string]$Channel = 'Stable')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Build([string[]]$Parameters) {
        & dotnet @Parameters
        if ($LASTEXITCODE) { throw "dotnet failed: $Parameters" }
    }
    $mode = $Channel
    if ($Development) {
        if ($Key -or $Output -or $PSBoundParameters.ContainsKey('Channel')) { throw 'Development uses only the local key and artifacts/feed.' }
        $mode = 'development'
        $Output = 'artifacts/feed'
    } else {
        if (!$Output) { $Output = if ($Channel -eq 'ClosedBeta') { 'artifacts/beta-feed' } else { 'artifacts/release-feed' } }
        if ((Test-Path -LiteralPath $Output) -and (Get-ChildItem -LiteralPath $Output -Force)) {
            throw 'Select a new, empty -Output directory to avoid publishing stale packages.'
        }
    }
    Build @('build','tools/GST.Publisher/GST.Publisher.csproj','-c','Release')
    $publisher = 'tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll'
    $modules = @(Build (@($publisher,'modules',$mode) + $Games))
    if (!$Key) {
        Build @($publisher,'dev-key','artifacts')
        $Key = 'artifacts/local-only.pem'
    }
    foreach ($game in $modules) {
        Build @('build',"Modules/$game/GST.$game.csproj",'-c','Release')
    }
    Build (@($publisher,'build-feed',$mode,$Output,$Key) + $Games)
} finally { Pop-Location }
