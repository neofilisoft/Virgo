$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet build --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $LASTEXITCODE" }

    $runtimeFiles = Get-ChildItem (Join-Path $root 'Runtime') -Filter '*.cs' -File -Recurse
    $runtimeText = ($runtimeFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
    if ($runtimeText -match '\bGameLoop\b|\bVirgoRuntime\b|Virgo\.Editor') { throw 'Runtime API has a forbidden name or Editor dependency.' }
    if ($runtimeText -match '[A-Z]:\\Users\\') { throw 'Runtime source contains an absolute user path.' }

    $projectFiles = Get-ChildItem (Join-Path $root 'Project') -Filter '*.cs' -File -Recurse
    $projectText = ($projectFiles | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
    if ($projectText -match '[A-Z]:\\Users\\') { throw 'Project source contains an absolute user path.' }

    Write-Host 'Virgo verification passed.'
}
finally { Pop-Location }
