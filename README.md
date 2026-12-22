# PrinterTool

PrinterTool fixes one printer on a Windows PC. It saves the printer's settings and old driver, removes the printer, installs a recent driver, and adds the printer again at the same network address. It uses plain words and one guided flow.

## Download

Get the latest release from the [Releases page](https://github.com/printerfix/printerfix.github.io/releases/latest).

- Download `PrinterTool-<version>-win-x64.zip` and unzip it.
- Run `PrinterTool.exe`. Windows asks for administrator rights.
- Keep the `catalog` and `third_party` folders next to `PrinterTool.exe`.
- `SHA256SUMS.txt` lists the SHA-256 hash of the zip file.
- Release builds are not code-signed yet. Windows may show a SmartScreen warning.

Release files live only under GitHub Releases. They are not committed to this repository.

## Requirements

- Windows 10 22H2 or Windows 11, x64 (Windows Server 2019/2022 x64 is also a target).
- Windows PowerShell 5.1, included with Windows.
- Internet access only when the selected driver must be downloaded.

## What it does

- Lists installed printers with a plain status: **Ready**, **Needs attention**, **Offline**, or **Jobs stuck**.
- Saves queue settings, port details, and the old driver before it changes anything.
- Uses a signed driver list of print drivers: HP Universal Print Driver, Kyocera KX Driver, and Brother Universal Printer Driver for PCL (monochrome PCL models on Brother's list). Other models fall back to the saved driver, a driver folder you choose, or **Remove only**.
- Checks the download size, SHA-256 hash, INF model, and driver package signature before removing the printer.
- Offers **Roll back** if the new driver does not work.
- Finds multifunction printers from HP, Canon, Kyocera, and Brother. PrinterTool installs print drivers only. It looks for an installed scanner, shows the result on the Check page, the Done page, and in Details, and never changes scanner drivers or software. If no matching scanner is found, it names the vendor package to install, such as Canon ScanGear MF and MF Scan Utility.
- **Tools** page in the same window: send a Wake on LAN packet to a printer (pick a network printer to fill in its MAC address), scan up to 1024 IPv4 addresses for devices and printers, and export the scan list to a PDF file. The PDF writer is built in; no third-party package is used.

Details and limits are in [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) and [docs/test-matrix.md](docs/test-matrix.md).

## Demo mode

`PrinterTool.exe --demo` uses sample printers and makes no changes to the PC. It still asks for administrator rights when started from the release exe. With a local SDK build, the demo also runs without elevation:

```powershell
dotnet src/PrinterTool.App/bin/Debug/net8.0-windows/PrinterTool.dll --demo
```

When you start the demo through `dotnet`, Windows also opens a console window for `dotnet`. To run it hidden, use:

```powershell
Start-Process dotnet -ArgumentList 'src/PrinterTool.App/bin/Debug/net8.0-windows/PrinterTool.dll','--demo' -WindowStyle Hidden
```

The release `PrinterTool.exe` is a Windows app and opens no console window. PrinterTool also starts its `powershell.exe` helper with a hidden window.

## Build and test

The project targets .NET 8. The build uses the installed .NET SDK (9.0.x).

```powershell
./eng/build.ps1
./eng/test.ps1
./eng/publish.ps1
```

`eng/publish.ps1` builds a self-contained single-file `PrinterTool.exe` for win-x64 with the catalog and 7-Zip extractor beside it. It writes the release zip and `SHA256SUMS.txt` under `release/`, which is ignored by git.

## Releases

The version has one source: `<Version>` in `Directory.Build.props`. The app, Core, the app manifest generated from `src/PrinterTool.App/app.manifest.template`, `eng/publish.ps1`, and the release workflow all use it.

Releases are published by `.github/workflows/release.yml` when a version tag is pushed (for example `v1.0.2`). The tag must match `<Version>` in `Directory.Build.props`. Before you push the tag, add a short `## <version>` section to `RELEASE_NOTES.md`. The workflow uses that section as the release notes and adds a full changelog link. It stops when the section is missing or empty. The workflow runs the tests, verifies the driver list signature, builds the zip, and creates the GitHub Release with the zip and `SHA256SUMS.txt` as assets. It can also be started by hand from the Actions tab with a tag name.
