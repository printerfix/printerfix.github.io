param(
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\PrinterTool.App\PrinterTool.App.csproj"
if ([string]::IsNullOrWhiteSpace($Output)) { $Output = Join-Path $root "release" }
elseif (-not [System.IO.Path]::IsPathRooted($Output)) { $Output = Join-Path $root $Output }

$versionScript = Join-Path $PSScriptRoot "version.ps1"
$version = & $versionScript
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($version)) {
    Write-Error "Could not read the version from Directory.Build.props."
    exit 1
}
$version = ([string]$version).Trim()
$manifestVersion = & $versionScript -ManifestVersion
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($manifestVersion)) {
    Write-Error "Could not read the manifest version from Directory.Build.props."
    exit 1
}
$manifestVersion = ([string]$manifestVersion).Trim()

$appDir = Join-Path $Output "app"
if (Test-Path -LiteralPath $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
New-Item -ItemType Directory -Path $appDir -Force | Out-Null

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false -o $appDir --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exePath = Join-Path $appDir "PrinterTool.exe"
foreach ($required in @("PrinterTool.exe", "catalog\drivers.json", "catalog\drivers.json.sig", "third_party\7zip\7za.exe", "third_party\7zip\License.txt")) {
    if (-not (Test-Path -LiteralPath (Join-Path $appDir $required) -PathType Leaf)) {
        Write-Error "Published output is missing $required."
        exit 1
    }
}

# The exe must carry the version and the app manifest generated from Directory.Build.props.
$fileVersion = (Get-Item -LiteralPath $exePath).VersionInfo.FileVersion
if ($fileVersion -ne $manifestVersion) {
    Write-Error "PrinterTool.exe FileVersion '$fileVersion' does not match version $manifestVersion from Directory.Build.props."
    exit 1
}
$exeText = [System.Text.Encoding]::GetEncoding(28591).GetString([System.IO.File]::ReadAllBytes($exePath))
if (-not $exeText.Contains("assemblyIdentity version=`"$manifestVersion`"")) {
    Write-Error "PrinterTool.exe does not contain the app manifest version $manifestVersion generated from app.manifest.template."
    exit 1
}

$zipName = "PrinterTool-$version-win-x64.zip"
$zipPath = Join-Path $Output $zipName
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($appDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $appDir -Recurse -Force

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $Output "SHA256SUMS.txt"
"$hash  $zipName" | Set-Content -LiteralPath $sumsPath -Encoding ascii
Write-Host "Created $zipPath ($([math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)) MB)"
Write-Host "SHA-256: $hash"
exit 0
