param(
  [Parameter(Mandatory=$true)][string]$Request,
  [Parameter(Mandatory=$true)][string]$Response
)
$ErrorActionPreference = 'Stop'
function Write-Response($ok, $data, $errorText) {
  $obj = @{ ok = [bool]$ok; data = $data; error = $errorText }
  $json = $obj | ConvertTo-Json -Depth 8 -Compress
  [System.IO.File]::WriteAllText($Response, $json, (New-Object System.Text.UTF8Encoding($false)))
}
try {
  $req = Get-Content -LiteralPath $Request -Raw -Encoding UTF8 | ConvertFrom-Json
  if (-not (Test-Path -LiteralPath $req.infPath -PathType Leaf)) {
    Write-Response $true @{ valid = $false; hasCatalogFile = $false; subject = ''; catalogPath = ''; message = 'The driver file was not found.' } $null
    exit 0
  }
  $dir = Split-Path -Parent $req.infPath
  $base = [System.IO.Path]::GetFileNameWithoutExtension($req.infPath)
  $cats = @(Get-ChildItem -LiteralPath $dir -Filter '*.cat' -File -ErrorAction SilentlyContinue)
  $preferred = @($cats | Where-Object { $_.BaseName -ieq $base })
  if ($preferred.Count -gt 0) { $cats = $preferred }
  if ($cats.Count -eq 0) {
    Write-Response $true @{ valid = $false; hasCatalogFile = $false; subject = ''; catalogPath = ''; message = 'The driver package has no catalog file, so Windows cannot verify it.' } $null
    exit 0
  }
  $brand = [string]$req.brand
  $messages = @()
  foreach ($cat in $cats) {
    $sig = Get-AuthenticodeSignature -LiteralPath $cat.FullName
    $subject = ''
    if ($sig.SignerCertificate -ne $null) { $subject = [string]$sig.SignerCertificate.Subject }
    $statusOk = ([string]$sig.Status -eq 'Valid')
    $subjectOk = $false
    if ($subject.Length -gt 0) {
      if ($subject -match '(?i)Microsoft') { $subjectOk = $true }
      elseif ($brand.Length -gt 0 -and $subject -match [regex]::Escape($brand)) { $subjectOk = $true }
      elseif ($brand -match '(?i)^other$' -and $subject.Length -gt 0) { $subjectOk = $true }
    }
    if ($statusOk -and $subjectOk) {
      Write-Response $true @{ valid = $true; hasCatalogFile = $true; subject = $subject; catalogPath = $cat.FullName; message = 'The driver package is signed.' } $null
      exit 0
    }
    $messages += ([string]$sig.Status + ' ' + [string]$sig.StatusMessage)
  }
  Write-Response $true @{ valid = $false; hasCatalogFile = $true; subject = ''; catalogPath = $cats[0].FullName; message = 'Windows cannot verify this driver package.' } $null
} catch {
  Write-Response $false $null $_.Exception.Message
}
