param(
    [string]$Manifest = "",
    [string]$Project = "",
    [ValidateSet("Windows", "Linux", "MacOS")][string]$Platform = "Windows",
    [string]$Configuration = "Release",
    [string]$Output = "",
    [switch]$SelfContained,
    [switch]$ReadyToRun,
    [switch]$NativeAot
)

$ErrorActionPreference = "Stop"
$virgoRoot = Split-Path -Parent $PSScriptRoot

$ridMap = @{
    "Windows" = "win-x64"
    "Linux"   = "linux-x64"
    "MacOS"   = "osx-x64"
}
$rid = $ridMap[$Platform]

# Platform specific executable naming. Linux ships a bare .x86_64 binary like Godot, macOS ships a bare binary, Windows keeps .exe.
$exeSuffix = switch ($Platform) {
    "Windows" { ".exe" }
    "Linux"   { ".x86_64" }
    "MacOS"   { "" }
    default   { ".exe" }
}
$isLinux = $Platform -eq "Linux"
$pathSep = [System.IO.Path]::DirectorySeparatorChar

$exeName = ""
$assetsRel = "assets"
$enablePhysics3D = $false
$enableLuaScripting = $false
$encryptResources = $true

if (-not [string]::IsNullOrWhiteSpace($Manifest)) {
    $manifestPath = (Resolve-Path -LiteralPath $Manifest).Path
    $projectDir = Split-Path -Parent $manifestPath
    $manifestObj = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $buildProjectRel = if ($manifestObj.buildProject) { $manifestObj.buildProject } else { "manifest.csproj" }
    $projectPath = (Resolve-Path -LiteralPath (Join-Path $projectDir $buildProjectRel)).Path
    $exeName = if ($manifestObj.executableName) { $manifestObj.executableName } else { [System.IO.Path]::GetFileNameWithoutExtension($projectPath) }
    if ($manifestObj.assetsDirectory) { $assetsRel = $manifestObj.assetsDirectory }
    if ($null -ne $manifestObj.enablePhysics3D) { $enablePhysics3D = [bool]$manifestObj.enablePhysics3D }
    if ($null -ne $manifestObj.enableLuaScripting) { $enableLuaScripting = [bool]$manifestObj.enableLuaScripting }
    if ($null -ne $manifestObj.encryptResources) { $encryptResources = [bool]$manifestObj.encryptResources }
}
elseif (-not [string]::IsNullOrWhiteSpace($Project)) {
    $projectPath = (Resolve-Path -LiteralPath $Project).Path
    $projectDir = Split-Path -Parent $projectPath
    $exeName = [System.IO.Path]::GetFileNameWithoutExtension($projectPath)
}
else {
    throw "Either -Manifest <manifest.json> or -Project <csproj> must be specified."
}

if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $projectDir "Build\$rid"
} else {
    $Output = [System.IO.Path]::GetFullPath($Output)
}

$dataDir = Join-Path $Output "Data"
$managedDir = Join-Path $dataDir "Managed"
$resourceDir = Join-Path $dataDir "Resource"
$saveDir = Join-Path $dataDir "Save"
$logsDir = Join-Path $dataDir "Logs"
$fontsDir = Join-Path $dataDir "Fonts"
$engineShadersDir = Join-Path $Output "Engine\Shaders\GLSL"

New-Item -ItemType Directory -Path $Output, $managedDir, $resourceDir, $saveDir, $logsDir, $fontsDir, $engineShadersDir -Force | Out-Null

$scFlag = if ($SelfContained.IsPresent) { "true" } else { "false" }
$physFlag = if ($enablePhysics3D) { "true" } else { "false" }
$luaFlag = if ($enableLuaScripting) { "true" } else { "false" }
$r2rFlag = if ($ReadyToRun.IsPresent) { "true" } else { "false" }
$aotFlag = if ($NativeAot.IsPresent) { "true" } else { "false" }

Write-Host "Publishing $exeName for $Platform ($rid) into Data/Managed/ (ReadyToRun=$r2rFlag, NativeAot=$aotFlag, Lua=$luaFlag) ..."
$publishArgs = @(
    $projectPath,
    "-c", $Configuration,
    "-r", $rid,
    "--self-contained", $scFlag,
    "-p:VirgoEnablePhysics3D=$physFlag",
    "-p:VirgoEnableLua=$luaFlag",
    "-p:PublishReadyToRun=$r2rFlag",
    "-o", $managedDir
)
if ($NativeAot.IsPresent) {
    $publishArgs += "-p:PublishAot=true"
}
if ($Configuration -eq "Release") {
    $publishArgs += "-p:DebugType=none"
    $publishArgs += "-p:DebugSymbols=false"
}
dotnet publish @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "Virgo export failed with exit code $LASTEXITCODE"
}

if ($Configuration -eq "Release") {
    Get-ChildItem -Path $managedDir -Include *.pdb,*.xml -Recurse -File | Remove-Item -Force -ErrorAction SilentlyContinue
}

# Move Engine/Shaders/GLSL from Data/Managed/Engine/Shaders/GLSL into Engine/Shaders/GLSL/
$publishedShaders = Join-Path $managedDir "Engine\Shaders\GLSL"
if (Test-Path $publishedShaders) {
    Copy-Item -Path (Join-Path $publishedShaders "*") -Destination $engineShadersDir -Recurse -Force
    Remove-Item -Path (Join-Path $managedDir "Engine") -Recurse -Force -ErrorAction SilentlyContinue
} else {
    $repoShaders = Join-Path $virgoRoot "Engine\Shaders\GLSL"
    if (Test-Path $repoShaders) {
        Copy-Item -Path (Join-Path $repoShaders "*.vert"), (Join-Path $repoShaders "*.frag") -Destination $engineShadersDir -Force
    }
}

# Copy primary NotoSans font into Data/Fonts/
$notoFont = Join-Path $virgoRoot "Assets\Fonts\NotoSansJP-VF.ttf"
if (Test-Path $notoFont) {
    Copy-Item -LiteralPath $notoFont -Destination (Join-Path $fontsDir "NotoSansJP-VF.ttf") -Force
}

# Pack assets into Data/Resource/resources.pak (SHA-256 + encrypted)
$assetsSource = Join-Path $projectDir $assetsRel
if (Test-Path $assetsSource) {
    if ($encryptResources) {
        $packerDll = Join-Path $virgoRoot "Tools\ResourcePacker\bin\Release\net8.0\ResourcePacker.dll"
        if (-not (Test-Path $packerDll)) {
            dotnet build (Join-Path $virgoRoot "Tools\ResourcePacker\ResourcePacker.csproj") -c Release | Out-Null
        }
        $pakOut = Join-Path $resourceDir "resources.pak"
        dotnet $packerDll $assetsSource $pakOut
        if ($LASTEXITCODE -ne 0) { throw "ResourcePacker failed with exit code $LASTEXITCODE" }
    } else {
        Copy-Item -Path (Join-Path $assetsSource "*") -Destination $resourceDir -Recurse -Force
    }
}

# Deploy CrashReporter.exe at root and CrashReporterUI into Data/Managed/
$crashMonitorExe = Join-Path $virgoRoot "Tools\CrashMonitor\bin\CrashMonitor.exe"
if (Test-Path $crashMonitorExe) {
    Copy-Item -LiteralPath $crashMonitorExe -Destination (Join-Path $Output "CrashReporter.exe") -Force
}
$crashUiDir = Join-Path $virgoRoot "Tools\CrashMonitor\bin"
foreach ($uiFile in @("CrashReporterUI.exe", "CrashReporterUI.dll", "CrashReporterUI.runtimeconfig.json", "CrashReporterUI.deps.json")) {
    $src = Join-Path $crashUiDir $uiFile
    if (Test-Path $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $managedDir $uiFile) -Force
    }
}

# Deploy native Launcher as <ExecutableName>.exe at root
if ($Platform -eq "Windows") {
    $launcherExe = Join-Path $virgoRoot "Tools\Launcher\bin\VirgoLauncher.exe"
    if (-not (Test-Path $launcherExe)) {
        throw "Native launcher not found at $launcherExe"
    }
    Copy-Item -LiteralPath $launcherExe -Destination (Join-Path $Output "$exeName.exe") -Force
}

Write-Host "Export succeeded: $(Join-Path $Output "$exeName.exe")"
