# PrinterTool: Implementation Plan

**Status:** build-ready plan, no application code yet  
**Date:** 2026-12-21  
**Product:** a Windows desktop app that removes and reinstalls one printer, using the latest known manufacturer driver and the same network address.  
**Primary interface:** one clean WPF window with a guided flow. This is not a CLI tool.

---

## 1. Product decisions

| Topic | Decision |
|---|---|
| User interface | WPF desktop app on .NET 8 (`net8.0-windows`), 64-bit, light theme, Segoe UI. |
| User actions | Select a printer, click **Fix printer**, review a plain summary, confirm, watch progress, finish. |
| Command line | For developers and tests only. The shipped `.exe` always opens the GUI. No console window appears. |
| Technical details | Hidden by default. The user sees status in plain words. Logs and raw command output sit behind **Details**. |
| Stack | C# 14 / .NET 8 WPF. No third-party runtime UI library. |
| Windows access | Embedded PowerShell 5.1 scripts call inbox PrintManagement cmdlets. `pnputil` handles the driver store. WMI and registry are read-only helpers. |
| Packaging | One self-contained `PrinterTool.exe` for `win-x64`, plus a signed per-machine installer. |
| Admin | The app starts elevated through its manifest. If elevation fails, it shows a clear message and exits. |
| Target systems | Windows 10 22H2 x64, Windows 11 x64, Windows Server 2019/2022 x64. Windows 7/8 are not supported. |
| Driver sourcing | Signed, updatable JSON catalog. No runtime scraping of vendor web pages. |
| Build environment | This workstation has .NET SDK 9.0.313 and the .NET 8 Windows Desktop targeting pack 8.0.26. Build with the installed SDK and target `net8.0-windows`. Do not pin SDK 8 in `global.json`. |

### What “simple” means here

- One job: fix one selected printer.
- One main button: **Fix printer**.
- No settings page, account, dashboard, wizard library, theme switch, or terminal pane.
- No technical choice is shown unless the app cannot safely continue without it.
- Secondary actions are available, but not competing for attention:
  - **More options** menu: Remove only, Reinstall from saved settings, Roll back.
  - **Details** expander: port, driver, jobs, saved snapshots, and log.
- Every error says three things in plain words:
  1. What happened.
  2. Whether the printer is still usable.
  3. The next action button.

### Honest limits in v1

- “Latest driver” means the latest driver in the signed app catalog. Vendor sites have no stable public API, so the catalog is refreshed and signed by a maintainer. The app never promises a version that the catalog does not contain.
- Per-user print preferences and the per-user default-printer choice are not captured or restored. The app may run under a different admin account, so changing a signed-in user’s preferences would be unsafe.
- The app restores standard printer settings: duplex, paper size, color, and collate. Driver-specific extras are shown but not forced onto a new driver.
- A Windows Update driver search is not automated. The fallback flow opens Windows Update or accepts a driver folder chosen by the user.
- A WSD port is not deleted in v1. Windows creates WSD ports through discovery, and they cannot be recreated reliably by script. The queue is removed and re-added on a fixed IP port; rollback can reuse the old WSD port.
- Driver packages are never copied from `C:\Windows\System32\DriverStore` by hand. The app exports them with `pnputil` before removal.
- A test page proves that Windows accepted the job. It does not prove that paper came out. The final screen asks the user to confirm the paper output.
- PrinterTool handles print drivers only. Scanner drivers and scanner software for multifunction printers are separate vendor installers and are not in the catalog. The app finds multifunction models, checks for an installed scanner, keeps scanner devices as they are, and tells the user to install the vendor full software package when no scanner is found. It never installs or removes scanner drivers or software. Multifunction detection and scanner matching use model-name patterns and family-name rules, not a vendor device database. A model with an unusual name can be missed, and families not on the small print-only exclusion list can show a scanner warning even when they cannot scan.
- The Tools page (v1.1.0) is separate from the reinstall flow. Wake on LAN sends a standard 102-byte magic packet (six `0xFF` bytes and sixteen copies of the MAC address) to UDP ports 9 and 7 through the chosen IPv4 send address, by default the local broadcast address `255.255.255.255`. It works only on the same local network segment, and Wake on LAN must be enabled in the device settings. The MAC address lookup reads the local Windows ARP table after a short ping; a device on another subnet or not yet in the ARP cache does not resolve, and the user can type the MAC address from the label instead. The network scanner checks up to 1024 IPv4 addresses with ICMP ping and TCP ports 9100, 515, 631, 80, and 443, then resolves host names. A device that blocks ICMP and has none of these ports open is not listed. The scan list matches addresses to installed IPv4 printer queues on this PC. The PDF report is plain text in the built-in Helvetica fonts, with no third-party library, and is not a tagged or accessible PDF. Real printers were not woken and real subnets were not scanned on the build workstation; see `docs/test-matrix.md` section F.
- The Add printer tab (v1.2.0) finds printers with the same scan as the Tools page. A printer that blocks ICMP and opens none of the scan ports is not found. Name and model come from one IPP/1.1 Get-Printer-Attributes request over HTTP on port 631, tried on `/ipp/print`, `/ipp/printer`, and `/` only for hosts with port 631 open. There is no mDNS, SNMP, or WSD model detection. Printers that do not answer IPP are listed with the address and host name from the scan. Adding a printer uses a raw TCP/IP port 9100 (port name `IP_<address>`, or `IP_<address>-2` to `-20` when taken) with a catalog driver or a driver folder, or the Windows IPP driver (Microsoft IPP Class Driver) with `Add-Printer -IppURL` and a fallback to an existing IPP port. The IPP driver has fewer printer features than a vendor driver. A queue with the same name gets a suffix such as `Name (2)`. Adding a printer does not save a snapshot and has no rollback; to change the driver later, fix or reinstall the printer from the Printers tab. A printer that needs administrator rights or a reboot is reported on the Needs help page. Real printers were not added on the build workstation; see `docs/test-matrix.md` section G.

---

## 2. The window and the guided flow

### 2.1 Main window

The window is about 1100 × 720 by default, with a minimum of 900 × 620. It uses one column on narrow windows and two columns on wide windows.

```
┌──────────────────────────────────────────────────────────────┐
│  PrinterTool                                      [Refresh]  │
│  Fix one printer without changing its network address.       │
├──────────────────────────────────────────────────────────────┤
│  Printers                                                    │
│  ┌────────────────────────────────────────────────────────┐  │
│  │ ● Office Canon iR-ADV          Needs attention   >     │  │
│  │   Network · 192.168.1.40 · Canon Generic Plus PCL6     │  │
│  ├────────────────────────────────────────────────────────┤  │
│  │ ● Front HP LaserJet            Ready             >     │  │
│  │   Network · 192.168.1.41 · HP Universal Printing PCL 6 │  │
│  ├────────────────────────────────────────────────────────┤  │
│  │ ● Back Kyocera TASKalfa        Driver is old     >     │  │
│  │   USB · KX Driver                                      │  │
│  └────────────────────────────────────────────────────────┘  │
│                                                              │
│  Selected: Office Canon iR-ADV                               │
│  Windows finds this printer at 192.168.1.40.                 │
│  It uses an old Canon driver. Windows cannot update it in    │
│  place, so PrinterTool can install it again for you.         │
│                                                              │
│  [ Fix printer ]      More options ▾        Details ▾        │
└──────────────────────────────────────────────────────────────┘
```

**Printer list**

Each row has only what a help-desk worker needs:

- Plain status dot and label: **Ready**, **Needs attention**, **Offline**, or **Jobs stuck**.
- Printer name.
- Connection in plain words: **Network**, **USB**, **Shared from another PC**, or **Shared from this PC**.
- Address when there is one.
- Short driver name.
- Optional short reason, such as “Uses Windows network discovery,” “Uses a generic driver,” or “Driver is from 2014.”

The list is sorted by problem first, then by name. There is no multi-select and no batch action. A search box appears only when there are more than 12 printers.

**Selection panel**

- One or two sentences explain the printer state in plain words.
- **Fix printer** is the only primary button. It opens the confirmation page.
- **More options** contains:
  - Remove only
  - Reinstall from saved settings (shown when a snapshot exists and the queue is gone)
  - Roll back to saved settings
- **Details** opens a side panel, closed by default:
  - Port name, address, protocol, port number, SNMP on/off
  - Driver name, version, driver date, driver file path
  - Queue name, share name, location, comment, default settings
  - Current job count and job list
  - Saved operations with date, result, and **View log**

**Tone**

- Use “printer,” “driver,” “network address,” and “saved settings.”
- Use “queue” only inside Details.
- Do not show `oem12.inf`, `pnputil`, SDDL, registry paths, or exit codes outside Details.
- Do not use red for warnings. Red means the action will stop or the printer is broken. Amber means a recommendation. Green means ready.

### 2.2 Guided screens

The app uses one window and swaps the body for four steps. It does not open extra wizard windows.

#### Step 1: Check

The user sees a short summary before anything changes:

```
Office Canon iR-ADV

What will happen
  1. Save this printer's settings and current driver.
  2. Remove the printer from this PC.
  3. Install Canon Generic Plus PCL6, version 3.50.
  4. Add the printer again at 192.168.1.40.
  5. Put back the paper, duplex, and color settings.

Good to know
  • The printer is reachable at 192.168.1.40.
  • The old driver is not used by another printer.
  • Printing on this PC stops for about 1–3 minutes.

Saved settings: PrinterTool\snapshots\...
New driver: Canon, from the saved driver list (updated 2026-12-14)

[ Cancel ]                                      [ Start ]
```

- **Start** is disabled until the snapshot and driver checks pass.
- If the driver needs a download, the app downloads and verifies it now, before removal. The button shows **Download and start** and a small progress line.
- If the connection is a Windows discovery port (WSD), the summary explains the change:
  - “This printer uses Windows network discovery, which often stops working. PrinterTool will add it back with the fixed address 192.168.1.40.”
- If no usable IP is known for a WSD printer, Start is disabled. The app asks for the address, with one input and a **Check address** button.
- If the printer is offline, the summary says so. Same-address install is blocked by default. A deliberate **Continue with this address** checkbox is available for a known-offline printer.
- If the queue name is already in use, the app explains that the new printer will be named `Office Canon iR-ADV-new`.

#### Step 2: Progress

```
Fixing Office Canon iR-ADV

  ✓ Saved printer settings
  ✓ Downloaded and checked the Canon driver
  ✓ Removed old print jobs
  ● Removing the printer...
  ○ Installing the new driver
  ○ Adding the printer at 192.168.1.40
  ○ Putting back your settings
  ○ Checking the result

  This can take 1–3 minutes. Keep the printer turned on.

  [ Details ]                                      [ Cancel ]
```

- Steps use plain labels. Details shows the technical step, API or command, duration, and raw output.
- Cancel is enabled only between safe steps. The label changes to **Stopping after this step...** when clicked. It never interrupts spooler deletion or driver installation halfway through.
- The app prevents sleep during an operation. It does not hide the window or show a console.
- If Windows needs a reboot, the app says so and offers **Restart later**. It does not reboot on its own.

#### Step 3: Done

```
Office Canon iR-ADV is ready to use

  ✓ Printer added at 192.168.1.40
  ✓ Duplex, paper size, and color settings restored
  ✓ Driver: Canon Generic Plus PCL6, version 3.50

  Print a test page to check the printer.

  [ Print test page ]          [ Done ]
  [ Roll back if something is wrong ]
```

- If the user prints a test page, show three choices: **Paper came out**, **Nothing came out**, **It printed wrong**.
  - “Paper came out” closes the flow.
  - The other two show a plain next step: check power/paper/network, view Details, or roll back. They do not silently repeat destructive work.
- No snapshot is deleted automatically. This keeps rollback available.

#### Step 4: Needs help

The app shows an error page, not a raw message box:

```
PrinterTool could not finish

  What happened: The new driver could not be installed.
  Your printer: The printer queue is not available right now.
  Saved settings: Safe in PrinterTool snapshots.

  [ Roll back now ]       [ Try again ]
  [ View details ]        [ Close ]
```

- **Try again** resumes from the failed step when safe. It does not repeat completed destructive steps.
- **Roll back now** restores the saved queue, driver package, port, and settings.
- If rollback also fails, the app keeps the snapshot and offers **Save support file**. That file is a zip of logs and snapshot metadata, with no SNMP community strings.

### 2.3 Driver help, only when needed

When the catalog has no safe driver for the selected printer, Step 1 shows a small inline choice instead of failing:

```
We do not have a recent driver for this printer.

  [ Use the saved driver ]     Ready now
  [ Open Windows Update ]      Opens Windows Update
  [ Choose driver folder... ]  Pick a folder with a driver file
  [ Remove only ]              No reinstall
```

- **Choose driver folder** opens a normal folder picker, then scans for printer INF files. If it finds more than one, it lists the file names and lets the user pick. The chosen package must still pass signature checks.
- The app warns before it uses the saved old driver or a manual driver.
- No button removes a printer before a valid reinstall source exists, unless the user explicitly chose **Remove only**.

### 2.4 Small behaviors that make it feel finished

- Window title includes the app name and selected printer.
- Remember window size and position. Do not remember a selected printer across launches.
- `F5` refreshes. `Esc` closes Details or cancels the confirmation page.
- All buttons are keyboard reachable. Focus moves to the main action after each page change.
- Status text is announced to screen readers through UI Automation.
- Long printer names truncate with an ellipsis; the full name appears in Details.
- The UI stays responsive during every operation. No unhandled exception dialog; all failures go to the error page and log.
- Empty state: “No printers found. Check that the printer is installed in Windows, then select Refresh.”
- Offline state: a small banner says “No internet. You can still reinstall using a saved driver.” The fix flow remains usable. On the Add printer page the banner says that local printers can still be found and that driver downloads need internet.

### 2.5 Add printer tab (v1.2.0)

The header is a tab strip: **Printers**, **Add printer**, and **Tools**. **Refresh** sits next to the tabs on Printers and Add printer. A guided flow (Check, Progress, Done, Needs help) hides the tabs until it ends.

**Add printer page**

- The page starts a scan of the suggested local range, such as `192.168.1.1-254`, when it first opens. **Find printers** scans again; **Stop** stops a scan and keeps the results found so far.
- Results show **New printers** first, then **Already on this PC**. A printer counts as already installed when a network queue on this PC uses its address (an IP port, or an IPP port name with the address in it).
- Name and model come from IPP when the printer answers on port 631. Other printers use the host name from the scan.
- The selected printer card shows the address, model, and the driver choice for the next step: a catalog match, the Windows IPP driver, or none (choose a driver folder on the Check page). **Add printer** opens the Check page.

**Install flow**

- Check page driver choices: the catalog driver (downloaded and checked before the printer is added), **Windows IPP driver (Microsoft IPP Class Driver)** with the printer's IPP address, or **Choose driver folder...** for a signed driver folder.
- Steps: catalog or folder driver → `driver`, `install`, `add`, `verify`; IPP driver → `install` (built in), `add` (`Add-Printer -IppURL`, or an IPP port plus `Add-Printer -DriverName` when the URL form is not supported), `verify`.
- No snapshot is saved and nothing is removed. The Done page shows the printer, the driver, and “No other printer on this PC was changed”. Needs help has **Try again**, **View details**, and **Close**; Close returns to the Add printer tab.
- After the printer is added, the list on the Add printer page moves it to **Already on this PC**.

---

## 3. Architecture

```
PrinterTool.App (WPF, elevated)
  MainWindow + pages: PrinterList, CheckPage, ProgressPage, ResultPage
  MainViewModel, commands, plain-language text builder
        │
PrinterTool.Core (no UI, testable)
  InventoryService        list queues, ports, drivers, problems
  SnapshotService         capture, verify, list, export driver
  FixPlanService          choose steps and create a plan
  FixService              run plan, journal, cancel between steps
  RollbackService         restore latest snapshot
  DriverCatalogService    load, verify, match, update
  DriverFetchService      download, checksum, extract, validate
  VerificationService     compare result, optional test page
        │
Adapters
  PrintManagementAdapter  runs embedded PowerShell scripts, JSON in/out
  PnputilAdapter          runs pnputil, parses output and exit code
  NetworkProbe            TCP connect, optional SNMP GET
  RegistryReader          read-only WSD address hints
  FileSystem              safe paths, ACLs, atomic writes
  ArchiveExtractor        zip built in; pinned 7za.exe for vendor self-extractors
```

### Project layout

```
PrinterTool.sln
src/
  PrinterTool.App/            WPF views, view models, plain-language text
  PrinterTool.Core/           services, models, interfaces, embedded scripts
tests/
  PrinterTool.Core.Tests/     xUnit tests; fakes for all adapters
catalog/
  drivers.json                shipped catalog
  drivers.json.sig            detached ECDSA P-256 signature
third_party/
  7zip/7za.exe                pinned, hash checked
  7zip/License.txt
eng/
  build.ps1
  test.ps1
  publish.ps1
docs/
  test-matrix.md
```

### PrintManagement adapter

The editor window is C#. Spooler operations use Windows PowerShell 5.1, which is present on every supported Windows version.

- Scripts are embedded resources. They are extracted to a per-run folder under `%ProgramFiles%\PrinterTool` or a protected temp folder, not to a user-writable folder.
- C# writes a request JSON file and starts `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File script.ps1 -Request request.json -Response response.json`.
- The script reads typed values from JSON. User text is never pasted into a command string.
- The response contains `ok`, typed data, and plain error details. stdout and stderr go to the log.
- Hidden window, no console. Startup checks for a blocked PowerShell policy and shows “Windows policy blocks PrinterTool. Ask your administrator.”
- The adapter is an interface. Tests use a stateful fake; integration tests use a disposable Windows VM.

Use these cmdlets, verified as present on Windows 10/11:

| Task | Command |
|---|---|
| List queues | `Get-Printer -Full` |
| Read queue settings | `Get-PrintConfiguration`; `Get-PrinterProperty` for read-only extras |
| List jobs | `Get-PrintJob` |
| List drivers | `Get-PrinterDriver`; parse INF `DriverVer` for the real driver date |
| List ports | `Get-PrinterPort`; `Win32_TCPIPPrinterPort` for IP, protocol, LPR queue, SNMP |
| Cancel job | `Remove-PrintJob` |
| Remove queue | `Remove-Printer -Name` |
| Stage driver | `pnputil /add-driver <inf>` |
| Register printer driver | `Add-PrinterDriver -Name <exact model from INF>` |
| Add queue | `Add-Printer -Name -DriverName -PortName -Comment -Location -Shared -ShareName -Published -PermissionSDDL` |
| Update queue | `Set-Printer` for share, location, priority, processor, ACL, and related fields |
| Restore defaults | `Set-PrintConfiguration -DuplexingMode -PaperSize -Color -Collate` |
| Add TCP/IP port | `Add-PrinterPort -Name -PrinterHostAddress -PortNumber -SNMP -SNMPCommunity` plus LPR arguments when originally LPR |
| Reconnect shared printer | `Add-Printer -ConnectionName \\server\share` |
| Test page | `Win32_Printer.PrintTestPage` or `rundll32 printui.dll,PrintUIEntry /k /n "<name>"` |

`Add-PrinterPort` uses `-SNMP`, not `-SNMPEnabled`. Raw ports omit the LPR arguments. LPR ports pass the saved LPR host, queue name, and byte-counting flag.

### Why not only `pnputil /add-driver ... /install`

`/install` applies a driver to matching Plug and Play devices. A print queue is not handled by that step. The reliable sequence is:

1. `pnputil /add-driver "<inf>"` stages the package in the driver store.
2. `Add-PrinterDriver -Name "<model>"` registers the print driver.
3. `Add-Printer` creates the queue with that driver and the port.

`printui.dll /ia` is a fallback only after a packaged Canon driver fails the normal path in the Phase 0 spike.

---

## 4. Safe operation sequence

### 4.1 Fix plan

The fix flow acquires and checks everything it can **before** removal:

1. Load and verify the printer snapshot.
2. Resolve the network address and options; block if unsafe.
3. Select a driver source: catalog package, saved snapshot package, or manual INF.
4. Download and extract the catalog package. Verify its checksum and signature. Parse the INF and confirm the exact driver model. No printer has changed yet.
5. Cancel jobs. If a job will not cancel, ask before using the spooler recovery step.
6. If the queue uses a shared IP port, remove only this queue. Otherwise remove the queue and then its TCP/IP port if no other queue uses it.
7. Delete the old driver package only when it is not an inbox driver and no other queue uses it. Use `pnputil /delete-driver <oemNN.inf> /uninstall`. Do not use `/force` in the normal flow.
8. Stage and register the new driver.
9. Recreate or reuse the port, then create the queue.
10. Restore metadata and standard settings.
11. Verify, then offer a test page.

If steps 1–4 fail, the plan stops with the printer untouched.

### 4.2 Inventory rules

For each queue, collect:

- Name, type, port name, driver name, share state, share name, location, comment, print processor, data type, priority, keep-printed-jobs, start/until time, separator file, and permission SDDL.
- Configuration: duplex, paper size, color, collate.
- Job count and jobs: ID, document, status, submitted time.
- Driver: name, manufacturer, raw version, environment, INF path, published `oemNN.inf` when present, INF `DriverVer` date, and whether it is an inbox driver.
- Port: TCP/IP address, port number, raw/LPR, LPR queue, SNMP settings; WSD name; USB or local name; shared-connection path.

Connection types:

- **Network**: TCP/IP or WSD port.
- **USB**: USB port. Reinstall reuses the existing port; it never creates a port.
- **Shared from this PC**: a local queue with `Shared = true`.
- **Shared from another PC**: queue whose port or connection refers to `\\server\share`. Driver fetch does not apply; reinstall reconnects to the same share.
- **Local**: other ports. Reinstall reuses the existing port.

Plain problem flags:

| Flag | Rule |
|---|---|
| Uses Windows network discovery | Port monitor is WSD or port name begins with `WSD-`. |
| Uses a generic driver | Driver is a known Microsoft class or generic driver, or name matches the catalog’s generic patterns. |
| Driver is old | INF `DriverVer` date is before 2018-01-01. If no date can be read, do not flag. |
| Jobs are stuck | A job is older than 10 minutes or is in an error/offline state. |
| Printer is offline | WMI reports offline/work-offline, or the IP probe fails. Do not treat a failed probe alone as proof for USB printers. |

Model detection uses evidence in this order: existing driver name, SNMP device description, then WSD/PNP metadata. Every result stores the model, brand, and evidence. If confidence is low, the GUI says “We could not identify this model” and shows the driver choices.

### 4.3 Snapshot

Store snapshots under:

```
%ProgramData%\PrinterTool\snapshots\<safe-name>-<short-hash>\<yyyyMMdd-HHmmssZ>\
  snapshot.json
  journal.json
  driver\                  exported old driver package, when possible
  logs\
```

- The folder inherits an ACL for SYSTEM and Administrators only.
- Write `snapshot.json` to a temp file, read it back, then rename it into place.
- Map the queue’s driver INF to its published `oemNN.inf` using `pnputil /enum-drivers`.
- Export the old package with `pnputil /export-driver <oemNN.inf> <folder>`.
- Inbox drivers are recorded but not exported. They cannot be removed and are supplied by Windows.
- If export fails, still allow removal only after the user sees “The old driver cannot be saved. Rollback may need Windows Update or a driver folder.” The dialog defaults to Cancel.
- Snapshot content:
  - Schema version, time, machine, OS build, tool version.
  - All queue fields and configuration above.
  - Port fields needed to recreate it.
  - Driver metadata, INF date, published name, exported folder, and original driver model.
  - Jobs count only; job contents are never copied.
  - Resolved IP for WSD with its evidence source, or null.
- Keep every snapshot. A later cleanup feature needs a separate design; v1 never deletes the only rollback point.

### 4.4 Removal rules

| Step | Action | Guard / failure |
|---|---|---|
| 1 | Cancel each job for this queue. | If a job remains, explain it and offer **Stop all printing briefly to clear it**. Only then stop the Print Spooler, move spool files to `quarantine\<snapshotId>\spool\`, and start the Spooler. Never delete spool files. Do not continue if the Spooler will not restart. |
| 2 | Delete the queue. | Use the exact saved name. For a shared connection, remove only the local connection. Verify with `Get-Printer`. |
| 3 | Decide the driver package. | Keep it if another queue uses the same driver name, if it is an inbox driver, or if the user chose **Keep driver**. |
| 4 | Delete the unused package. | `pnputil /delete-driver <oemNN.inf> /uninstall`. `/force` is never automatic. If deletion fails, log it and continue only when the package is not needed by the new install. |
| 5 | Decide the port. | Keep it if another queue uses it, or if it is USB, local, WSD, or a shared connection. For an unused TCP/IP port, remove it with `Remove-PrinterPort`. |
| 6 | Restart the Spooler. | Only if it was stopped, the queue was busy, or the spooler is unhealthy. Wait until it is running and print management responds. |
| 7 | Confirm. | Queue is gone. Kept port and driver are recorded with a plain reason. |

The spooler recovery step affects every printer on the PC. Its dialog says so before it runs. A single-queue cancel is always tried first.

### 4.5 Reinstall rules

1. **Choose queue name.** Use the original name. If it exists, add `-new`, then `-new-2` if needed, and show that name on the confirmation page.
2. **Install driver.** Stage with `pnputil /add-driver "<inf>"`, register with `Add-PrinterDriver -Name "<exact model>"`, then confirm the driver appears in `Get-PrinterDriver`. For a saved or already-present package, reuse it when the exact model is already registered. For a shared connection or inbox-driver reinstall, skip this step.
3. **Ensure port.**
   - If the original port name exists and matches the saved config, reuse it.
   - If it is absent, recreate it with the saved name and fields: `IP_192.168.1.40` (original name), same IP, same raw/LPR protocol, same port number, LPR queue if any, and same SNMP settings.
   - If a different port already owns that name, stop and show the conflict. Never overwrite it.
   - USB, local, and shared connections reuse the old port or connection. WSD uses the confirmed TCP/IP port instead.
4. **Create queue.** `Add-Printer` with the final name, registered driver name, and port. For a shared connection, use `Add-Printer -ConnectionName`.
5. **Restore queue fields.** Share state, share name, published state, comment, location, print processor, data type, priority, keep-printed-jobs, start/until time, separator page, and permission SDDL. If the share name is now used by another share, restore the rest and warn.
6. **Restore defaults.** Set duplex, paper size, color, and collate with `Set-PrintConfiguration`. Save each field separately. If a new driver does not support a value, keep the driver default and list that field as “not supported by the new driver.” Do not apply the old raw PrintTicket XML.
7. **Verify.** Re-read the queue, driver, port, and configuration. Compare saved and actual values. Probe the IP with TCP on the saved port number. A test page is a separate optional action, not the success test.
8. **Finish.** Write the result to the journal and snapshot history, then show the Done page.

### 4.6 Rollback rules

- Rollback uses the latest snapshot for the selected printer.
- If the queue already exists, block the normal path. A deliberate **Replace current printer** option is required.
- Driver source order: still-installed matching driver, exported snapshot driver, then manual driver folder. Windows Update is an offer, not an automatic source.
- Restore the original queue, settings, share fields, and ACL, and recreate a missing TCP/IP port with the original values.
- For WSD, reuse the WSD port that was kept during removal. If it no longer exists, stop and explain that Windows discovery must recreate it. Rollback cannot recreate a WSD port by itself.
- USB rollback requires the printer to still be attached to the existing USB port.
- After rollback, verify the same way as a reinstall and show “Old printer settings restored.” Rollback does not remove the new driver package; it stays installed and unused.

### 4.7 Journal and resume

- Write each step before it starts, then write its result. Include step ID, status, start/end time, the operation, redacted result, and the undo information.
- Steps must be idempotent: “remove queue” succeeds if the queue is already gone; “ensure port” reuses a matching port.
- On startup, an unfinished journal shows a banner: “The last repair did not finish. View details or roll back.” The app never resumes destructive work without a click.
- Never store SNMP community strings in the UI log or support zip. They stay only in the protected snapshot.
- Rotate logs daily at `%ProgramData%\PrinterTool\logs\printertool-YYYYMMDD.log`. Keep 14 days and clean old logs on startup.

---

## 5. Driver catalog and download

### 5.1 Catalog format

`catalog/drivers.json` is shipped with the app and can be updated from one configured HTTPS URL. The app verifies a detached ECDSA P-256 signature (`drivers.json.sig`) with a public key embedded in the app. A changed catalog is accepted only after signature, schema, and hash checks pass.

```jsonc
{
  "schemaVersion": 1,
  "catalogVersion": "2026.12.1",
  "generatedAt": "2026-12-21T00:00:00Z",
  "entries": [
    {
      "id": "hp-upd-pcl6-win10-x64",
      "brand": "HP",
      "windows": ["10", "server2019", "server2022"],
      "arch": "x64",
      "rank": 100,
      "match": {
        "driverNameRegex": "(?i)HP Universal Printing|HP LaserJet|HP OfficeJet",
        "modelRegex": "(?i)LaserJet|OfficeJet|PageWide"
      },
      "driver": {
        "displayName": "HP Universal Print Driver PCL 6",
        "version": "8.2.0.26778",
        "url": "https://ftp.hp.com/pub/softlib/software13/printers/UPD/upd-pcl6-win10-x64-8.2.0.26778.zip",
        "sha256": "FILLED_BY_PHASE_0",
        "sizeBytes": 21279116,
        "archive": "zip",
        "infName": "hpcu###.inf",
        "model": { "literal": "HP Universal Printing PCL 6" }
      }
    }
  ]
}
```

Rules:

- `model` is either a literal driver name from the INF model list, or `{ "template": "${deviceModel} KX" }` for Kyocera. The build step fills literals from the parsed INF; no one guesses them.
- Matching is by Windows build family, architecture, brand, model evidence, and driver pattern. Higher `rank` wins. An entry with a model that cannot be resolved is skipped, not guessed.
- Every catalog URL must use HTTPS and a vendor-owned host on the allowlist. Redirects to other hosts are rejected.
- Catalog refresh is a maintainer task, not runtime scraping. A script checks each URL, downloads to a staging area, computes SHA-256, extracts, parses the INF, records signer and driver model, and proposes a catalog diff. A human reviews and signs the result.
- The app has an **Update driver list** button under Details. It fetches the catalog only when clicked. Download failures keep the current list and show a small non-blocking message.

### 5.2 Brand choices

| Brand | v1 source | Selection rule |
|---|---|---|
| HP | HP UPD PCL 6 ZIP for the correct Windows family and x64. | Use UPD for LaserJet, OfficeJet, and PageWide patterns when listed as supported. A model-specific package is used only when a reviewed catalog entry names that exact model. Otherwise offer a manual INF folder. |
| Canon | Canon Generic Plus PCL6 or UFRII self-extracting package. | Keep the saved driver’s page language: UFRII stays UFRII; PCL6/PS/unknown defaults to PCL6. Both packages are catalog entries. Model-specific Canon packages are added only after they pass the same validation. |
| Kyocera | KX universal print driver ZIP. | Match the device model against the models listed in `OEMSETUP.INF`. If zero or several models match, or the model is on Kyocera’s KX unsupported list, do not auto-install; offer a manual INF folder or the saved driver. |
| Brother | Brother Universal Printer Driver for PCL (EXE self-extractor) for the monochrome PCL models on Brother’s supported list. | Match only the listed monochrome families. Inkjet and color-laser models do not auto-install; they get the manual INF folder or the saved driver. |
| Other / unknown | Manual driver folder or saved driver. | Show a clear warning that no recent driver is listed. Never silently switch to a class driver. |

Seed URLs checked reachable on 2026-12-21 (HP, Kyocera) and 2026-12-22 (Brother):

- HP UPD PCL 6, Windows 11 x64, 8.2.0.26819: `https://ftp.hp.com/pub/softlib/software13/printers/UPD/upd-pcl6-win11-x64-8.2.0.26819.zip`
- HP UPD PCL 6, Windows 10 x64, 8.2.0.26778: `https://ftp.hp.com/pub/softlib/software13/printers/UPD/upd-pcl6-win10-x64-8.2.0.26778.zip`
- Kyocera KX Driver ZIP (US): `https://www.kyoceradocumentsolutions.us/content/dam/download-center-americas-cf/us/drivers/drivers/KX_Print_Driver_zip.download.zip`
- Kyocera KX universal driver ZIP (EU): `https://www.kyoceradocumentsolutions.eu/content/dam/download-center-cf/eu/drivers/all/KX_Universal_Printer_Driver_zip.download.zip`
- Brother Universal Printer Driver for PCL, 1.10.1.0 (INF model `Brother Mono Universal Printer (PCL)`, 12,202,928 bytes, SHA-256 `ba40f5efe1d1d3896139bc31bc28b4a3f2e75c76684987239019db6a68d6977d`): `https://download.brother.com/welcome/dlf107285/UNIV-PCL-01101.EXE`
- Canon Generic Plus PCL6 information and download entry points: `https://my.canon/en/support/0101313501` (V3.50) and `https://my.canon/en/support/0101228401` (V3.40). Canon uses a generated download link, so Phase 0 must capture a valid direct link and verify it before adding a catalog entry.

Do not treat these URLs as permanent. The catalog update process exists because vendor links change.

#### Scanner software is separate

Print drivers in this catalog (HP UPD, Canon Generic Plus PCL6/UFRII, Kyocera KX, Brother Universal PCL) do not install scanner functions. Scanner drivers and scan tools come from separate vendor packages and installers: HP Universal Scan Software or HP Full Feature Software; Canon ScanGear MF with MF Scan Utility (imageCLASS), ScanGear with IJ Scan Utility (PIXMA and MAXIFY), or Network ScanGear (imageRUNNER); Kyocera TWAIN and WIA drivers with Quick Scan; Brother Full Driver & Software Package. These packages are not added to the signed driver catalog and are never run by PrinterTool. For multifunction printers, the plan carries `IsMultifunction`, `ScannerCheckOk`, and `ScannerNames`; the Check page and Done page show the scanner state, and Details lists the matching imaging device. A scanner that does not match is shown as a warning that names the vendor package to install, not as an automatic install step. Matching uses model tokens and family-name rules, so a queue model such as imageCLASS MF445dw matches “Canon MF440 Series” and PIXMA TS8320 matches “Canon TS8300 series”.

### 5.3 Download and extraction

1. Download to `%TEMP%\PrinterTool\<guid>\` with a 500 MB limit, 30-second connect timeout, and 10-minute overall timeout. Show downloaded/total in the UI. Support cancel before the file is complete.
2. Verify `sizeBytes` and SHA-256 before opening the file.
3. Extract:
   - `zip`: built-in `System.IO.Compression`.
   - `exe` self-extractor: pinned `third_party/7zip/7za.exe` shipped beside the app with `License.txt`. Its SHA-256 is checked before each use, archive entry paths are listed and checked before extraction, and the vendor installer is never run. Source: 7-Zip Extra 25.01 x64, `https://www.7-zip.org/a/7z2501-extra.7z` (archive SHA-256 `cd3cf38085c2cc6839cf72716dafb3175ae425f4fd34faafc6c0b64d618d307f`; extracted `x64/7za.exe` SHA-256 `574bb90d17732f3cc4145fd4ba12d8f29b9d63400881c0e6fe3110c88b0485de`).
   - Other formats: stop and offer the manual driver folder.
4. Reject absolute paths, `..`, reparse points, and oversized extraction totals.
5. Find files named by `infName` recursively. Zero matches or more than one match stops the flow with a clear message.
6. Parse the INF and resolve the exact driver model. Check that every required source file named by the INF exists, including `.cat` and `.cab` files.
7. Check the package signature before removal. Require an Authenticode-valid `.cat` beside the INF, with a signer subject that matches the brand or Microsoft. A package without a valid catalog signature cannot be used by the automatic flow. A manual folder gets the same check; failure stops unless an administrator explicitly accepts the risk.
8. Only then enable **Download and start** / **Start**.

### 5.4 WSD address resolution

A WSD port name contains an identifier, not an IP address. Use this order:

1. Read candidate addresses from read-only registry values under `HKLM\SYSTEM\CurrentControlSet\Enum\SWD\DAFWSDProvider\*\LocationInformation` and matching PnP printer device location data.
2. Accept only a syntactically valid IPv4 address that belongs to the queue’s device metadata, not just any address in the text.
3. Probe the candidate with TCP on 9100 and optional SNMP `sysDescr`. Show evidence in Details.
4. If there is no confident candidate, ask the user for the printer address, then run the same probe.
5. Store the confirmed address in the snapshot before removal.

The confirmation page says the app will switch from Windows discovery to the fixed address. The user can cancel there. The old WSD port stays in place so rollback remains possible.

---

## 6. Error handling shown to the user

| Situation | What the user sees | What the app does |
|---|---|---|
| No internet | “No internet. You can use a saved driver instead.” | Offer saved driver, manual folder, or stop. Remove only stays available. |
| Download or checksum fails | “The driver download did not finish safely.” | Stop before removal. Offer retry, saved driver, or manual folder. |
| Package signature fails | “Windows cannot verify this driver package.” | Stop before removal. Show Details. No override for automatic packages. |
| Driver shared with another printer | “Another printer uses this driver, so it will be kept.” | Continue with queue and port only. |
| Port shared with another printer | “Another printer uses this network port, so it will be kept.” | Continue. Do not delete or rewrite the port. |
| Driver package will not delete | “The old driver could not be removed. Your printer can still be installed.” | Keep the package, continue if the new driver is distinct, log it. |
| Stuck job | “A print job is stuck and will not cancel.” | Offer the confirmed spooler pause and quarantine step, or stop. |
| Spooler will not start | “Windows printing is not responding.” | Stop. Offer Retry, View details, or restart Windows. |
| Same IP unreachable | “The printer did not answer at 192.168.1.40.” | Block Start by default. Allow a deliberate offline override or let the user change the address. |
| WSD has no IP | “We need the printer’s network address to continue.” | Show one address field. Stop until the address checks or the user deliberately continues. |
| Port name collision | “Another port already uses this name.” | Stop. Do not overwrite. Suggest a new port name only after showing the conflict. |
| Setting unsupported by new driver | “Duplex was not restored because the new driver does not offer it.” | Keep the new driver default, finish, and list the skipped setting on the Done page. |
| New driver install fails | “PrinterTool could not finish.” | Offer Roll back now. If rollback fails, keep logs and snapshot. |
| Test page accepted but no paper | “Windows sent the page, but the printer may need attention.” | Offer power/paper/network checks, Details, Print again, or Roll back. |

Every failure leaves enough information for a second run. No error path deletes the snapshot, quarantines spool files without consent, or hides a failed cleanup.

---

## 7. Build phases and exit gates

Estimates are for one experienced C# developer. They include tests and lab runs, not waiting for hardware or certificates.

### Phase 0: Prove the risky parts (3–4 days)

Do these before building the full UI:

- Prepare a disposable Windows 11 VM snapshot and at least one physical network printer from any supported brand.
- Prove the adapter sequence on a test queue: stage INF, register driver, add TCP/IP port, add queue, restore settings, remove queue, remove package, remove port.
- Extract one HP UPD ZIP, one Kyocera KX ZIP, and one Canon self-extractor with the chosen tool. Record INF names, exact driver model strings, signer subjects, and required `.cat`/`.cab` files.
- Capture a working Canon download URL and add it to the catalog review record.
- Test WSD address discovery on a real WSD queue. Record whether a confident IP can be found.
- Confirm `pnputil /delete-driver <oemNN.inf> /uninstall` removes an unused print driver package without `/force`.

**Exit gate:** every operation needed by Phases 1–3 has run once on a disposable VM. If Canon packaged drivers fail `Add-PrinterDriver`, document the working fallback before UI work starts. Update this plan with the measured result.

### Phase 1: GUI skeleton and inventory (5–7 days)

- Create the solution, WPF window, manifest, single-instance check, admin check, logging, and folder setup.
- Build read-only inventory through the adapter and typed models.
- Build printer list, selection panel, problem flags, Details panel, empty state, and refresh.
- Add unit tests for flag rules, model/brand selection, and date parsing; add fake adapters.

**Exit gate:** the app builds and opens without a console. It lists the lab queues with correct connection, address, driver, date, jobs, and flags. Test cases A1–A8 pass. The UI is checked by hand at 100%, 150%, and 200% scaling and with keyboard only.

### Phase 2: Snapshot and removal (7–10 days)

- Snapshot capture, INF date parsing, `oemNN.inf` mapping, driver export, ACL, and verified atomic write.
- Dependency checks for shared driver and shared port; job cancel; confirmed spooler quarantine; idempotent removal; Spooler recovery.
- **Check** and **Progress** pages for **Remove only**. Logs and Details.
- Tests for removal rules and journal recovery.

**Exit gate:** B1–B8 pass on the VM. Print Management shows no ghost queue. Rerunning removal is safe. Every kept driver or port has a plain reason in the UI and log.

### Phase 3: Reinstall without internet (6–8 days)

- Reuse existing TCP/IP port or recreate it with the original name, IP, protocol, port number, LPR fields, and SNMP fields.
- Stage and register a saved driver; add the queue; restore metadata, ACL, and standard settings; verify.
- Handle queue-name suffix, USB/local/shared-connection paths, and offline IP warning.
- Add the Done and Needs help pages, rollback button placeholder, and test-page feedback.
- Integration-test the round trip on a fresh VM snapshot.

**Exit gate:** C1–C8 pass. Remove then reinstall returns the queue on the same IP with the same name and settings. The user sees one guided flow with no command window.

### Phase 4: Driver catalog and online update (8–12 days)

- Catalog model, signature verification, allowlist, catalog update button, and maintainer validation script.
- HTTP download with progress and cancel, SHA-256 check, safe ZIP/7za extraction, INF parser, model matching, and signature pre-check.
- HP UPD Win10/Win11 entries, Canon PCL6/UFRII entries, Kyocera KX entry, unsupported-model handling, manual folder picker, saved-driver fallback.
- Test the “download fails before removal” and “catalog tampered” paths.

**Exit gate:** D1–D6 pass. The app downloads and installs the cataloged HP, Canon, and Kyocera drivers used in the lab. No printer is removed when acquisition or validation fails.

### Phase 5: Rollback, hardening, and release (8–12 days)

- Rollback for TCP/IP, USB, shared connection, and WSD; replace-existing guard; partial-failure handling.
- WSD address confirmation and conversion to TCP/IP; rollback using the kept WSD port.
- Finish all error dialogs and plain-language messages; support-file zip; log redaction.
- Code signing, version info, icon, Inno Setup per-machine installer, uninstall behavior, and a short operator guide.
- Run the full 36-case matrix on clean VM snapshots. Test Windows 10 22H2, Windows 11 current, and Server 2022 where available.

**Exit gate:** all 36 cases pass or have a written, accepted limitation. The exe and installer are signed with a real certificate. A new help-desk user can fix a lab printer without instructions in under 10 minutes.

**Total estimate:** 37–53 developer-days. Phase 0 is the go/no-go point. Do not spend Phase 4 time on a driver path that failed Phase 0.

---

## 8. Test matrix

Run destructive cases only in disposable VMs with test queues named `PT-*`. Unit tests never touch real printers. Record the VM snapshot, OS build, app version, printer model, and log path for every case.

### A. Inventory

| ID | Case | Pass condition |
|---|---|---|
| A1 | Canon imageRUNNER on TCP/IP raw port | Shows Network, IP, port 9100, driver, driver date, and settings. |
| A2 | HP LaserJet with HP UPD PCL 6 | Shows HP, UPD driver, version, and network port. |
| A3 | HP OfficeJet with a model-specific driver | Shows HP and marks that a model driver is present. |
| A4 | HP local queue shared from this PC | Shows “Shared from this PC” and the share name. |
| A5 | Kyocera TASKalfa with KX driver | Shows Kyocera, KX driver, and network or USB correctly. |
| A6 | Kyocera queue using a class driver | Shows “Uses a generic driver.” |
| A7 | Canon queue on a WSD port | Shows “Uses Windows network discovery,” not a fake IP. |
| A8 | USB-only printer | Shows USB; no IP or WSD warning. |

### B. Removal

| ID | Case | Pass condition |
|---|---|---|
| B1 | Remove unused Canon TCP/IP queue, driver, and port | Queue, package, and unused port are gone; no ghost in Print Management. |
| B2 | Driver shared by a second queue | This queue is removed; driver package and second queue stay; UI explains why. |
| B3 | Port shared by a second queue | This queue is removed; port and second queue stay; UI explains why. |
| B4 | Stuck job cancels normally | Job and queue are removed without stopping the Spooler. |
| B5 | Stuck job will not cancel | No change until the user confirms. Spool files are quarantined, Spooler restarts, other queues survive. |
| B6 | WSD queue | Queue is removed; WSD port is kept for rollback; UI states this. |
| B7 | USB queue and shared network connection | Queue or connection is removed; USB port or remote share is untouched. |
| B8 | Remove only twice; inbox/class-driver queue | Second run reports “already removed”; inbox driver is never deleted. |

### C. Reinstall from saved settings

| ID | Case | Pass condition |
|---|---|---|
| C1 | Canon TCP/IP round trip with exported driver | Same name, IP, port settings, duplex, paper, and color. |
| C2 | Kyocera TCP/IP reinstall offline from snapshot | Queue returns using saved driver with no internet. |
| C3 | USB-only reinstall | No port is created; queue returns on the same USB port. |
| C4 | Shared connection `\\server\share` | Same connection returns; no driver download or local driver removal. |
| C5 | Original LPR port, port 9101, LPR queue, SNMP on | Recreated port matches protocol, number, queue, and SNMP fields. |
| C6 | WSD converted to confirmed TCP/IP | Queue returns on `IP_<address>`; old WSD port remains; summary says what changed. |
| C7 | Printer does not answer at saved IP | Start is blocked by default; explanation names the address; deliberate override is possible. |
| C8 | Original queue name already exists | New queue uses `-new`; confirmation page shows the new name before changes. |

### D. Driver fetch

| ID | Case | Pass condition |
|---|---|---|
| D1 | HP LaserJet on Windows 10 x64 | Selects Win10 UPD PCL 6 entry, verifies hash and signature, installs correct version. |
| D2 | HP LaserJet on Windows 11 x64 | Selects Win11 UPD entry, not the Win10 one. |
| D3 | Canon PCL6 package as self-extracting exe | 7za extracts safely; exact INF model installs; UI shows progress and version. |
| D4 | Existing Canon UFRII queue | Keeps UFRII page language and selects UFRII entry. |
| D5 | Kyocera TASKalfa KX universal package | Resolves exactly one INF model; unsupported model gets manual-folder choices. |
| D6 | Unknown brand or no matching entry | No generic silent swap; saved driver, manual INF folder, or Remove only is offered. |

### E. Failure and hardening

| ID | Case | Pass condition |
|---|---|---|
| E1 | Download, checksum, or catalog signature fails | Flow stops before removal; printer untouched; retry and fallback choices are clear. |
| E2 | New driver fails to register after removal | Needs help page opens; Roll back restores queue, old driver, port, and settings. |
| E3 | Rollback of a WSD queue | Uses kept WSD port and restores old queue; missing WSD port gives a clear block, not a half-install. |
| E4 | Driver package in use by a second queue during reinstall | Old package is never forced out; second queue still prints; new queue uses the new driver. |
| E5 | Unsupported saved setting on new driver | Finish succeeds with a visible “not restored” note; other settings are restored. |
| E6 | Restricted PowerShell, non-admin launch, second instance | Each shows one clear message and exits or focuses the running window; no partial printer changes. |

---

## 9. Ordered first session

1. Create the solution with `PrinterTool.App`, `PrinterTool.Core`, and the xUnit test project.
2. Add the app manifest (`requireAdministrator`, `asInvoker` not allowed), app icon hook, single-instance mutex, and startup checks.
3. Add the logging service and safe `%ProgramData%\PrinterTool` folders.
4. Implement typed queue, port, driver, and job models plus inventory flags in Core.
5. Add the embedded inventory script and the PowerShell request/response adapter.
6. Build the main window: list, selection panel, Refresh, Details closed by default.
7. Run the app on this workstation to check the empty/limited state and layout. This workstation currently has only virtual and remote queues, so it cannot prove real-printer behavior.
8. Start Phase 0 lab proofs before building any removal button.

Do not start Phase 2 removal work until Phase 0 gives a working driver install sequence on a real test queue.

---

## 10. Inputs and risks

### Inputs needed from the user or organization

- Access to physical test printers and disposable test PCs or VMs. This workstation has no Canon, HP, or Kyocera printer to test with.
- A code-signing certificate for the exe and installer. Development builds can be unsigned; release is not complete without a certificate.
- A hosting URL for catalog updates, or a decision to ship catalog updates only with new app releases.
- An ECDSA P-256 signing key for the catalog. Keep the private key offline.
- Inno Setup on the build machine and a pinned 7za.exe with its license file.
- A decision on which Windows versions the lab must cover first. The plan assumes Windows 10 22H2 and Windows 11 x64 as the minimum.

### Main risks and responses

| Risk | Response |
|---|---|
| Vendor download pages change | Catalog is updatable and signed; refresh checks links before release; manual driver folder always exists. |
| Canon self-extractor cannot be unpacked or newer packaged drivers reject `Add-PrinterDriver` | Phase 0 proves extraction and install first; record a tested fallback; no code depends on guesses. |
| WSD port has no recoverable IP | Ask the user, validate reachability, and never remove the WSD port. |
| Spooler lock leaves a half-removed printer | Snapshot and journal first; steps are idempotent; stuck jobs are quarantined, not deleted; rollback uses exported driver. |
| Driver shared by another queue is broken by cleanup | Dependency check before package removal; no automatic `/force`; test E4. |
| New driver cannot be installed after old driver removal | Acquire and validate the new package before removal; keep exported old driver; rollback path tested in E2. |
| App relies on Windows PowerShell being enabled | Detect policy block at startup and show one clear message; document as a support requirement. |
| UI becomes a wall of technical controls | The four screens and button hierarchy in Section 2 are the design contract. New fields go in Details first. |
| Unsigned builds trigger security warnings | Sign the exe and installer in Phase 5; test on a clean VM. |

---

## 11. Reference sources

- PnPUtil syntax and flags: https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil-command-syntax
- Add-PrinterDriver: https://learn.microsoft.com/en-us/powershell/module/printmanagement/add-printerdriver?view=windowsserver2025-ps
- Set-PrintConfiguration: https://learn.microsoft.com/en-us/powershell/module/printmanagement/set-printconfiguration?view=windowsserver2025-ps
- Set-Printer: https://learn.microsoft.com/en-us/powershell/module/printmanagement/set-printer?view=windowsserver2025-ps
- printui.dll switches: https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/rundll32-printui
- Win32_TCPIPPrinterPort: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-tcpipprinterport
- HP UPD release notes (versions and OS split): https://kaas.hpcloud.hp.com/pdf-public/pdf_8592592_en-US-1.pdf
- Kyocera KX driver download entry: https://www.kyoceradocumentsolutions.us/en/support/downloads.name-L3VzL2VuL3ByaW50ZXJzL0VDT1NZU1AzMTUwRE4=.html
- Canon Generic Plus PCL6 V3.50: https://my.canon/en/support/0101313501

Checked on this workstation on 2026-12-21: `Get-Printer`, `Get-PrinterDriver`, `Get-PrinterPort`, `Get-PrintConfiguration`, `pnputil /enum-drivers`, and the parameter lists for `Add-Printer` and `Add-PrinterPort` are present. `Add-PrinterPort` uses `-SNMP`. `Get-PrinterDriver` exposes `InfPath`; `pnputil /enum-drivers` exposes the published `oemNN.inf` mapping.
