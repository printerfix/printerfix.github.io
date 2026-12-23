param(
  [Parameter(Mandatory=$true)][string]$Request,
  [Parameter(Mandatory=$true)][string]$Response
)
$ErrorActionPreference = 'Stop'
function Write-Response($ok, $data, $errorText) {
  $obj = @{ ok = [bool]$ok; data = $data; error = $errorText }
  $json = $obj | ConvertTo-Json -Depth 10 -Compress
  [System.IO.File]::WriteAllText($Response, $json, (New-Object System.Text.UTF8Encoding($false)))
}
function Has($o, $n) {
  if ($null -eq $o) { return $false }
  if (-not ($o.PSObject.Properties.Name -contains $n)) { return $false }
  return ($null -ne $o.$n)
}
function ToDate($text) {
  if (-not $text) { return $null }
  try { return [DateTime]::Parse([string]$text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { }
  try { return [DateTime]::Parse([string]$text, [Globalization.CultureInfo]::CurrentCulture) } catch { }
  return $null
}
try {
  Import-Module PrintManagement -ErrorAction Stop
  $req = Get-Content -LiteralPath $Request -Raw -Encoding UTF8 | ConvertFrom-Json
  $action = ([string]$req.action).ToLowerInvariant()

  switch ($action) {
    'cancel-jobs' {
      $name = [string]$req.name
      $before = 0
      try { $before = @(Get-PrintJob -PrinterName $name -ErrorAction Stop).Count } catch { $before = 0 }
      try {
        foreach ($j in @(Get-PrintJob -PrinterName $name -ErrorAction Stop)) {
          try { Remove-PrintJob -PrinterName $name -JobId $j.Id -ErrorAction Stop | Out-Null } catch { }
        }
      } catch { }
      $remaining = 0
      try { $remaining = @(Get-PrintJob -PrinterName $name -ErrorAction Stop).Count } catch { $remaining = 0 }
      Write-Response $true @{ remaining = $remaining; cleared = [Math]::Max(0, $before - $remaining) } $null
    }

    'spooler-quarantine' {
      $quarantine = [string]$req.quarantineFolder
      if (-not $quarantine) { throw 'The quarantine folder is missing.' }
      $spoolDir = Join-Path $env:SystemRoot 'System32\spool\PRINTERS'
      $moved = 0
      $stopped = $false
      try {
        New-Item -ItemType Directory -Force -Path $quarantine | Out-Null
        Stop-Service -Name Spooler -Force -ErrorAction Stop
        $stopped = $true
        $svc = Get-Service -Name Spooler
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(45))
        if (-not (Test-Path -LiteralPath $spoolDir)) { New-Item -ItemType Directory -Force -Path $spoolDir | Out-Null }
        foreach ($file in @(Get-ChildItem -LiteralPath $spoolDir -File -Force -ErrorAction SilentlyContinue)) {
          try {
            Move-Item -LiteralPath $file.FullName -Destination (Join-Path $quarantine $file.Name) -Force -ErrorAction Stop
            $moved++
          } catch {
            throw ('A print file could not be moved to the safe folder: ' + $_.Exception.Message)
          }
        }
      } finally {
        if ($stopped) {
          try { Start-Service -Name Spooler -ErrorAction Stop } catch { }
        }
      }
      $svc2 = Get-Service -Name Spooler
      $svc2.WaitForStatus('Running', [TimeSpan]::FromSeconds(45))
      $null = @(Get-Printer -ErrorAction Stop)
      Write-Response $true @{ moved = $moved } $null
    }

    'remove-queue' {
      $name = [string]$req.name
      $existing = @(Get-Printer -Name $name -ErrorAction SilentlyContinue)
      if ($existing.Count -eq 0) {
        Write-Response $true @{ alreadyGone = $true } $null
        exit 0
      }
      Remove-Printer -Name $name -ErrorAction Stop
      $left = @(Get-Printer -Name $name -ErrorAction SilentlyContinue)
      if ($left.Count -gt 0) { throw ('The printer ' + $name + ' is still present after removal.') }
      Write-Response $true @{ alreadyGone = $false } $null
    }

    'add-queue' {
      $splat = @{ ErrorAction = 'Stop' }
      if ((Has $req 'connectionName') -and ([string]$req.connectionName).Length -gt 0) {
        $splat.ConnectionName = [string]$req.connectionName
        if ((Has $req 'name') -and ([string]$req.name).Length -gt 0) {
          $existing = @(Get-Printer -Name ([string]$req.name) -ErrorAction SilentlyContinue)
          if ($existing.Count -gt 0) { throw ('A printer named ' + [string]$req.name + ' already exists.') }
        }
        Add-Printer @splat
      } else {
        $splat.Name = [string]$req.name
        $splat.DriverName = [string]$req.driverName
        $splat.PortName = [string]$req.portName
        if ((Has $req 'comment') -and ([string]$req.comment).Length -gt 0) { $splat.Comment = [string]$req.comment }
        if ((Has $req 'location') -and ([string]$req.location).Length -gt 0) { $splat.Location = [string]$req.location }
        if ((Has $req 'printProcessor') -and ([string]$req.printProcessor).Length -gt 0) { $splat.PrintProcessor = [string]$req.printProcessor }
        if ((Has $req 'datatype') -and ([string]$req.datatype).Length -gt 0) { $splat.Datatype = [string]$req.datatype }
        if (Has $req 'priority') { $splat.Priority = [int]$req.priority }
        if (Has $req 'keepPrintedJobs') { $splat.KeepPrintedJobs = [bool]$req.keepPrintedJobs }
        $shared = $false
        if (Has $req 'shared') { $shared = [bool]$req.shared }
        $splat.Shared = $shared
        if ($shared -and (Has $req 'shareName') -and ([string]$req.shareName).Length -gt 0) { $splat.ShareName = [string]$req.shareName }
        if (Has $req 'published') { $splat.Published = [bool]$req.published }
        if ((Has $req 'permissionSddl') -and ([string]$req.permissionSddl).Length -gt 0) { $splat.PermissionSDDL = [string]$req.permissionSddl }
        if ((Has $req 'separatorFile') -and ([string]$req.separatorFile).Length -gt 0) { $splat.SeparatorPageFile = [string]$req.separatorFile }
        if ((Has $req 'startTime') -and ([string]$req.startTime).Length -gt 0) { $d = ToDate $req.startTime; if ($null -ne $d) { $splat.StartTime = $d } }
        if ((Has $req 'untilTime') -and ([string]$req.untilTime).Length -gt 0) { $d = ToDate $req.untilTime; if ($null -ne $d) { $splat.UntilTime = $d } }
        Add-Printer @splat
      }
      Write-Response $true @{ added = $true } $null
    }

    'add-ipp' {
      $name = [string]$req.name
      $url = [string]$req.ippUrl
      if (-not $name) { throw 'The printer name is missing.' }
      if (-not $url) { throw 'The printer address is missing.' }
      $existing = @(Get-Printer -Name $name -ErrorAction SilentlyContinue)
      if ($existing.Count -gt 0) { throw ('A printer named ' + $name + ' already exists.') }
      $cmd = Get-Command Add-Printer -ErrorAction Stop
      if ($cmd.Parameters.ContainsKey('IppURL')) {
        # Windows 10 21H2 and later: Windows picks the Microsoft IPP Class Driver and makes the IPP port.
        Add-Printer -Name $name -IppURL $url -ErrorAction Stop
      } else {
        # Older Windows builds: the IPP class driver with the URL as the port name.
        Add-Printer -Name $name -DriverName 'Microsoft IPP Class Driver' -PortName $url -ErrorAction Stop
      }
      $after = @(Get-Printer -Name $name -ErrorAction SilentlyContinue)
      if ($after.Count -eq 0) { throw ('The printer ' + $name + ' was not added.') }
      Write-Response $true @{ added = $true } $null
    }

    'update-queue' {
      $splat = @{ Name = [string]$req.name; ErrorAction = 'Stop' }
      if (Has $req 'shared') {
        $splat.Shared = [bool]$req.shared
        if ([bool]$req.shared -and (Has $req 'shareName') -and ([string]$req.shareName).Length -gt 0) { $splat.ShareName = [string]$req.shareName }
      }
      if (Has $req 'published') { $splat.Published = [bool]$req.published }
      if (Has $req 'comment') { $splat.Comment = [string]$req.comment }
      if (Has $req 'location') { $splat.Location = [string]$req.location }
      if ((Has $req 'printProcessor') -and ([string]$req.printProcessor).Length -gt 0) { $splat.PrintProcessor = [string]$req.printProcessor }
      if ((Has $req 'datatype') -and ([string]$req.datatype).Length -gt 0) { $splat.Datatype = [string]$req.datatype }
      if (Has $req 'priority') { $splat.Priority = [int]$req.priority }
      if (Has $req 'keepPrintedJobs') { $splat.KeepPrintedJobs = [bool]$req.keepPrintedJobs }
      if ((Has $req 'permissionSddl') -and ([string]$req.permissionSddl).Length -gt 0) { $splat.PermissionSDDL = [string]$req.permissionSddl }
      if ((Has $req 'separatorFile') -and ([string]$req.separatorFile).Length -gt 0) { $splat.SeparatorPageFile = [string]$req.separatorFile }
      if ((Has $req 'startTime') -and ([string]$req.startTime).Length -gt 0) { $d = ToDate $req.startTime; if ($null -ne $d) { $splat.StartTime = $d } }
      if ((Has $req 'untilTime') -and ([string]$req.untilTime).Length -gt 0) { $d = ToDate $req.untilTime; if ($null -ne $d) { $splat.UntilTime = $d } }
      Set-Printer @splat
      Write-Response $true @{ updated = $true } $null
    }

    'restore-config' {
      $name = [string]$req.name
      $restored = New-Object System.Collections.ArrayList
      $unsupported = New-Object System.Collections.ArrayList
      if (Has $req 'duplexingMode') {
        try {
          Set-PrintConfiguration -PrinterName $name -DuplexingMode ([string]$req.duplexingMode) -ErrorAction Stop
          [void]$restored.Add('Duplex')
        } catch { [void]$unsupported.Add('Duplex') }
      }
      if (Has $req 'paperSize') {
        try {
          Set-PrintConfiguration -PrinterName $name -PaperSize ([string]$req.paperSize) -ErrorAction Stop
          [void]$restored.Add('Paper size')
        } catch { [void]$unsupported.Add('Paper size') }
      }
      if (Has $req 'color') {
        try {
          Set-PrintConfiguration -PrinterName $name -Color ([bool]$req.color) -ErrorAction Stop
          [void]$restored.Add('Color')
        } catch { [void]$unsupported.Add('Color') }
      }
      if (Has $req 'collate') {
        try {
          Set-PrintConfiguration -PrinterName $name -Collate ([bool]$req.collate) -ErrorAction Stop
          [void]$restored.Add('Collate')
        } catch { [void]$unsupported.Add('Collate') }
      }
      Write-Response $true @{ restored = $restored.ToArray(); unsupported = $unsupported.ToArray() } $null
    }

    'add-port' {
      $portName = [string]$req.name
      $existing = @(Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue)
      if ($existing.Count -gt 0) { throw ('Another port already uses this name: ' + $portName) }
      $splat = @{
        Name = $portName
        PrinterHostAddress = [string]$req.ipAddress
        PortNumber = [int]$req.portNumber
        SNMP = [bool]$req.snmpEnabled
        ErrorAction = 'Stop'
      }
      if ((Has $req 'snmpCommunity') -and ([string]$req.snmpCommunity).Length -gt 0) { $splat.SNMPCommunity = [string]$req.snmpCommunity }
      if (([int]$req.protocolNumber) -eq 2 -or ((Has $req 'lprQueue') -and ([string]$req.lprQueue).Length -gt 0)) {
        $splat.LprHostAddress = [string]$req.ipAddress
        $splat.LprQueueName = [string]$req.lprQueue
        $splat.LprByteCounting = [bool]$req.lprByteCounting
      }
      Add-PrinterPort @splat
      $check = @(Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue)
      if ($check.Count -eq 0) { throw ('The port ' + $portName + ' was not created.') }
      Write-Response $true @{ added = $true } $null
    }

    'remove-port' {
      $portName = [string]$req.name
      $existing = @(Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue)
      if ($existing.Count -gt 0) {
        Remove-PrinterPort -Name $portName -ErrorAction Stop
      }
      $left = @(Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue)
      if ($left.Count -gt 0) { throw ('The port ' + $portName + ' is still present.') }
      Write-Response $true @{ removed = $true } $null
    }

    'add-connection' {
      Add-Printer -ConnectionName ([string]$req.sharePath) -ErrorAction Stop
      Write-Response $true @{ added = $true } $null
    }

    'queue-exists' {
      $existing = @(Get-Printer -Name ([string]$req.name) -ErrorAction SilentlyContinue)
      Write-Response $true @{ exists = ($existing.Count -gt 0) } $null
    }

    'port-exists' {
      $existing = @(Get-PrinterPort -Name ([string]$req.name) -ErrorAction SilentlyContinue)
      Write-Response $true @{ exists = ($existing.Count -gt 0) } $null
    }

    'port-info' {
      $portName = [string]$req.name
      $port = @(Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue) | Select-Object -First 1
      $tcp = @(Get-CimInstance -ClassName Win32_TCPIPPrinterPort -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $portName }) | Select-Object -First 1
      Write-Response $true @{ exists = ($null -ne $port); ipAddress = $(if ($null -ne $tcp) { [string]$tcp.PrinterHostAddress } else { '' }); portNumber = $(if ($null -ne $tcp -and $null -ne $tcp.PortNumber) { [int]$tcp.PortNumber } else { 0 }); protocolNumber = $(if ($null -ne $tcp -and $null -ne $tcp.Protocol) { [int]$tcp.Protocol } else { 0 }); lprQueue = $(if ($null -ne $tcp) { [string]$tcp.Queue } else { '' }) } $null
    }

    'queues-using-port' {
      $portName = [string]$req.name
      $names = @(Get-Printer -ErrorAction Stop | Where-Object { $_.PortName -eq $portName } | ForEach-Object { [string]$_.Name })
      Write-Response $true @{ names = $names } $null
    }

    'queues-using-driver' {
      $driverName = [string]$req.driverName
      $names = @(Get-Printer -ErrorAction Stop | Where-Object { $_.DriverName -eq $driverName } | ForEach-Object { [string]$_.Name })
      Write-Response $true @{ names = $names } $null
    }

    'driver-exists' {
      $model = [string]$req.modelName
      $existing = @(Get-PrinterDriver -Name $model -ErrorAction SilentlyContinue)
      Write-Response $true @{ exists = ($existing.Count -gt 0) } $null
    }

    'register-driver' {
      $model = [string]$req.modelName
      $existing = @(Get-PrinterDriver -Name $model -ErrorAction SilentlyContinue)
      if ($existing.Count -gt 0) {
        Write-Response $true @{ registered = $true; alreadyPresent = $true } $null
        exit 0
      }
      Add-PrinterDriver -Name $model -ErrorAction Stop
      $after = @(Get-PrinterDriver -Name $model -ErrorAction SilentlyContinue)
      if ($after.Count -eq 0) { throw ('The driver ' + $model + ' was not registered.') }
      Write-Response $true @{ registered = $true; alreadyPresent = $false } $null
    }

    'print-test' {
      $name = [string]$req.name
      $wmi = @(Get-CimInstance -ClassName Win32_Printer -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $name }) | Select-Object -First 1
      $sent = $false
      if ($null -ne $wmi) {
        try {
          $res = Invoke-CimMethod -InputObject $wmi -MethodName PrintTestPage -ErrorAction Stop
          if ($null -ne $res -and [int]$res.ReturnValue -eq 0) { $sent = $true }
        } catch { }
      }
      if (-not $sent) {
        & rundll32.exe printui.dll,PrintUIEntry /k /n $name | Out-Null
        if ($LASTEXITCODE -eq 0) { $sent = $true }
      }
      if (-not $sent) { throw 'Windows did not accept the test page.' }
      Write-Response $true @{ sent = $true } $null
    }

    default { throw ('Unknown print operation: ' + $action) }
  }
} catch {
  Write-Response $false $null $_.Exception.Message
}
