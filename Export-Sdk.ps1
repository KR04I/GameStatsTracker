param([string]$Destination = 'artifacts/sdk', [string]$Version = '1.0.2')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    $projects = @('GameStatsTracker.Core', 'GameStatsTracker.Maps.Core', 'GameStatsTracker.Maps.Avalonia',
                  'GameStatsTracker.SDK', 'GameStatsTracker.SDK.Avalonia', 'GameStatsTracker.Packages', 'GameStatsTracker.Games.BioShock', 'tools/GST.Publisher')
    foreach ($project in $projects) {
        dotnet pack $project -o $target -c Release "-p:Version=$Version" -p:NuGetAudit=false -v:q
        if ($LASTEXITCODE) { throw "Cannot pack $project" }
    }
    Write-Host $target
} finally { Pop-Location }
