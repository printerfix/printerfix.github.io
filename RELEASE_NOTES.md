# Release notes

Short notes for users. Add a `## <version>` section before you push a release tag.
The release workflow publishes the section that matches the tag and stops when the section is missing or empty.

## 1.2.0

- New **Add printer** tab in the same window. PrinterTool finds printers on your local network that are not on this PC yet and adds the one you pick.
- **Printers**, **Add printer**, and **Tools** are now tabs in the header. Refresh stays next to the tabs on Printers and Add printer. The back button on Tools is gone.
- PrinterTool reads the name and model from each printer that answers IPP and shows them in plain words.
- On the Check page, choose the driver: a driver from the saved driver list (downloaded and checked), the Windows IPP driver (Microsoft IPP Class Driver), or a signed driver folder you choose.
- Adding a printer uses the same Check, Progress, and Done pages, with a test page at the end. No other printer on this PC is changed.
- If a printer name or network port is already in use, PrinterTool picks a free one and says so on the Check page.
- Demo mode shows three new sample printers to try the tab without changes.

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
