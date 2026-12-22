const SNAP_FOLDER = 'PrinterTool\\snapshots\\';

const INITIAL_PRINTERS = [
  {
    id: 'canon-office', sort: 1, name: 'Office Canon iR-ADV', status: 'attention', statusLabel: 'Needs attention', flag: 'Driver is from 2016',
    conn: { kind: 'network', ip: '192.168.1.40' }, wsd: false, offline: false,
    description: 'Windows finds this printer at 192.168.1.40. It uses an old Canon driver. Windows cannot update it in place, so PrinterTool can install it again for you.',
    brand: 'Canon', model: 'imageRUNNER ADVANCE C5235',
    driver: { name: 'Canon Generic Plus PCL6', version: '2.90', date: '12 April 2016', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\cnp60ma64.inf_amd64_2f8a\\CNP60MA64.INF', generic: false, old: true },
    port: { name: 'IP_192.168.1.40', ip: '192.168.1.40', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Third floor, east wing', comment: 'Main office copier' }, jobs: [],
    catalog: { displayName: 'Canon Generic Plus PCL6', brand: 'Canon', version: '3.50', driverDate: '2 December 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\cnp60ma64.inf_amd64_8c31\\CNP60MA64.INF', infName: 'CNP60MA64.INF', modelName: 'Canon Generic Plus PCL6' }
  },
  {
    id: 'kyocera-back', sort: 2, name: 'Back Office Kyocera TASKalfa', status: 'attention', statusLabel: 'Needs attention', flag: 'Uses a generic driver',
    conn: { kind: 'network', ip: '192.168.1.43' }, wsd: false, offline: false,
    description: 'Windows is using a generic driver for this printer. Some printer features may not work. PrinterTool can install the Kyocera KX driver instead.',
    brand: 'Kyocera', model: 'TASKalfa 3554ci',
    driver: { name: 'Microsoft IPP Class Driver', version: '10.0.26100.1', date: '8 October 2024', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\prnms012.inf_amd64_b58f\\prnms012.inf', generic: true, old: false },
    port: { name: 'IP_192.168.1.43', ip: '192.168.1.43', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Second floor, back office', comment: 'Back office copier' }, jobs: [],
    catalog: { displayName: 'Kyocera KX Driver', brand: 'Kyocera', version: '8.7.0917', driverDate: '17 September 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\oemsetup.inf_amd64_6a2b\\OEMSETUP.INF', infName: 'OEMSETUP.INF', modelName: 'TASKalfa 3554ci KX' }
  },
  {
    id: 'upstairs-canon', sort: 3, name: 'Upstairs Canon imageRUNNER', status: 'attention', statusLabel: 'Needs attention', flag: 'Uses Windows network discovery',
    conn: { kind: 'network', ip: null }, wsd: true, offline: false,
    description: 'This printer connects through Windows network discovery. That connection is often unreliable. PrinterTool can add it back with a fixed network address, which is more stable.',
    brand: 'Canon', model: 'imageRUNNER 2630i',
    driver: { name: 'Canon Generic Plus UFR II', version: '3.31', date: '12 March 2024', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\cnlb0ma64.inf_amd64_41d7\\CNLB0MA64.INF', generic: false, old: false },
    port: { name: 'WSD-4c8e7b2a-1f90-4a03-9d6e-77b3f0c2a111', ip: null, portNumber: null, protocol: 'Windows network discovery (WSD)', snmp: false, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Second floor, reception', comment: 'Upstairs copier' }, jobs: [],
    catalog: { displayName: 'Canon Generic Plus UFR II', brand: 'Canon', version: '3.50', driverDate: '2 December 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\cnlb0ma64.inf_amd64_9a10\\CNLB0MA64.INF', infName: 'CNLB0MA64.INF', modelName: 'Canon Generic Plus UFR II' }
  },
  {
    id: 'xerox-repair', sort: 4, name: 'Repair Room Xerox VersaLink', status: 'attention', statusLabel: 'Needs attention', flag: 'No recent driver listed',
    conn: { kind: 'network', ip: '192.168.1.48' }, wsd: false, offline: false,
    description: 'PrinterTool does not have a recent driver for this printer. You can use the saved driver, choose a driver folder, or open Windows Update.',
    brand: 'Other', model: 'Xerox VersaLink C405',
    driver: { name: 'Xerox Global Print Driver PCL6', version: '5.0', date: '19 May 2020', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\xrxgpd.inf_amd64_7b2c\\xrxgpd.inf', generic: false, old: false },
    port: { name: 'IP_192.168.1.48', ip: '192.168.1.48', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'First floor, IT repair bench', comment: 'Repair bench printer' }, jobs: [], catalog: null
  },
  {
    id: 'accounts-hp', sort: 5, name: 'Accounts HP LaserJet', status: 'stuck', statusLabel: 'Jobs stuck', flag: '1 job stuck for 14 min',
    conn: { kind: 'network', ip: '192.168.1.41' }, wsd: false, offline: false,
    description: 'One print job has been stuck for 14 minutes. PrinterTool can clear it before reinstalling the printer.',
    brand: 'HP', model: 'HP LaserJet Enterprise M507dn',
    driver: { name: 'HP Universal Print Driver PCL 6', version: '8.1.0.25560', date: '14 January 2026', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_5f11\\HPcu265.INF', generic: false, old: false },
    port: { name: 'IP_192.168.1.41', ip: '192.168.1.41', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Monochrome', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Second floor, accounts', comment: 'Accounts LaserJet' },
    jobs: [{ id: 42, doc: 'March invoices.pdf', status: 'Error – printing', age: '14 min', pages: '12 pages' }],
    catalog: { displayName: 'HP Universal Print Driver PCL 6', brand: 'HP', version: '8.2.0.26819', driverDate: '26 September 2026', origin: 'online', updated: '2026-12-14', needsDownload: true, size: '20.2 MB', installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_8dd2\\HPcu265.INF', infName: 'HPcu265.INF', modelName: 'HP Universal Printing PCL 6' }
  },
  {
    id: 'storeroom-hp', sort: 6, name: 'Store Room HP LaserJet', status: 'offline', statusLabel: 'Offline', flag: 'Did not answer last check',
    conn: { kind: 'network', ip: '192.168.1.45' }, wsd: false, offline: true,
    description: 'Windows cannot reach this printer at 192.168.1.45 right now. Check that it is turned on and connected. You can still reinstall it if you know the address will stay the same.',
    brand: 'HP', model: 'HP LaserJet Pro M404dn',
    driver: { name: 'HP Universal Print Driver PCL 6', version: '8.1.0.25560', date: '14 January 2026', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_5f11\\HPcu265.INF', generic: false, old: false },
    port: { name: 'IP_192.168.1.45', ip: '192.168.1.45', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Monochrome', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Ground floor, store room', comment: 'Store room LaserJet' }, jobs: [],
    catalog: { displayName: 'HP Universal Print Driver PCL 6', brand: 'HP', version: '8.2.0.26819', driverDate: '26 September 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_8dd2\\HPcu265.INF', infName: 'HPcu265.INF', modelName: 'HP Universal Printing PCL 6' }
  },
  {
    id: 'frontdesk-hp', sort: 7, name: 'Front Desk HP LaserJet', status: 'ready', statusLabel: 'Ready', flag: null,
    conn: { kind: 'network', ip: '192.168.1.42' }, wsd: false, offline: false,
    description: 'Windows finds this printer at 192.168.1.42. It is working and its driver is up to date. It is shared with other PCs as FrontDesk-HP.',
    brand: 'HP', model: 'HP LaserJet Pro M428fdw',
    driver: { name: 'HP Universal Print Driver PCL 6', version: '8.2.0.26819', date: '26 September 2026', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_8dd2\\HPcu265.INF', generic: false, old: false },
    port: { name: 'IP_192.168.1.42', ip: '192.168.1.42', portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Monochrome', collate: 'On' },
    share: { shared: true, shareName: 'FrontDesk-HP', location: 'First floor, front desk', comment: 'Reception LaserJet' }, jobs: [],
    catalog: { displayName: 'HP Universal Print Driver PCL 6', brand: 'HP', version: '8.2.0.26819', driverDate: '26 September 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\hpcu265.inf_amd64_8dd2\\HPcu265.INF', infName: 'HPcu265.INF', modelName: 'HP Universal Printing PCL 6' }
  },
  {
    id: 'printroom-hp', sort: 8, name: 'Print Room HP Color LaserJet', status: 'ready', statusLabel: 'Ready', flag: null,
    conn: { kind: 'connection', ip: null, sharePath: '\\\\PRINTSRV01\\HP-Color' }, wsd: false, offline: false, sharedFrom: 'PRINTSRV01',
    description: 'This printer is shared from PRINTSRV01. PrinterTool can reconnect it without changing the address.',
    brand: 'HP', model: 'HP Color LaserJet Enterprise M554',
    driver: { name: 'HP Universal Print Driver PCL 6', version: '8.2.0.26778', date: '26 September 2026', path: 'Provided by PRINTSRV01', generic: false, old: false },
    port: { name: '\\\\PRINTSRV01\\HP-Color', ip: null, portNumber: null, protocol: 'Shared printer', snmp: false, lprQueue: '' },
    config: { duplex: 'Two-sided, long edge', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Second floor, print room', comment: 'Colour printer from PRINTSRV01' }, jobs: [], catalog: null
  },
  {
    id: 'studio-kyocera', sort: 9, name: 'Studio Kyocera ECOSYS', status: 'ready', statusLabel: 'Ready', flag: null,
    conn: { kind: 'usb', ip: null }, wsd: false, offline: false,
    description: 'This printer is connected by USB. PrinterTool can reinstall the Kyocera driver and add the printer back to the same USB port.',
    brand: 'Kyocera', model: 'ECOSYS M3860idn',
    driver: { name: 'Kyocera KX Driver', version: '8.5.2405', date: '5 December 2024', path: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\oemsetup.inf_amd64_1c04\\OEMSETUP.INF', generic: false, old: false },
    port: { name: 'USB002', ip: null, portNumber: null, protocol: 'USB', snmp: false, lprQueue: '' },
    config: { duplex: 'One-sided', paper: 'A4', color: 'Color', collate: 'On' },
    share: { shared: false, shareName: '', location: 'Studio, design bench', comment: 'Studio printer' }, jobs: [],
    catalog: { displayName: 'Kyocera KX Driver', brand: 'Kyocera', version: '8.7.0917', driverDate: '17 September 2026', origin: 'saved', updated: '2026-12-14', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\oemsetup.inf_amd64_6a2b\\OEMSETUP.INF', infName: 'OEMSETUP.INF', modelName: 'ECOSYS M3860idn KX' }
  }
];
