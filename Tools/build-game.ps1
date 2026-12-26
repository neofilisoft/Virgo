param(
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][string]$RuntimeIdentifier,
    [string]$Output = "build"
)
$ErrorActionPreference = "Stop"
$projectPath = (Resolve-Path -LiteralPath $Project).Path
$outputPath = Join-Path (Get-Location) $Output
dotnet publish $projectPath -c Release -r $RuntimeIdentifier --self-contained false -o $outputPath
if ($LASTEXITCODE -ne 0) { throw "Virgo build failed with exit code $LASTEXITCODE" }
