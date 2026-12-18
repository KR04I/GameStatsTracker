param([string]$Key, [string]$Output = 'artifacts/feed',
      [ValidateSet('Gta3De','BioShock')][string[]]$Games = @('Gta3De','BioShock'))
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Build([string[]]$Parameters) {
        & dotnet @Parameters
        if ($LASTEXITCODE) { throw "dotnet failed: $Parameters" }
    }
    Build @('build','tools/GST.Publisher/GST.Publisher.csproj','-c','Release','-p:NuGetAudit=false')
    $publisher = 'tools/GST.Publisher/bin/Release/net10.0/GST.Publisher.dll'
    if (!$Key) {
        Build @($publisher,'dev-key','artifacts')
        $Key = 'artifacts/local-only.pem'
    }
    foreach ($game in $Games) {
        $folder = "Modules/$game"
        Build @('build',"$folder/GST.$game.csproj",'-c','Release','-p:NuGetAudit=false')
        $stage = "artifacts/staging/$game"
        if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        New-Item -ItemType Directory -Force "$stage/runtime" | Out-Null
        Copy-Item "$folder/Project/*" $stage -Recurse -Force
        foreach ($dll in "GST.$game.dll","GameStatsTracker.Games.$game.dll") {
            Copy-Item "$folder/bin/Release/net10.0/$dll" "$stage/runtime/"
        }
        Build @($publisher,'pack',"$stage/game.gstproj",$Output,$Key)
    }
} finally { Pop-Location }
