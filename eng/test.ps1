param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$tests = Join-Path $root "tests\PrinterTool.Core.Tests\PrinterTool.Core.Tests.csproj"

dotnet test $tests -c $Configuration --nologo
exit $LASTEXITCODE
