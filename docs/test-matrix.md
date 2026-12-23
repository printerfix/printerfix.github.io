# PrinterTool test matrix

This matrix comes from `IMPLEMENTATION_PLAN.md` section 8. Destructive cases run only in disposable VMs with test queues named `PT-*`. Unit tests never touch real printers.

## Status on this workstation (23 December 2026)

- Automated Core tests: 182 xUnit tests pass with fake adapters (`dotnet test`, `DOTNET_ROLL_FORWARD=Major`), including 54 tests for the Tools page and 23 new tests for Add printer (IPP probe, discovery, install plan, install run, retry after a driver install failure, name and port collisions).
- UI flows were checked in `--demo` mode with UI Automation and screenshots. Demo mode uses in-memory adapters and makes no real changes. The demo was started with `dotnet src/PrinterTool.App/bin/Debug/net8.0-windows/PrinterTool.dll --demo`.
- Real printer cases are **not run**: this workstation has no physical Canon, HP, Kyocera, or Brother printer. Real backend paths that add, remove, or change queues were not run here, and no real printer was found, probed over IPP, or added.
- The real app manifest requires administrator rights. No real `PrinterTool.exe` run was done on this workstation.
- Visual checks were done for the Add printer tab, its Check pages, the Done page, and the Needs help page from demo screenshots. Other pages were checked through UI Automation only.

## A. Inventory

| ID | Case | Result | Notes |
|---|---|---|---|
| A1 | Canon imageRUNNER on TCP/IP raw port | Not run on hardware | Parsing and flag rules covered by Core tests; demo shows Network, IP, port 9100, driver, date, settings. |
| A2 | HP LaserJet with HP UPD PCL 6 | Not run on hardware | Demo inventory shows HP, UPD driver, version, network port. |
| A3 | HP OfficeJet with a model-specific driver | Not run on hardware | Catalog matching covered by Core tests. |
| A4 | HP local queue shared from this PC | Not run on hardware | Demo shows “Shared from this PC” and share name. |
| A5 | Kyocera TASKalfa with KX driver | Not run on hardware | Demo shows Kyocera, KX driver, network or USB. |
| A6 | Kyocera queue using a class driver | Not run on hardware | Flag rule covered by Core tests; demo shows “Uses a generic driver”. |
| A7 | Canon queue on a WSD port | Not run on hardware | Demo shows “Uses Windows network discovery,” not a fake IP. |
| A8 | USB-only printer | Not run on hardware | Demo shows USB; no IP or WSD warning. |

## B. Removal

| ID | Case | Result | Notes |
|---|---|---|---|
| B1 | Remove unused Canon TCP/IP queue, driver, and port | Not run on hardware | Covered with fake adapters in Core tests. |
| B2 | Driver shared by a second queue | Not run on hardware | Covered with fake adapters in Core tests. |
| B3 | Port shared by a second queue | Not run on hardware | Covered with fake adapters in Core tests. |
| B4 | Stuck job cancels normally | Not run on hardware | Covered with fake adapters in Core tests. |
| B5 | Stuck job will not cancel | Not run on hardware | Spooler consent flow covered with fake adapters; demo asks before stopping the spooler. |
| B6 | WSD queue | Not run on hardware | Port kept for rollback; covered with fake adapters in Core tests. |
| B7 | USB queue and shared network connection | Not run on hardware | Demo verified with UI Automation: Print Room reconnect and remove-only. |
| B8 | Remove only twice; inbox/class-driver queue | Not run on hardware | Driven by Core plan and tests; inbox driver is never deleted. |

## C. Reinstall from saved settings

| ID | Case | Result | Notes |
|---|---|---|---|
| C1 | Canon TCP/IP round trip with exported driver | Not run on hardware | Demo fix flow verified with UI Automation; Core tests cover export, restore, and settings. |
| C2 | Kyocera TCP/IP reinstall offline from snapshot | Not run on hardware | Snapshot code covered by Core tests. |
| C3 | USB-only reinstall | Not run on hardware | Covered by Core plan tests. |
| C4 | Shared connection `\\server\share` | Not run on hardware | Demo fix and rollback verified with UI Automation; Core tests cover connection paths. |
| C5 | Original LPR port, port 9101, LPR queue, SNMP on | Not run on hardware | Port recreation covered by Core tests and embedded script. |
| C6 | WSD converted to confirmed TCP/IP | Not run on hardware | Demo check screen verified: address entry, Check address, Start gate. |
| C7 | Printer does not answer at saved IP | Not run on hardware | Demo Store Room check screen verified: Start blocked until “Continue with this address”. |
| C8 | Original queue name already exists | Not run on hardware | Covered by Core plan tests (`-new` suffix). |

## D. Driver fetch

| ID | Case | Result | Notes |
|---|---|---|---|
| D1 | HP LaserJet on Windows 10 x64 | Not run on hardware | Catalog selection covered by Core tests. |
| D2 | HP LaserJet on Windows 11 x64 | Not run on hardware | Catalog selection covered by Core tests. |
| D3 | Canon PCL6 package as self-extracting exe | Not run | The pinned `third_party/7zip/7za.exe` (7-Zip Extra 25.01 x64, SHA-256 checked at run time) is now bundled and extracts EXE self-extractors. Covered by a Core test with a ZIP-based package; the Canon package is not in the catalog yet. |
| D4 | Existing Canon UFRII queue | Not run on hardware | Page-language selection covered by Core tests. |
| D5 | Kyocera TASKalfa KX universal package | Not run | INF model resolution covered with fixtures in Core tests; real package not tested. |
| D6 | Unknown brand or no matching entry | Not run on hardware | Demo Repair Room details and saved-driver choices verified by UI Automation. |

Brother (not a plan matrix row): catalog entry `brother-universal-pcl-win-x64` was checked against the official package on 22 December 2026: HTTPS host, size 12,202,928 bytes, SHA-256, INF model `Brother Mono Universal Printer (PCL)`, required files present after 7za extraction, and Authenticode-valid `.cat` signed by Microsoft Windows Hardware Compatibility Publisher. A real `DriverFetchService` run downloaded, extracted, and verified the package. Catalog matching for all listed models and rejection of inkjet/colour/unlisted models, EXE extraction, and dotted/packed driver version comparison are covered by Core tests. A real driver install was not run.

Scanner detection (not a destructive matrix row): `ScannerSupport` marks multifunction models for HP, Canon, Kyocera, and Brother from the model, queue name, and driver name, and excludes known print-only models (HP DeskJet 1112, OfficeJet Pro 8200 series, Canon PIXMA TS202, TR150, G1020, G5020). Core tests cover detection, matching of real Windows-style imaging device names (series names such as “HP LaserJet Pro MFP M428f/M429f”, “HP OfficeJet Pro 9010 series”, “Canon MF440 Series”, “Canon MF750C Series”, “Canon TS8300 series”, “Canon MB5400 series”, “Brother MFC-L2750DW series”), non-matching sibling models, vendor package hints, the inventory fields, the plan fields, the “could not check” case, and exclusion of shared connections. `inventory.ps1` reads `Win32_PnPEntity` class `Image`. A read-only run on this workstation returned `scanners: []` and `scannerCheckOk: true` (this PC has no imaging device). PrinterTool never installs, removes, or changes scanner drivers or software. A real scanner or multifunction printer was not tested.

## E. Failure and hardening

| ID | Case | Result | Notes |
|---|---|---|---|
| E1 | Download, checksum, or catalog signature fails | Not run on network | Covered with fake fetch and signature tests; flow stops before removal. |
| E2 | New driver fails to register after removal | Not run on hardware | Demo failure injection verified with UI Automation: Needs help, Try again, and shared-connection rollback. |
| E3 | Rollback of a WSD queue | Not run on hardware | Missing-port block covered by Core tests. |
| E4 | Driver package in use by a second queue during reinstall | Not run on hardware | Covered with fake adapters in Core tests. |
| E5 | Unsupported saved setting on new driver | Not run on hardware | Covered with fake adapters in Core tests. |
| E6 | Restricted PowerShell, non-admin launch, second instance | Not run end to end | Single-instance and admin startup checks are in the app; real non-admin launch shows the clear message and exits, but was not run here. |

## F. Tools (Wake on LAN, network scanner, PDF export)

| ID | Case | Result | Notes |
|---|---|---|---|
| F1 | MAC address parsing and magic packet | Covered by Core tests | Common MAC formats accepted; bad MAC rejected. Packet is 102 bytes: six `0xFF` bytes and sixteen copies of the MAC address. |
| F2 | Send wake packet | Demo checked with UI Automation | Demo: pick a printer chip, MAC address filled from Windows, send success message, and a clear error for a bad MAC. Bad send address is covered by Core tests. Real UDP send to ports 9 and 7 is implemented (one working port is enough), but no real printer was woken on this workstation. |
| F3 | MAC address lookup from the Windows ARP table | Not run on real hardware | Uses `SendARP` in `iphlpapi.dll` after a short ping. Demo uses sample MAC addresses. No real host lookup was done. |
| F4 | Address range parsing and 1024 limit | Covered by Core tests | Single address, short range `192.168.1.1-254`, full range, CIDR, reversed range, bad input, and the 1024-address cap. Demo UI shows a clear error for a reversed range. |
| F5 | Network scan and printer matching | Covered by Core tests; demo checked with UI Automation | Scanner tests use a fake probe: ICMP ping, TCP ports 9100, 515, 631, 80, and 443, reverse DNS, queue match, sorted results, a ping-silent host with only a web port open, preserved partial results, the real checked count after Stop, and the 1024-address cap. The real probe checks ping and all five ports together, so a host that blocks ping but answers on port 80 or 443 is still listed. The demo scan of `192.168.1.1-254` showed 11 devices, 8 printers, installed queue names, and the Stop button. Real LAN scanning was not run. |
| F6 | Export scan to PDF | Covered by Core tests; demo checked with UI Automation | Built-in PDF 1.4 writer with Helvetica fonts, text escaping, multi-page page numbers, xref offsets, empty-scan text, and the checked-address count for a stopped scan. Demo: the Save dialog opened, the file was written (4,316 bytes), and the file contained IP addresses, installed queue names, counts, and `%%EOF`. The check script deleted the file. |
| F7 | Demo UI without a visible console | Demo checked with UI Automation | The demo ran through `dotnet ... --demo` with a hidden window (`Start-Process -WindowStyle Hidden`). No visible console window existed and the WPF window stayed visible. The shipped `PrinterTool.exe` is a Windows app and opens no console. |
| F8 | Tools page layout and navigation | Demo checked with UI Automation and screenshots | Header tabs **Printers**, **Add printer**, and **Tools**; title `PrinterTool — Tools`; no back button on Tools; Tools content (Wake on LAN and Network scanner) shown. |

## G. Add printer (v1.2.0)

| ID | Case | Result | Notes |
|---|---|---|---|
| G1 | Find printers on the local network | Covered by Core tests; demo checked with UI Automation and screenshots | The tab starts a scan of the suggested range when it first opens. Demo `192.168.1.1-254` found 3 new printers and 7 already on this PC, new printers first. Real subnet scanning was not run. |
| G2 | Read name and model over IPP | Covered by Core tests; demo checked with UI Automation | One IPP/1.1 Get-Printer-Attributes request on port 631, tried on `/ipp/print`, `/ipp/printer`, and `/`. Tests use a fake HTTP handler: request bytes, common paths, error status, short data, textWithLanguage and nameWithLanguage values. No real printer was probed. |
| G3 | Add a printer with a catalog driver (HP) | Covered by Core tests; demo checked with UI Automation and screenshots | Plan steps: download and check driver, install driver, add printer on `IP_<address>` port 9100, check. Demo: HP Universal Print Driver PCL 6 downloaded and checked, printer added at 192.168.1.61, Done page showed the printer and driver, and the printer moved to **Already on this PC**. Real download and install were not run for this tab. |
| G4 | Add a printer with the Windows IPP driver (Xerox) | Covered by Core tests; demo checked with UI Automation and screenshots | IPP driver is preselected when there is no catalog match. Plan steps: add printer at the printer's IPP address, check. Demo: added at 192.168.1.60 with Microsoft IPP Class Driver, Done page shown. Real `Add-Printer -IppURL` was not run. |
| G5 | Add a printer with a driver folder (manual) | Covered by Core tests; demo checked with UI Automation and screenshots | Core tests cover the manual-folder plan and run (stage, register, raw port 9100, add, verify). Folder modal lists sample folders and filters invalid ones. Check page showed the chosen Kyocera GPD driver, steps, and the `Add printer` button. Real manual install was not run. |
| G6 | Port or queue name already in use | Covered by Core tests | Plan and run tests cover `Lab HP LaserJet (2)` with `IP_<address>-2`; the other printer and its port stay unchanged, and an existing port with the same IP is reused. Queue name collision uses `Name (2)`, `Name (3)`; port names use `IP_<address>-2` to `-20`. Tips show on the Check page. |
| G7 | Printer already on this PC | Covered by Core tests; demo checked with UI Automation | Installed network queues match by IP (raw port or IPP port name) and show as **Installed** under **Already on this PC**. After an add, the printer moves to that group. |
| G8 | Add fails and retry | Covered by Core tests; demo checked with UI Automation and screenshots | Core tests: IPP add failure then retry; catalog driver failure at the install step then retry reuses the driver already downloaded and checked (no second download). Demo **Make next fix fail**: Needs help page says the printer could not be added and no other printer was changed. No rollback button. **Try again** reached the Done page. **Close** returns to the Add printer tab. The demo did not press **Try again** on a catalog driver failure at the install step (Core test only). |
| G9 | Tabs and header | Demo checked with UI Automation and screenshots | **Printers**, **Add printer**, and **Tools** tabs; **Refresh** on Printers and Add printer; tabs hidden on Check, Progress, Done, and Needs help. `Esc` on Add printer returns to Printers. |

## Known limits

- Real catalog includes HP, Kyocera, and Brother entries; Canon downloads need a reviewed, verified direct link before they can be added. The Brother entry is the Universal Printer Driver for PCL 1.10.1.0 for Brother’s listed monochrome PCL models. Brother inkjet, color-laser, and unlisted models fall back to the saved driver, manual driver folder, or Remove only.
- PrinterTool installs print drivers only. Scanner drivers and scanner software stay outside the catalog and the INF flow. HP scan software (HP Universal Scan Software or HP Full Feature Software), Canon scan software (ScanGear MF with MF Scan Utility, ScanGear with IJ Scan Utility, or Network ScanGear), Kyocera TWAIN/WIA drivers with Quick Scan, and the Brother Full Driver & Software Package are vendor installers. The app shows when a scanner is found or missing and points to the vendor package; it does not install or remove scanner drivers or software.
- Multifunction detection and scanner matching use model-name patterns and family-name rules, not a vendor device database. A model with an unusual name can be missed, and families not on the print-only exclusion list (for example some HP DeskJet, ENVY, or Canon PIXMA models) can get a scanner warning even when they cannot scan. “No matching scanner found” means no installed imaging device name matched; the scanner may still be present under an unknown name. If several devices match the same tokens, all of their names are shown.
- Rollback does not delete the new driver package; it stays installed and unused, as the plan requires.
- In demo mode, rolling back the Office Canon restores the queue, port, and settings, but shows the newer registered Canon driver version because the old and new packages share one driver name. The real backend has the same Windows name constraint for same-name driver packages.
- Wake on LAN sends a standard magic packet to UDP ports 9 and 7 through the chosen IPv4 send address, by default `255.255.255.255`. It works only on the same local network segment, and Wake on LAN must be enabled in the device settings. The MAC lookup reads the local Windows ARP table after a short ping; a device on another subnet or not yet in the ARP cache does not resolve, and the user can type the MAC address instead. No real printer was woken on this workstation.
- The network scanner checks up to 1024 IPv4 addresses per scan with ICMP ping and TCP ports 9100, 515, 631, 80, and 443. A device that blocks ICMP and has none of these ports open is not listed. Queue names come from the printer list loaded when the window opened. No real subnet was scanned on this workstation.
- The scan PDF is plain text in the built-in Helvetica fonts, written by built-in code with no third-party library. It is not tagged or accessible. Characters outside the base font set become `?`, and long host or queue names are cut with `...` to fit the columns.
- Add printer finds printers with the same scan as the Tools page: ICMP ping and TCP ports 9100, 515, 631, 80, and 443. A printer that blocks ICMP and opens none of these ports is not found. Name and model come from one IPP request on port 631, tried on `/ipp/print`, `/ipp/printer`, and `/`. There is no mDNS, SNMP, or WSD model detection. Printers that do not answer IPP are listed with the address and host name from the scan.
- Add printer uses a raw TCP/IP port 9100 (port name `IP_<address>`, or `IP_<address>-2` to `-20` when taken) with a catalog driver or a driver folder, or the Windows IPP driver (Microsoft IPP Class Driver) with `Add-Printer -IppURL` (fallback: an IPP port plus `Add-Printer -DriverName`). The IPP driver has fewer printer features than a vendor driver. Adding a printer does not save a snapshot and has no rollback; to change the driver later, fix or reinstall the printer from the Printers tab. A queue with the same name gets a suffix such as `Name (2)`. No real printer was found, probed, or added on this workstation.
- Release signing, Inno Setup installer, and code-signing certificate are not done. `eng/publish.ps1` produces an unsigned self-contained build (`release/PrinterTool-<version>-win-x64.zip`) that `.github/workflows/release.yml` attaches to GitHub Releases. A published single-file exe was laid out and checked, but not run, because the manifest requires administrator rights.
