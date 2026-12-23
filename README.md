<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/assets/banner-light.svg">
  <img src="docs/assets/banner-light.svg" alt="PrinterTool — fix one printer without changing its network address" width="100%">
</picture>

[![Download latest release](https://img.shields.io/github/v/release/printerfix/printerfix.github.io?style=for-the-badge&label=download&logo=github&logoColor=white&color=175D73)](https://github.com/printerfix/printerfix.github.io/releases/latest) [![All releases](https://img.shields.io/badge/releases-all_versions-124F62?style=for-the-badge&logo=github&logoColor=white)](https://github.com/printerfix/printerfix.github.io/releases) [![Release notes](https://img.shields.io/badge/release_notes-what_changed-2C87A7?style=for-the-badge&logo=github&logoColor=white)](RELEASE_NOTES.md)

![Windows 10 / 11 x64](https://img.shields.io/badge/Windows-10_%7C_11_x64-175D73?style=for-the-badge&logo=windows11&logoColor=white) ![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white) ![WPF](https://img.shields.io/badge/UI-WPF-2C87A7?style=for-the-badge) ![Release build](https://img.shields.io/github/actions/workflow/status/printerfix/printerfix.github.io/release.yml?style=for-the-badge&label=release%20build) ![Downloads](https://img.shields.io/github/downloads/printerfix/printerfix.github.io/total?style=for-the-badge&label=downloads&color=175D73)

**PrinterTool fixes one printer on a Windows PC.** It saves the printer's settings and old driver, removes the printer, installs a recent driver, and adds the printer again at the same network address. It uses plain words and one guided flow.

[**Download latest release →**](https://github.com/printerfix/printerfix.github.io/releases/latest) · [All releases](https://github.com/printerfix/printerfix.github.io/releases) · [Release notes](RELEASE_NOTES.md) · [Website](https://printerfix.github.io/)

</div>

## Download

Release files live only under GitHub Releases. They are not committed to this repository.

| Latest release | All releases |
|:--|:--|
| [**Open the latest release →**](https://github.com/printerfix/printerfix.github.io/releases/latest) | [Browse all releases](https://github.com/printerfix/printerfix.github.io/releases) |

1. Download `PrinterTool-<version>-win-x64.zip` and unzip it.
2. Run `PrinterTool.exe`. Windows asks for administrator rights.
3. Keep the `catalog` and `third_party` folders next to `PrinterTool.exe`.
4. `SHA256SUMS.txt` lists the SHA-256 hash of the zip file.

> [!WARNING]
> Release builds are not code-signed yet. Windows may show a SmartScreen warning.

## How it works

| 1 · Save | 2 · Check | 3 · Reinstall | 4 · Test |
|:--|:--|:--|:--|
| Saves queue settings, port details, and the old driver before it changes anything. | Checks the download size, SHA-256 hash, INF model, and driver package signature. | Removes the printer, installs the new driver, and adds the printer again at the same network address. | Puts the settings back and offers a test page. **Roll back** is there if the new driver does not work. |

## Features

- **Plain status.** Lists installed printers with a plain status: **Ready**, **Needs attention**, **Offline**, or **Jobs stuck**.
- **Signed driver list.** Uses a signed driver list of print drivers: HP Universal Print Driver, Kyocera KX Driver, and Brother Universal Printer Driver for PCL (monochrome PCL models on Brother's list). Other models fall back to the saved driver, a driver folder you choose, or **Remove only**.
- **Roll back.** If the new driver does not work, choose **Roll back** to restore the saved printer.
- **Add printer tab.** Find printers on the local network that are not on this PC yet, read the name and model from the printer, and add the one you pick. Use a driver from the signed driver list, the Windows IPP driver, or a driver folder you choose.
- **Tabs.** **Printers**, **Add printer**, and **Tools** share one window. Tools sends Wake on LAN packets, scans IPv4 addresses, and exports the scan list to a PDF file.

### Multifunction printers

> [!IMPORTANT]
> PrinterTool installs print drivers only. It never changes scanner drivers or software.

PrinterTool finds multifunction printers from HP, Canon, Kyocera, and Brother. It looks for an installed scanner, shows the result on the Check page, the Done page, and in Details, and never changes scanner drivers or software. If no matching scanner is found, it names the vendor package to install, such as Canon ScanGear MF and MF Scan Utility.

### Add printer and Tools tabs

**Printers**, **Add printer**, and **Tools** are tabs in the same header, next to Refresh. The guided flow (Check, Progress, Done) hides the tabs until it ends.

- **Add printer.** Scan an IPv4 range, such as `192.168.1.1-254` or `192.168.1.0/24`, for printers that are not on this PC yet. PrinterTool reads the name and model from printers that answer IPP. Select a printer, then choose **Add printer**. On the Check page, pick the driver: a driver from the signed driver list, the Windows IPP driver (Microsoft IPP Class Driver), or a folder with a signed driver file. The flow uses the same Check, Progress, and Done pages as the repair flow. When the printer is added, it moves to **Already on this PC**.
- **Wake on LAN.** Send a wake packet to a printer. Pick a network printer to fill in its MAC address from Windows, or type the MAC address.
- **Network scanner.** Scan up to 1024 IPv4 addresses, such as `192.168.1.1-254` or `192.168.1.0/24`, and see devices, open printer ports, and matching printer queues.
- **PDF export.** Export the scan list to a PDF file. The PDF writer is built in; no third-party package is used.

> [!NOTE]
> Details and limits are in [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) and [docs/test-matrix.md](docs/test-matrix.md).

## Requirements

- Windows 10 22H2 or Windows 11, x64 (Windows Server 2019/2022 x64 is also a target).
- Windows PowerShell 5.1, included with Windows.
- Internet access only when the selected driver must be downloaded.
- Administrator rights. Windows asks when `PrinterTool.exe` starts.

<details>
<summary><b>Demo mode</b> — try PrinterTool without changing the PC</summary>

<br>

`PrinterTool.exe --demo` uses sample printers and makes no changes to the PC. It still asks for administrator rights when started from the release exe. With a local SDK build, the demo also runs without elevation:

```powershell
dotnet src/PrinterTool.App/bin/Debug/net8.0-windows/PrinterTool.dll --demo
```

When you start the demo through `dotnet`, Windows also opens a console window for `dotnet`. To run it hidden, use:

```powershell
Start-Process dotnet -ArgumentList 'src/PrinterTool.App/bin/Debug/net8.0-windows/PrinterTool.dll','--demo' -WindowStyle Hidden
```

The release `PrinterTool.exe` is a Windows app and opens no console window. PrinterTool also starts its `powershell.exe` helper with a hidden window.

</details>

<details>
<summary><b>Build and test</b> — .NET 8, PowerShell scripts in <code>eng/</code></summary>

<br>

The project targets .NET 8. The build uses the installed .NET SDK (9.0.x).

```powershell
./eng/build.ps1
./eng/test.ps1
./eng/publish.ps1
```

`eng/publish.ps1` builds a self-contained single-file `PrinterTool.exe` for win-x64 with the catalog and 7-Zip extractor beside it. It writes the release zip and `SHA256SUMS.txt` under `release/`, which is ignored by git.

</details>

<details>
<summary><b>Releases</b> — how a version is published</summary>

<br>

The version has one source: `<Version>` in `Directory.Build.props`. The app, Core, the app manifest generated from `src/PrinterTool.App/app.manifest.template`, `eng/publish.ps1`, and the release workflow all use it.

Releases are published by `.github/workflows/release.yml` when a version tag is pushed (for example `v1.0.2`). The tag must match `<Version>` in `Directory.Build.props`. Before you push the tag, add a short `## <version>` section to `RELEASE_NOTES.md`. The workflow uses that section as the release notes and adds a full changelog link. It stops when the section is missing or empty. The workflow runs the tests, verifies the driver list signature, builds the zip, and creates the GitHub Release with the zip and `SHA256SUMS.txt` as assets. It can also be started by hand from the Actions tab with a tag name.

</details>

---

<div align="center">

**[Latest release](https://github.com/printerfix/printerfix.github.io/releases/latest) · [All releases](https://github.com/printerfix/printerfix.github.io/releases) · [Release notes](RELEASE_NOTES.md) · [Implementation plan](IMPLEMENTATION_PLAN.md) · [Test matrix](docs/test-matrix.md)**

<sub>Windows 10 22H2 / 11 x64 · .NET 8 · WPF · PrinterTool installs print drivers only.</sub>

</div>
