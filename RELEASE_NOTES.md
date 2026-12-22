# Release notes

Short notes for users. Add a `## <version>` section before you push a release tag.
The release workflow publishes the section that matches the tag and stops when the section is missing or empty.

## 1.0.1

- PrinterTool now finds multifunction printers from HP, Canon, Kyocera, and Brother.
- The Check page, Done page, and Details show whether a matching scanner was found. PrinterTool does not change scanner drivers or software.
- When no matching scanner is found, PrinterTool names the vendor scan package to install.
- Scanner matching uses real Windows series names, such as Canon MF440 Series and HP LaserJet Pro MFP M428f/M429f.
