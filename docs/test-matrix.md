# PrinterTool test matrix

This matrix comes from `IMPLEMENTATION_PLAN.md` section 8. Destructive cases run only in disposable VMs with test queues named `PT-*`. Unit tests never touch real printers.

## Status on this workstation (22 December 2026)

- Automated Core tests: 105 xUnit tests pass with fake adapters (`eng/test.ps1`).
- UI flows were checked in `--demo` mode with UI Automation. Demo mode uses in-memory adapters and makes no real changes.
- Real printer cases are **not run**: this workstation has no physical Canon, HP, Kyocera, or Brother printer. Real backend paths that add, remove, or change queues were not run here.
- The real app manifest requires administrator rights. No real `PrinterTool.exe` run was done on this workstation.
- Visual checks were not done: the desktop session was disconnected, so screenshots were blank. UI structure, labels, and state changes were checked through UI Automation.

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

## Known limits

- Real catalog includes HP, Kyocera, and Brother entries; Canon downloads need a reviewed, verified direct link before they can be added. The Brother entry is the Universal Printer Driver for PCL 1.10.1.0 for Brother’s listed monochrome PCL models. Brother inkjet, color-laser, and unlisted models fall back to the saved driver, manual driver folder, or Remove only.
- PrinterTool installs print drivers only. Scanner drivers and scanner software stay outside the catalog and the INF flow. HP scan software (HP Universal Scan Software or HP Full Feature Software), Canon scan software (ScanGear MF with MF Scan Utility, ScanGear with IJ Scan Utility, or Network ScanGear), Kyocera TWAIN/WIA drivers with Quick Scan, and the Brother Full Driver & Software Package are vendor installers. The app shows when a scanner is found or missing and points to the vendor package; it does not install or remove scanner drivers or software.
- Multifunction detection and scanner matching use model-name patterns and family-name rules, not a vendor device database. A model with an unusual name can be missed, and families not on the print-only exclusion list (for example some HP DeskJet, ENVY, or Canon PIXMA models) can get a scanner warning even when they cannot scan. “No matching scanner found” means no installed imaging device name matched; the scanner may still be present under an unknown name. If several devices match the same tokens, all of their names are shown.
- Rollback does not delete the new driver package; it stays installed and unused, as the plan requires.
- In demo mode, rolling back the Office Canon restores the queue, port, and settings, but shows the newer registered Canon driver version because the old and new packages share one driver name. The real backend has the same Windows name constraint for same-name driver packages.
- Release signing, Inno Setup installer, and code-signing certificate are not done. `eng/publish.ps1` produces an unsigned self-contained build (`release/PrinterTool-<version>-win-x64.zip`) that `.github/workflows/release.yml` attaches to GitHub Releases. A published single-file exe was laid out and checked, but not run, because the manifest requires administrator rights.
