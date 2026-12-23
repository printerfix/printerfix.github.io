param(
  [Parameter(Mandatory=$true)][string]$Request,
  [Parameter(Mandatory=$true)][string]$Response
)
$ErrorActionPreference = 'Stop'
function Write-Response($ok, $data, $errorText) {
  $obj = @{ ok = [bool]$ok; data = $data; error = $errorText }
  $json = $obj | ConvertTo-Json -Depth 12 -Compress
  [System.IO.File]::WriteAllText($Response, $json, (New-Object System.Text.UTF8Encoding($false)))
}
function S($v) { if ($null -eq $v) { return '' } return [string]$v }
try {
  Import-Module PrintManagement -ErrorAction Stop
  $printers = @(Get-Printer -Full -ErrorAction Stop)
  $ports = @(Get-PrinterPort -ErrorAction SilentlyContinue)
  $drivers = @(Get-PrinterDriver -ErrorAction SilentlyContinue)
  $tcpPorts = @(Get-CimInstance -ClassName Win32_TCPIPPrinterPort -ErrorAction SilentlyContinue)
  $wmiPrinters = @(Get-CimInstance -ClassName Win32_Printer -ErrorAction SilentlyContinue)

  $queues = New-Object System.Collections.ArrayList
  foreach ($p in $printers) {
    $drv = $null
    $drvMatches = @($drivers | Where-Object { $_.Name -eq $p.DriverName })
    if ($drvMatches.Count -gt 0) { $drv = $drvMatches[0] }
    $port = $null
    $portMatches = @($ports | Where-Object { $_.Name -eq $p.PortName })
    if ($portMatches.Count -gt 0) { $port = $portMatches[0] }
    $tcp = $null
    $tcpMatches = @($tcpPorts | Where-Object { $_.Name -eq $p.PortName })
    if ($tcpMatches.Count -gt 0) { $tcp = $tcpMatches[0] }
    $wmi = $null
    $wmiMatches = @($wmiPrinters | Where-Object { $_.Name -eq $p.Name })
    if ($wmiMatches.Count -gt 0) { $wmi = $wmiMatches[0] }

    $cfg = $null
    try { $cfg = Get-PrintConfiguration -PrinterName $p.Name -ErrorAction Stop } catch { }

    $jobList = New-Object System.Collections.ArrayList
    try {
      foreach ($j in @(Get-PrintJob -PrinterName $p.Name -ErrorAction Stop)) {
        $submitted = $null
        if ($null -ne $j.SubmittedTime) { try { $submitted = ([DateTime]$j.SubmittedTime).ToString('o') } catch { } }
        [void]$jobList.Add(@{
          id = [int]$j.Id
          document = (S $j.DocumentName)
          status = (S $j.JobStatus)
          submittedAt = $submitted
          pages = [int]$j.TotalPages
        })
      }
    } catch { }

    $portName = (S $p.PortName)
    $monitor = ''
    $ip = $null
    $portNumber = $null
    $protocol = 'Local Port'
    $protocolNumber = 0
    $snmp = $false
    $snmpCommunity = ''
    $lprQueue = ''
    $lprByteCounting = $false
    $isWsd = $false

    if ($null -ne $tcp) {
      $monitor = 'TCP/IP Port'
      if ($tcp.PrinterHostAddress) { $ip = [string]$tcp.PrinterHostAddress }
      if ($null -ne $tcp.PortNumber) { $portNumber = [int]$tcp.PortNumber }
      $protocolNumber = 1
      if ($null -ne $tcp.Protocol) { $protocolNumber = [int]$tcp.Protocol }
      if ($protocolNumber -eq 2) { $protocol = 'LPR' } else { $protocol = 'Raw (TCP)' }
      $snmp = [bool]$tcp.SNMPEnabled
      $snmpCommunity = (S $tcp.SNMPCommunity)
      $lprQueue = (S $tcp.Queue)
      $lprByteCounting = [bool]$tcp.ByteCount
    } elseif ($portName -match '^(?i)WSD-') {
      $monitor = 'WSD Port'
      $protocol = 'Windows network discovery (WSD)'
      $isWsd = $true
    } elseif ($portName.StartsWith('\\')) {
      $monitor = 'Shared printer'
      $protocol = 'Shared printer'
    } elseif ($portName -match '^(?i)USB') {
      $monitor = 'USB Port'
      $protocol = 'USB'
    } elseif ($portName -match '^(?i)(https?|ipp)://' -or ($null -ne $port -and $port.PSObject.Properties.Name -contains 'Description' -and ([string]$port.Description) -match '(?i)\bIPP\b')) {
      $monitor = 'IPP Port'
      $protocol = 'IPP (TCP)'
      $protocolNumber = 1
      $portNumber = 631
      if ($null -ne $port) {
        if ($port.PSObject.Properties.Name -contains 'Description' -and $port.Description) { $monitor = [string]$port.Description }
      }
      if ($portName -match '^(?i)(?:https?|ipp)://((?:\d{1,3}\.){3}\d{1,3})') { $ip = $Matches[1] }
    } else {
      if ($null -ne $port) {
        if ($port.PSObject.Properties.Name -contains 'Description' -and $port.Description) { $monitor = [string]$port.Description }
      }
      if ($monitor.Length -eq 0) { $monitor = 'Local Port' }
    }
    if ($portName -match '^(?i)WSD-' -or $monitor -match '(?i)WSD') { $isWsd = $true }
    if (-not $ip -and $portName -match '^IP_((?:\d{1,3}\.){3}\d{1,3})') { $ip = $Matches[1] }

    $driverInfo = @{
      name = (S $p.DriverName)
      manufacturer = ''
      version = ''
      infPath = ''
      environment = ''
    }
    if ($null -ne $drv) {
      $driverInfo.manufacturer = (S $drv.Manufacturer)
      $driverInfo.version = (S $drv.DriverVersion)
      $driverInfo.infPath = (S $drv.InfPath)
      $driverInfo.environment = (S $drv.PrinterEnvironment)
    }

    $configInfo = @{ duplexingMode = 'OneSided'; paperSize = 'Letter'; color = $true; collate = $true }
    if ($null -ne $cfg) {
      $configInfo.duplexingMode = (S ([string]$cfg.DuplexingMode))
      $configInfo.paperSize = (S ([string]$cfg.PaperSize))
      $configInfo.color = [bool]$cfg.Color
      $configInfo.collate = [bool]$cfg.Collate
    }

    $startTime = ''
    $untilTime = ''
    try { if ($p.StartTime -and [string]$p.StartTime -ne '') { $startTime = ([string]$p.StartTime) } } catch { }
    try { if ($p.UntilTime -and [string]$p.UntilTime -ne '') { $untilTime = ([string]$p.UntilTime) } } catch { }

    [void]$queues.Add(@{
      name = (S $p.Name)
      driverName = (S $p.DriverName)
      portName = $portName
      shared = [bool]$p.Shared
      shareName = (S $p.ShareName)
      published = [bool]$p.Published
      location = (S $p.Location)
      comment = (S $p.Comment)
      printProcessor = (S $p.PrintProcessor)
      dataType = (S $p.Datatype)
      priority = [int]$p.Priority
      keepPrintedJobs = [bool]$p.KeepPrintedJobs
      startTime = $startTime
      untilTime = $untilTime
      separatorFile = (S $p.SeparatorPageFile)
      permissionSddl = (S $p.PermissionSDDL)
      workOffline = $(if ($null -ne $wmi) { [bool]$wmi.WorkOffline } else { $false })
      wmiStatus = $(if ($null -ne $wmi) { [int]$wmi.PrinterStatus } else { 0 })
      jobs = $jobList.ToArray()
      driver = $driverInfo
      port = @{
        name = $portName
        monitor = $monitor
        ipAddress = $ip
        portNumber = $portNumber
        protocol = $protocol
        protocolNumber = $protocolNumber
        snmpEnabled = $snmp
        snmpCommunity = $snmpCommunity
        lprQueue = $lprQueue
        lprByteCounting = $lprByteCounting
        wsd = $isWsd
      }
      config = $configInfo
    })
  }
  $scannerCheckOk = $true
  $scannerList = New-Object System.Collections.ArrayList
  try {
    foreach ($dev in @(Get-CimInstance -ClassName Win32_PnPEntity -ErrorAction Stop)) {
      $isImage = $false
      try { if ([string]$dev.PNPClass -eq 'Image') { $isImage = $true } } catch { }
      if (-not $isImage) {
        try {
          $guid = ([string]$dev.ClassGuid).Trim().Trim('{','}').ToLowerInvariant()
          if ($guid -eq '6bdd1fc6-810f-11d0-bec7-08002be2092f') { $isImage = $true }
        } catch { }
      }
      if (-not $isImage) { continue }
      $devName = S $dev.Name
      if ($devName.Length -eq 0) { continue }
      [void]$scannerList.Add(@{ name = $devName; status = (S $dev.Status) })
    }
  } catch { $scannerCheckOk = $false }
  Write-Response $true @{ queues = $queues.ToArray(); scanners = $scannerList.ToArray(); scannerCheckOk = $scannerCheckOk } $null
} catch {
  Write-Response $false $null $_.Exception.Message
}
