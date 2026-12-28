param(
    [string]$OutputDirectory = 'Engine\Shaders\Compiled',
    [switch]$Spirv,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$hlslDir = Join-Path $root 'Engine\Shaders\HLSL'
$glslDir = Join-Path $root 'Engine\Shaders\GLSL'
$outDir = Join-Path $root $OutputDirectory

function Resolve-Tool {
    param([string]$Name)
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    if ($env:VULKAN_SDK) {
        $candidate = Join-Path $env:VULKAN_SDK "Bin\$Name.exe"
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

$dxc = Resolve-Tool -Name 'dxc'
$glslang = if ($Spirv) { Resolve-Tool -Name 'glslangValidator' } else { $null }

if (-not (Test-Path $hlslDir)) { throw "HLSL directory not found: $hlslDir" }
if (-not $dxc) { throw 'dxc not found. Install the DirectX Shader Compiler or put dxc on PATH.' }
if ($Spirv -and -not $glslang) { throw 'glslangValidator not found but -Spirv was requested.' }

New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$compiled = 0
$skipped = 0

foreach ($file in Get-ChildItem $hlslDir -File -Filter '*.hlsl' | Sort-Object Name) {
    $isVertex = $file.Name -like '*.vert.hlsl'
    $target = if ($isVertex) { 'vs_6_0' } else { 'ps_6_0' }
    $entry = if ($isVertex) { 'VSMain' } else { 'PSMain' }
    $stage = if ($isVertex) { 'vs' } else { 'ps' }
    $name = $file.Name -replace '\.(vert|frag)\.hlsl$', ''
    $destination = Join-Path $outDir ("{0}.{1}.cso" -f $name, $stage)

    if (-not $Force -and (Test-Path $destination) -and ((Get-Item $destination).LastWriteTimeUtc -ge $file.LastWriteTimeUtc)) {
        $skipped++
        continue
    }

    $log = & $dxc -T $target -E $entry -Fo $destination $file.FullName 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $destination)) {
        throw "dxc failed for $($file.Name): $($log.Trim())"
    }
    $compiled++
    Write-Host ("{0,-24} -> {1}" -f $file.Name, (Split-Path $destination -Leaf)) -ForegroundColor Green
}

if ($Spirv) {
    foreach ($file in Get-ChildItem $glslDir -File | Sort-Object Name) {
        $stage = if ($file.Extension -eq '.vert') { 'vertex' } elseif ($file.Extension -eq '.frag') { 'fragment' } else { continue }
        $destination = Join-Path $outDir ("{0}.spv" -f $file.BaseName)
        if (-not $Force -and (Test-Path $destination) -and ((Get-Item $destination).LastWriteTimeUtc -ge $file.LastWriteTimeUtc)) { continue }
        $log = & $glslang -V -S $(if ($file.Extension -eq '.vert') { 'vert' } else { 'frag' }) -o $destination $file.FullName 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { throw "glslangValidator failed for $($file.Name): $($log.Trim())" }
        $compiled++
        Write-Host ("{0,-24} -> {1}" -f $file.Name, (Split-Path $destination -Leaf)) -ForegroundColor Cyan
    }
}

Write-Host ''
Write-Host ("Shader artifacts: compiled {0}, up to date {1}, output '{2}'" -f $compiled, $skipped, $OutputDirectory)
exit 0
