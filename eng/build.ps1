param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root "PrinterTool.sln"

dotnet build $solution -c $Configuration --nologo
exit $LASTEXITCODE
