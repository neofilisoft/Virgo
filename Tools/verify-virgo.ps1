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

    $shaderScripts = Get-ChildItem (Join-Path $root 'Engine\Shaders') -File -Recurse -Include '*.ps1'
    foreach ($script in $shaderScripts) {
        if ((Get-Content -LiteralPath $script.FullName -Raw) -match '[A-Z]:\\Users\\') { throw "Shader tooling contains an absolute user path: $($script.Name)" }
    }

    & pwsh -NoProfile -File (Join-Path $root 'Tools\validate-shaders.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Shader validation failed.' }

    & pwsh -NoProfile -File (Join-Path $root 'Tools\compile-shaders.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Shader compilation failed.' }

    dotnet run --project (Join-Path $root 'Tests\Shaders\ShaderBytecodeCheck\ShaderBytecodeCheck.csproj') -c Release -- (Join-Path $root 'Engine\Shaders\Compiled')
    if ($LASTEXITCODE -ne 0) { throw 'Shader bytecode check failed.' }

    Write-Host 'Virgo verification passed.'
}
finally { Pop-Location }
