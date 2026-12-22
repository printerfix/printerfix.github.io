# Release notes

Short notes for users. Add a `## <version>` section before you push a release tag.
The release workflow publishes the section that matches the tag and stops when the section is missing or empty.

## 1.1.0

- New Tools page in the same window, next to Refresh.
- Wake on LAN: send a wake packet to a printer. Pick a network printer to fill in its MAC address from Windows, or type the MAC address.
- Network scanner: scan an IPv4 range, such as `192.168.1.1-254` or `192.168.1.0/24`, and see devices, open printer ports, and matching printer queues.
- Export the scan result to a PDF file. The PDF writer is built in; no third-party package was added.

## 1.0.1

- PrinterTool now finds multifunction printers from HP, Canon, Kyocera, and Brother.
- The Check page, Done page, and Details show whether a matching scanner was found. PrinterTool does not change scanner drivers or software.
- When no matching scanner is found, PrinterTool names the vendor scan package to install.
- Scanner matching uses real Windows series names, such as Canon MF440 Series and HP LaserJet Pro MFP M428f/M429f.
