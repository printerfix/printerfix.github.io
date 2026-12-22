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
  $queueName = ([string]$req.queueName).ToLowerInvariant()
  $portName = ([string]$req.portName).ToLowerInvariant()
  $candidates = New-Object System.Collections.ArrayList
  $base = 'HKLM:\SYSTEM\CurrentControlSet\Enum\SWD\DAFWSDProvider'
  if (Test-Path -LiteralPath $base) {
    foreach ($key in @(Get-ChildItem -LiteralPath $base -ErrorAction SilentlyContinue)) {
      $props = Get-ItemProperty -LiteralPath $key.PSPath -ErrorAction SilentlyContinue
      if ($null -eq $props) { continue }
      $text = ''
      foreach ($p in $props.PSObject.Properties) {
        if ($p.Name -like 'PS*') { continue }
        if ($p.Value -is [string]) { $text += ' ' + $p.Value }
        elseif ($p.Value -is [string[]]) { $text += ' ' + ($p.Value -join ' ') }
      }
      $matches = [regex]::Matches($text, '(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])')
      foreach ($m in $matches) {
        $addr = $m.Value
        $matchedQueue = $false
        if ($queueName.Length -gt 0 -and $text.ToLowerInvariant().Contains($queueName)) { $matchedQueue = $true }
        if ($portName.Length -gt 0 -and $text.ToLowerInvariant().Contains($portName)) { $matchedQueue = $true }
        $source = 'Registry WSD provider location'
        if ($matchedQueue) { $source = 'Registry WSD provider matches this printer' }
        [void]$candidates.Add(@{ address = $addr; source = $source; matched = $matchedQueue; key = $key.PSChildName; text = $text.Trim() })
      }
    }
  }
  Write-Response $true @{ candidates = $candidates.ToArray() } $null
} catch {
  Write-Response $false $null $_.Exception.Message
}
