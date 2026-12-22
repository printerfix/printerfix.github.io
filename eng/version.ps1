param(
    [switch]$ManifestVersion
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $root "Directory.Build.props"
if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
    Write-Error "Version file Directory.Build.props is missing."
}
[xml]$props = Get-Content -LiteralPath $propsPath
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($version)) {
    Write-Error "Directory.Build.props has no <Version> value."
}
$version = $version.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') {
    Write-Error "Directory.Build.props Version '$version' is not a valid version such as 1.0.1."
}

if ($ManifestVersion) {
    $numeric = [regex]::Match($version, '^\d+(\.\d+){0,3}').Value
    $parts = @($numeric.Split('.'))
    while ($parts.Count -lt 4) { $parts += "0" }
    Write-Output (($parts[0..3]) -join '.')
} else {
    Write-Output $version
}
exit 0
