$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$glslDir = Join-Path $root 'Engine\Shaders\GLSL'
$hlslDir = Join-Path $root 'Engine\Shaders\HLSL'

function Resolve-Tool {
    param([string]$Name, [string]$EnvHint)
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    if ($EnvHint -and (Test-Path $EnvHint)) { return $EnvHint }
    return $null
}

$glslang = Resolve-Tool -Name 'glslangValidator' -EnvHint $(if ($env:VULKAN_SDK) { Join-Path $env:VULKAN_SDK 'Bin\glslangValidator.exe' } else { $null })
$dxc = Resolve-Tool -Name 'dxc' -EnvHint $(if ($env:VULKAN_SDK) { Join-Path $env:VULKAN_SDK 'Bin\dxc.exe' } else { $null })

$failures = New-Object System.Collections.Generic.List[string]
$glslCount = 0
$hlslCount = 0
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("virgo-shaders-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null

try {
    if (-not (Test-Path $glslDir)) { throw "GLSL directory not found: $glslDir" }
    if (-not $glslang) {
        $failures.Add('glslangValidator not found. Install the Vulkan SDK or put glslangValidator on PATH.')
    }
    else {
        foreach ($file in Get-ChildItem $glslDir -File | Sort-Object Name) {
            $stage = if ($file.Extension -eq '.vert') { 'vert' } elseif ($file.Extension -eq '.frag') { 'frag' } else { continue }
            $glslCount++
            $log = & $glslang -S $stage $file.FullName 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0) {
                $failures.Add("GLSL $($file.Name): $($log.Trim())")
                Write-Host ("GLSL {0,-24} FAIL" -f $file.Name) -ForegroundColor Red
            }
            else {
                Write-Host ("GLSL {0,-24} OK" -f $file.Name) -ForegroundColor Green
            }
        }
    }

    if (-not (Test-Path $hlslDir)) { throw "HLSL directory not found: $hlslDir" }
    if (-not $dxc) {
        $failures.Add('dxc not found. Install the DirectX Shader Compiler or put dxc on PATH.')
    }
    else {
        foreach ($file in Get-ChildItem $hlslDir -File -Filter '*.hlsl' | Sort-Object Name) {
            $isVertex = $file.Name -like '*.vert.hlsl'
            $target = if ($isVertex) { 'vs_6_0' } else { 'ps_6_0' }
            $entry = if ($isVertex) { 'VSMain' } else { 'PSMain' }
            $out = Join-Path $work ($file.BaseName + '.dxil')
            $hlslCount++
            $log = & $dxc -T $target -E $entry -Fo $out $file.FullName 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $out)) {
                $failures.Add("HLSL $($file.Name): $($log.Trim())")
                Write-Host ("HLSL {0,-24} FAIL" -f $file.Name) -ForegroundColor Red
            }
            else {
                Write-Host ("HLSL {0,-24} OK" -f $file.Name) -ForegroundColor Green
            }
        }
    }
}
finally {
    if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}

Write-Host ''
Write-Host ("GLSL validated: {0}   HLSL validated: {1}" -f $glslCount, $hlslCount)
if ($failures.Count -gt 0) {
    Write-Host 'Shader validation failed:' -ForegroundColor Red
    foreach ($failure in $failures) { Write-Host "  - $failure" -ForegroundColor Red }
    exit 1
}
Write-Host 'Shader validation passed.' -ForegroundColor Green
exit 0
