param(
    [Parameter(Mandatory = $true)]
    [string]$Tag,
    [Parameter(Mandatory = $true)]
    [string]$OutFile,
    [string]$NotesFile = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($NotesFile)) { $NotesFile = Join-Path $root "RELEASE_NOTES.md" }
elseif (-not [System.IO.Path]::IsPathRooted($NotesFile)) { $NotesFile = Join-Path $root $NotesFile }

$tag = $Tag.Trim()
$tagMatch = [regex]::Match($tag, '^v(?<version>\d+\.\d+\.\d+(?:[-.][0-9A-Za-z.-]+)?)$')
if (-not $tagMatch.Success) {
    Write-Error "Tag '$Tag' is not a release tag such as v1.0.2."
}
$version = $tagMatch.Groups[1].Value

if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) {
    Write-Error "RELEASE_NOTES.md is missing. Add a '## $version' section with short notes for users before you push $tag."
}
$lines = @(Get-Content -LiteralPath $NotesFile)
$heading = '^\s{0,3}##\s+v?' + [regex]::Escape($version) + '\s*$'
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match $heading) { $start = $i; break }
}
if ($start -lt 0) {
    Write-Error "RELEASE_NOTES.md has no '## $version' section. Add short notes for users before you push $tag."
}
$body = New-Object System.Collections.Generic.List[string]
for ($i = $start + 1; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^\s{0,3}#{1,2}\s+') { break }
    $body.Add($lines[$i])
}
$notes = (($body -join "`n").Trim())
if ([string]::IsNullOrWhiteSpace($notes)) {
    Write-Error "The '## $version' section in RELEASE_NOTES.md is empty. Add short notes for users."
}

$repo = $env:GITHUB_REPOSITORY
if ([string]::IsNullOrWhiteSpace($repo)) {
    try {
        $remote = (git -C $root remote get-url origin 2>$null)
        if (-not [string]::IsNullOrWhiteSpace($remote)) {
            $repoPath = ($remote.Trim() -replace '^.*github\.com[:/]', '') -replace '\.git$', ''
            if ($repoPath -match '^[^/\s]+/[^/\s]+$') { $repo = $repoPath }
        }
    } catch { }
}
$link = ""
if (-not [string]::IsNullOrWhiteSpace($repo)) {
    $prev = $null
    $prevExit = 1
    try {
        $prev = (git -C $root describe --tags --abbrev=0 "$tag^" 2>$null)
        $prevExit = $LASTEXITCODE
    } catch { $prevExit = 1 }
    if ($prevExit -eq 0 -and -not [string]::IsNullOrWhiteSpace($prev)) {
        $link = "https://github.com/$repo/compare/$($prev.Trim())...$tag"
    } else {
        $link = "https://github.com/$repo/commits/$tag"
    }
}
$text = $notes
if (-not [string]::IsNullOrWhiteSpace($link)) { $text = "$notes`n`n**Full changelog**: $link" }
$text = $text + "`n"

$outDir = Split-Path -Parent $OutFile
if (-not [string]::IsNullOrWhiteSpace($outDir) -and -not (Test-Path -LiteralPath $outDir -PathType Container)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
[System.IO.File]::WriteAllText($OutFile, $text, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Release notes for ${tag}:"
Write-Host $text
exit 0
