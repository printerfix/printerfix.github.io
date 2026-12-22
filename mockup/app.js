(() => {
  'use strict';

  const ICONS = {
    printer: '<path d="M7 8V4h10v4"/><rect x="3" y="8" width="18" height="9" rx="2"/><path d="M7 14h10v6H7z"/><path d="M17 11h.01"/>',
    refresh: '<path d="M20 11a8 8 0 0 0-14.7-3.8L4 9m0-5v5h5"/><path d="M4 13a8 8 0 0 0 14.7 3.8L20 15m0 5v-5h-5"/>',
    chevronRight: '<path d="m9 6 6 6-6 6"/>',
    chevronDown: '<path d="m6 9 6 6 6-6"/>',
    chevronUp: '<path d="m6 15 6-6 6 6"/>',
    check: '<path d="m5 12.2 4.2 4.2L19 6.5"/>',
    alert: '<path d="M12 4 3.2 19.2h17.6z"/><path d="M12 9.4v4.4"/><circle cx="12" cy="16.6" r=".7" fill="currentColor" stroke="none"/>',
    close: '<path d="m6 6 12 12M18 6 6 18"/>',
    info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5.2"/><circle cx="12" cy="8" r=".8" fill="currentColor" stroke="none"/>',
    network: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c3 3.2 3 14.8 0 18M12 3c-3 3.2-3 14.8 0 18"/>',
    usb: '<path d="M12 21V4"/><path d="m8.5 7.5 3.5-4 3.5 4"/><path d="m12 14-4-2.2v-2M12 17l4-2.3v-2"/><circle cx="12" cy="20.5" r="1" fill="currentColor" stroke="none"/>',
    share: '<circle cx="6" cy="12" r="2.5"/><circle cx="18" cy="6" r="2.5"/><circle cx="18" cy="18" r="2.5"/><path d="m8.2 10.8 7.5-3.7M8.2 13.2l7.5 3.7"/>',
    folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2.5h8a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>',
    download: '<path d="M12 4v11m0 0 4-4m-4 4-4-4M4 20h16"/>',
    arrowLeft: '<path d="M19 12H5m6-6-6 6 6 6"/>',
    list: '<path d="M8 6h12M8 12h12M8 18h12"/><circle cx="4" cy="6" r=".9" fill="currentColor" stroke="none"/><circle cx="4" cy="12" r=".9" fill="currentColor" stroke="none"/><circle cx="4" cy="18" r=".9" fill="currentColor" stroke="none"/>',
    rollback: '<path d="M4 4v6h6"/><path d="M5.3 15a7.5 7.5 0 1 0 1.5-8.2L4 10"/>',
    clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3.2 2"/>',
    shield: '<path d="M12 3 5 6v5c0 4.4 3 8 7 10 4-2 7-5.6 7-10V6z"/><path d="m9 12 2.2 2.2L15.2 10"/>',
    broadcast: '<circle cx="12" cy="12" r="1.5" fill="currentColor" stroke="none"/><path d="M8.2 15.8a5.4 5.4 0 0 1 0-7.6m7.6 0a5.4 5.4 0 0 1 0 7.6M5.4 18.6a9.4 9.4 0 0 1 0-13.2m13.2 0a9.4 9.4 0 0 1 0 13.2"/>',
    monitor: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
    globe: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c2.8 3.2 2.8 14.8 0 18M12 3c-2.8 3.2-2.8 14.8 0 18"/>'
  };
  const icon = (name, cls = '') => `<svg class="ic ${cls}" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round">${ICONS[name] || ''}</svg>`;
  const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const deep = (v) => structuredClone(v);
  const cloneInitial = () => deep(INITIAL_PRINTERS);
  const TONE = { attention: 'amber', stuck: 'red', offline: 'slate', ready: 'green', removed: 'gray' };
  const CAPTURE_FIELDS = ['status', 'statusLabel', 'flag', 'description', 'conn', 'wsd', 'offline', 'driver', 'port', 'config', 'share', 'jobs', 'catalog', 'removed', 'sharedFrom', 'brand'];
  const state = { printers: cloneInitial(), selectedId: 'canon-office', screen: 'main', flow: null, moreOpen: false, drawer: null, modal: null, toast: null, toastTimer: null, prototype: { failNext: false }, focusNext: false };

  function captureState(p) {
    const out = {};
    CAPTURE_FIELDS.forEach((k) => { if (p[k] !== undefined) out[k] = deep(p[k]); });
    return out;
  }
  function applyState(p, saved) {
    CAPTURE_FIELDS.forEach((k) => { if (saved[k] !== undefined) p[k] = deep(saved[k]); else delete p[k]; });
    p.removed = !!saved.removed;
  }
  function getPrinter(id = state.selectedId) { return state.printers.find((p) => p.id === id); }
  function timeNow() { return new Date().toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }); }
  function stampNow() { const d = new Date(); const z = (n) => String(n).padStart(2, '0'); return `${d.getFullYear()}${z(d.getMonth() + 1)}${z(d.getDate())}-${z(d.getHours())}${z(d.getMinutes())}`; }
  function folderFor(p) { return `${SNAP_FOLDER}${p.id}\\${stampNow()}\\`; }
  function pill(p, extra = '') { return `<span class="status-pill pill-${TONE[p.status] || 'gray'} ${extra}"><span class="dot"></span>${esc(p.statusLabel || p.status)}</span>`; }

  function connLabel(p) {
    if (p.removed) return 'Removed from this PC';
    if (p.conn.kind === 'usb') return 'USB';
    if (p.conn.kind === 'connection') return 'Shared from another PC';
    if (p.conn.kind === 'network' && p.share.shared) return 'Shared from this PC';
    if (p.conn.kind === 'network') return 'Network';
    return 'Local';
  }
  function connAddress(p) {
    if (p.removed) return 'Saved settings kept';
    if (p.conn.kind === 'connection') return p.conn.sharePath;
    if (p.conn.kind === 'network') return p.conn.ip || 'Address not found';
    return p.port.name;
  }
  function sortedPrinters() {
    const group = { attention: 0, stuck: 1, offline: 2, ready: 3, removed: 4 };
    return [...state.printers].sort((a, b) => (group[a.status] - group[b.status]) || (a.sort - b.sort));
  }
  function driverLetter(name) { return name === 'Other' ? '?' : (name ? name[0].toUpperCase() : '?'); }

  function driverFromCatalog(p, c) {
    return c ? { displayName: c.displayName, brand: c.brand || p.brand, version: c.version, driverDate: c.driverDate, origin: c.origin, updated: c.updated, needsDownload: c.needsDownload, size: c.size, installedPath: c.installedPath, infName: c.infName, modelName: c.modelName || c.displayName, choice: 'catalog' } : null;
  }
  function driverFromChoice(p, choice) {
    if (choice === 'manual') return { displayName: 'Xerox VersaLink C405 GPD', brand: 'Xerox', version: '5.0', driverDate: '18 March 2024', origin: 'folder', needsDownload: false, size: null, installedPath: 'C:\\Windows\\System32\\DriverStore\\FileRepository\\xrxv405.inf_amd64_2c91\\xrxv405.inf', infName: 'xrxv405.inf', modelName: 'Xerox VersaLink C405 GPD', choice: 'manual', folder: 'C:\\Drivers\\Xerox\\VersaLink_C405' };
    if (choice === 'saved') {
      const d = (p._savedState && p._savedState.driver) || p.driver;
      return { displayName: d.name, brand: p.brand === 'Other' ? 'Xerox' : p.brand, version: d.version, driverDate: d.date, origin: 'savedCopy', needsDownload: false, size: null, installedPath: d.path, infName: '', modelName: d.name, choice: 'saved' };
    }
    return null;
  }
  function resolveDriver(p, f) {
    if (f.driverChoice === 'saved' || f.driverChoice === 'manual') return driverFromChoice(p, f.driverChoice);
    return driverFromCatalog(p, p.catalog);
  }
  function sourceShort(d) {
    if (!d) return '';
    if (d.choice === 'saved') return 'Kept from this PC. Ready now.';
    if (d.choice === 'manual') return `Chosen folder: ${d.folder}`;
    if (d.choice === 'snapshot') return 'From the saved copy on this PC.';
    const list = d.origin === 'online' ? 'online driver list' : 'saved driver list';
    return `From the ${list} (updated ${d.updated})`;
  }
  function sourceFooter(d) {
    if (!d) return 'Not chosen yet.';
    if (d.choice === 'saved') return 'Your saved driver, kept on this PC';
    if (d.choice === 'manual') return `${d.brand}, from the folder you chose`;
    if (d.choice === 'snapshot') return 'The saved driver on this PC';
    const list = d.origin === 'online' ? 'online driver list' : 'saved driver list';
    return `${d.brand}, from the ${list} (updated ${d.updated})`;
  }

  function addPhrase(conn, plan) {
    if (conn.kind === 'usb') return 'on the same USB port';
    if (conn.kind === 'connection') return `to ${conn.sharePath}`;
    if (plan.convertWsd) return plan.targetIp ? `at ${plan.targetIp}` : 'at a fixed network address';
    if (conn.kind === 'network') return `at ${plan.targetIp}`;
    return 'on the same port';
  }
  function addLabels(conn, plan, p) {
    if (conn.kind === 'usb') return { done: 'Added the printer back on the USB port', active: 'Adding the printer back on the USB port...', pending: 'Adding the printer back on the USB port' };
    if (conn.kind === 'connection') return { done: `Reconnected to ${conn.sharePath}`, active: `Reconnecting to ${conn.sharePath}...`, pending: `Reconnecting to ${conn.sharePath}` };
    if (conn.kind === 'network' && plan.targetIp) return { done: `Added the printer at ${plan.targetIp}`, active: `Adding the printer at ${plan.targetIp}...`, pending: `Adding the printer at ${plan.targetIp}` };
    return { done: 'Added the printer back', active: 'Adding the printer back...', pending: 'Adding the printer back' };
  }
  function mkStep(key, doneLabel, activeLabel, pendingLabel, safe, time) { return { key, doneLabel, activeLabel, pendingLabel: pendingLabel || doneLabel, safe, time }; }
  function stepStatusOf(step, i, current, failedAt) { if (failedAt === i) return 'failed'; if (i < current) return 'done'; if (i === current) return 'active'; return 'pending'; }
  function stepLabel(step, status) { return status === 'done' || status === 'failed' ? step.doneLabel : status === 'active' ? step.activeLabel : step.pendingLabel; }
  function stepTitle(labels, safe, time, key) { return mkStep(key, labels.done, labels.active, labels.pending, safe, time); }

  function techFor(key, p, plan) {
    const d = plan.driver;
    const model = d ? (d.modelName || d.displayName) : '';
    const ip = plan.targetIp || (plan.mode === 'rollback' ? 'discovery port' : '192.168.1.40');
    const portName = plan.targetPortName || (plan.targetIp ? `IP_${plan.targetIp}` : 'WSD port');
    const q = `"${p.name}"`;
    switch (key) {
      case 'save': return `SnapshotService.CaptureAsync(${q}) → snapshot.json written and verified`;
      case 'driver': return plan.mode === 'rollback' ? `SnapshotService.RestoreDriverAsync(${q}) → old driver package exported from snapshot` : !d ? `DriverCatalogService.ResolveAsync("${p.model}") → no safe driver selected yet` : d.needsDownload ? `DriverFetchService.AcquireAsync("${d.displayName}") → checksum and signature valid; ${d.infName || 'INF'} parsed` : `DriverCatalogService.ResolveAsync("${p.model}") → ${d.displayName} ${d.version}; package valid`;
      case 'jobs': return `PrintJobService.ClearAsync(${q}) → 0 jobs remain`;
      case 'remove': return p.conn.kind === 'connection' ? `Remove-Printer -Name ${q} → exit 0` : `Remove-Printer -Name ${q} → exit 0; Get-Printer confirms it is gone`;
      case 'install': return `pnputil /add-driver "${(d && d.infName) || 'driver.inf'}"; Add-PrinterDriver -Name "${model}" → exit 0`;
      case 'add': if (p.conn.kind === 'connection') return `Add-Printer -ConnectionName "${p.conn.sharePath}" → exit 0`; if (p.conn.kind === 'usb') return `Add-Printer -Name ${q} -DriverName "${model}" -PortName "${plan.isReinstall ? plan.saved.port.name : p.port.name}" → exit 0`; return `Add-PrinterPort -Name "${portName}" -PrinterHostAddress "${ip}" -PortNumber 9100; Add-Printer -Name ${q} -DriverName "${model}" -PortName "${portName}" → exit 0`;
      case 'connect': return `Add-Printer -ConnectionName "${p.conn.sharePath || plan.saved.conn.sharePath}" → exit 0`;
      case 'cleanup': return `Remove-PrinterPort -Name "${p.port.name}" → exit 0; pnputil /delete-driver oemNN.inf /uninstall → exit 0`;
      case 'settings': return `Set-Printer; Set-PrintConfiguration → restored ${p.share.shared ? '5' : '4'} of ${p.share.shared ? '5' : '4'} values`;
      default: return `Get-Printer; Get-PrinterPort; Get-PrintConfiguration → queue present; settings match`;
    }
  }

  function buildPlan(p, f) {
    const mode = f.mode, isRemove = mode === 'removeOnly', isReinstall = mode === 'reinstall', isConn = p.conn.kind === 'connection', isUsb = p.conn.kind === 'usb';
    const saved = f.savedState || (p.removed && p.snapshot ? p.snapshot.saved : captureState(p));
    const baseConn = isReinstall ? saved.conn : p.conn;
    const convertWsd = (mode === 'fix' && p.wsd) || (mode === 'reinstall' && p.wsd && !saved.conn.ip);
    const targetIp = convertWsd ? (f.wsdCheckedIp || saved.conn.ip || null) : (isReinstall ? (saved.conn.ip || saved.port.ip || null) : (p.conn.ip || p.port.ip || null));
    let driver = null, driverHelp = false;
    if (!isRemove && !isConn) {
      if (isReinstall) {
        const d = saved.driver;
        driver = { displayName: d.name, brand: saved.brand || p.brand, version: d.version, driverDate: d.date, origin: 'snapshot', needsDownload: false, size: null, installedPath: d.path, infName: '', modelName: d.name, choice: 'snapshot' };
      } else {
        driver = resolveDriver(p, f);
        driverHelp = !p.catalog;
      }
    }
    const wsdNeedsIp = convertWsd && !targetIp;
    const offlineBlocked = !!p.offline && !isReinstall && !isRemove && !f.overrideOffline;
    const targetPortName = isReinstall ? saved.port.name : (convertWsd && targetIp ? `IP_${targetIp}` : p.port.name);
    const shared = (isReinstall ? saved.share : p.share).shared;
    const shareName = (isReinstall ? saved.share : p.share).shareName;
    const jobsCount = isReinstall ? saved.jobs.length : p.jobs.length;
    const plan = { mode, isRemove, isReinstall, isConn, isUsb, convertWsd, wsdNeedsIp, offlineBlocked, targetIp, targetPortName, driver, driverHelp, saved, shared, shareName, jobsCount, savedConn: baseConn, steps: [], tips: [], progressSteps: [] };
    plan.failKey = isConn ? (isRemove ? 'remove' : 'connect') : isRemove ? 'remove' : isReinstall ? 'add' : 'install';

    // Check steps
    if (isRemove) {
      plan.steps.push({ text: 'Save this printer\'s settings and current driver.' });
      if (jobsCount) plan.steps.push({ text: 'Clear the stuck print job.', note: 'The job is moved to a safe folder, not deleted.' });
      plan.steps.push({ text: 'Remove the printer from this PC.' });
      if (!isConn) plan.steps.push({ text: 'Remove the unused driver and network port.', note: isUsb ? 'The USB port stays in place.' : 'Anything still used by another printer is kept.' });
    } else if (isConn) {
      if (isReinstall) {
        plan.steps.push({ text: `Reconnect to ${saved.conn.sharePath}.` }, { text: 'Put back the paper, duplex, and color settings.' }, { text: 'Check the printer.' });
      } else {
        plan.steps.push({ text: 'Save this printer\'s connection settings.' }, { text: 'Remove the printer connection from this PC.' }, { text: `Reconnect to ${p.conn.sharePath}.` }, { text: 'Put back the paper, duplex, and color settings.' });
      }
    } else if (isReinstall) {
      plan.steps.push({ text: `Use the saved ${driver.displayName}, version ${driver.version}.` }, { text: `Add the printer back ${addPhrase(baseConn, plan)}.` }, { text: 'Put back the paper, duplex, and color settings.' }, { text: 'Check the printer.' });
    } else {
      plan.steps.push({ text: 'Save this printer\'s settings and current driver.' });
      if (jobsCount) plan.steps.push({ text: 'Clear the stuck print job.', note: 'The job is moved to a safe folder, not deleted.' });
      plan.steps.push({ text: 'Remove the printer from this PC.' });
      plan.steps.push({ text: driver ? `Install ${driver.displayName}, version ${driver.version}.` : 'Install a recent driver for this printer.', note: !driver && driverHelp ? 'Choose a driver source above first.' : '' });
      plan.steps.push({ text: `Add the printer again ${addPhrase(baseConn, plan)}.`, note: convertWsd && targetIp ? 'It will use a fixed network address instead of Windows network discovery.' : '' });
      plan.steps.push({ text: 'Put back the paper, duplex, and color settings.' });
      if (shared) plan.steps.push({ text: `Share it again as ${shareName}.` });
    }

    // Good-to-know tips
    const tips = plan.tips;
    if (isRemove) {
      if (isConn) tips.push({ tone: 'info', text: 'Other PCs that use this shared printer are not changed.' });
      tips.push({ tone: 'info', text: 'The printer will be unavailable on this PC until you add it back.' });
      if (jobsCount) tips.push({ tone: 'warn', text: 'One stuck print job will be cleared first.' });
    } else {
      if (convertWsd) {
        if (targetIp) tips.push({ tone: 'ok', text: `The printer answered at ${targetIp}.` });
        tips.push({ tone: 'info', text: 'The printer will switch from Windows network discovery to a fixed network address.' });
      } else if (baseConn.kind === 'network' && p.offline && !isReinstall) {
        tips.push({ tone: 'warn', text: `The printer does not answer at ${baseConn.ip} right now.` });
      } else if (baseConn.kind === 'network' && !isConn) {
        tips.push({ tone: 'ok', text: `The printer is reachable at ${plan.targetIp || saved.conn.ip}.` });
      }
      if (isUsb) tips.push({ tone: 'ok', text: 'The USB port will not be changed.' }, { tone: 'info', text: 'Keep the printer turned on and connected by USB.' });
      if (isConn) tips.push({ tone: 'ok', text: `The driver stays on ${p.sharedFrom}. Nothing is installed on this PC.` }, { tone: 'ok', text: 'Other PCs that use this shared printer are not changed.' });
      if (shared) tips.push({ tone: 'ok', text: `The share name ${shareName} will be kept.` });
      if (isReinstall) tips.push({ tone: 'info', text: 'The saved driver and settings are on this PC.' });
      else if (!isConn) tips.push({ tone: 'ok', text: driverHelp && !driver ? 'Your old driver is saved and ready to use.' : 'The old driver is not used by another printer.' });
      if (jobsCount && !isRemove && !isReinstall) tips.push({ tone: 'warn', text: 'One stuck print job will be cleared first.' });
      if (p.status === 'ready' && !isReinstall) tips.push({ tone: 'info', text: 'This printer already looks healthy. Reinstalling can still help with print quality or old settings.' });
      tips.push({ tone: 'info', text: isConn ? 'Only this PC\'s connection changes.' : 'Printing on this PC stops for about 1–3 minutes.' });
    }

    // Progress steps
    const ps = [];
    if (isRemove) {
      ps.push(mkStep('save', 'Saved printer settings', 'Saving printer settings...', 'Saved printer settings', true, '0.4s'));
      ps.push(mkStep('jobs', jobsCount ? 'Cleared the stuck print job' : 'Removed old print jobs', jobsCount ? 'Clearing the stuck print job...' : 'Removing old print jobs...', jobsCount ? 'Cleared the stuck print job' : 'Removed old print jobs', true, '0.2s'));
      ps.push(mkStep('remove', isConn ? 'Removed the printer connection' : 'Removed the printer', isConn ? 'Removing the printer connection...' : 'Removing the printer...', isConn ? 'Removing the printer connection' : 'Removing the printer', false, '0.6s'));
      if (!isConn) ps.push(mkStep('cleanup', 'Removed the unused driver and port', 'Removing the unused driver and port...', 'Removing the unused driver and port', false, '0.7s'));
      ps.push(mkStep('verify', 'Checked the result', 'Checking the result...', 'Checked the result', false, '0.3s'));
    } else if (isConn) {
      if (isReinstall) {
        ps.push(mkStep('save', 'Read saved settings', 'Reading saved settings...', 'Reading saved settings', true, '0.2s'));
        ps.push(stepTitle(addLabels(baseConn, plan, p), false, '0.4s', 'connect'));
        ps.push(mkStep('settings', 'Put back your settings', 'Putting back your settings...', 'Putting back your settings', false, '0.3s'));
        ps.push(mkStep('verify', 'Checked the result', 'Checking the result...', 'Checked the result', false, '0.3s'));
      } else {
        ps.push(mkStep('save', 'Saved connection settings', 'Saving connection settings...', 'Saved connection settings', true, '0.4s'));
        ps.push(mkStep('remove', 'Removed the printer connection', 'Removing the printer connection...', 'Removing the printer connection', false, '0.5s'));
        ps.push(stepTitle(addLabels(baseConn, plan, p), false, '0.4s', 'connect'));
        ps.push(mkStep('settings', 'Put back your settings', 'Putting back your settings...', 'Putting back your settings', false, '0.3s'));
        ps.push(mkStep('verify', 'Checked the result', 'Checking the result...', 'Checked the result', false, '0.3s'));
      }
    } else if (isReinstall) {
      const add = addLabels(baseConn, plan, p);
      ps.push(mkStep('save', 'Read saved settings', 'Reading saved settings...', 'Reading saved settings', true, '0.2s'));
      ps.push(mkStep('driver', 'Prepared the saved driver', 'Preparing the saved driver...', 'Preparing the saved driver', true, '0.6s'));
      ps.push(mkStep('add', add.done, add.active, add.pending, false, '0.5s'));
      ps.push(mkStep('settings', 'Put back your settings', 'Putting back your settings...', 'Putting back your settings', false, '0.3s'));
      ps.push(mkStep('verify', 'Checked the result', 'Checking the result...', 'Checked the result', false, '0.3s'));
    } else {
      const add = addLabels(baseConn, plan, p);
      const brand = driver ? driver.brand : p.brand;
      const needDl = !!(driver && driver.needsDownload);
      ps.push(mkStep('save', 'Saved printer settings', 'Saving printer settings...', 'Saved printer settings', true, '0.4s'));
      ps.push(mkStep('driver', needDl ? `Downloaded and checked the ${brand} driver` : `Checked the saved ${brand} driver`, needDl ? `Downloading and checking the ${brand} driver...` : `Checking the saved ${brand} driver...`, needDl ? `Downloaded and checked the ${brand} driver` : `Checked the saved ${brand} driver`, true, needDl ? '3.2s' : '0.6s'));
      ps.push(mkStep('jobs', jobsCount ? 'Cleared the stuck print job' : 'Removed old print jobs', jobsCount ? 'Clearing the stuck print job...' : 'Removing old print jobs...', jobsCount ? 'Cleared the stuck print job' : 'Removed old print jobs', true, '0.2s'));
      ps.push(mkStep('remove', 'Removed the printer', 'Removing the printer...', 'Removing the printer', false, '0.6s'));
      ps.push(mkStep('install', 'Installed the new driver', 'Installing the new driver...', 'Installing the new driver', false, '1.1s'));
      ps.push(mkStep('add', add.done, add.active, add.pending, false, '0.5s'));
      ps.push(mkStep('settings', 'Put back your settings', 'Putting back your settings...', 'Putting back your settings', false, '0.3s'));
      ps.push(mkStep('verify', 'Checked the result', 'Checking the result...', 'Checking the result', false, '0.3s'));
    }
    ps.forEach((s) => { s.tech = techFor(s.key, p, plan); });
    plan.progressSteps = ps;

    // Start state and footer
    plan.canStart = true; plan.hint = '';
    if (driverHelp && !driver && !isRemove) { plan.canStart = false; plan.hint = 'Choose a driver source above to continue.'; }
    if (wsdNeedsIp && !isRemove) { plan.canStart = false; plan.hint = 'Enter and check the printer\'s address to continue.'; }
    if (offlineBlocked && !isRemove) { plan.canStart = false; plan.hint = 'Confirm that the address will stay the same to continue.'; }
    plan.primaryLabel = isRemove ? 'Remove printer' : isReinstall ? 'Reinstall printer' : (driver && driver.needsDownload ? 'Download and start' : 'Start');
    if (isRemove) plan.metaDriver = 'Not included. Saved settings stay on this PC.';
    else if (isConn) plan.metaDriver = `Not needed. The driver stays on ${p.sharedFrom}.`;
    else plan.metaDriver = sourceFooter(driver);
    plan.metaLabel = isReinstall ? 'Saved driver' : isConn && !isRemove ? 'New driver' : isRemove ? 'Reinstall' : 'New driver';
    plan.folder = folderFor(p);
    return plan;
  }

  function doneRowsFor(p, plan) {
    const conn = plan.isReinstall ? plan.saved.conn : p.conn;
    let addText;
    if (conn.kind === 'connection') addText = `Printer connection restored to ${conn.sharePath}`;
    else if (conn.kind === 'usb') addText = 'Printer added again on the same USB port';
    else if (plan.targetIp) addText = `Printer added at ${plan.targetIp}`;
    else addText = 'Printer added again';
    const rows = [{ icon: 'check', text: addText }];
    if (plan.isConn) {
      rows.push({ icon: 'check', text: 'Paper, duplex, and color settings restored' });
      rows.push({ icon: 'check', text: `Driver: stays on ${p.sharedFrom}. Nothing was installed on this PC.` });
    } else {
      rows.push({ icon: 'check', text: plan.shared ? 'Duplex, paper size, color, and sharing restored' : 'Duplex, paper size, and color settings restored', note: plan.shared ? `Shared again as ${plan.shareName}.` : '' });
      const d = plan.driver || { displayName: p.driver.name, version: p.driver.version };
      const note = d.choice === 'saved' ? 'The saved driver was kept.' : d.choice === 'manual' ? 'Installed from the folder you chose.' : '';
      rows.push({ icon: 'check', text: `Driver: ${d.displayName}, version ${d.version}`, note });
    }
    return rows;
  }
  function healthyDescription(out) {
    if (out.conn.kind === 'connection') return `This printer is shared from ${out.sharedFrom}. Its connection and settings are up to date.`;
    if (out.conn.kind === 'usb') return 'This printer is connected by USB. Its driver and settings are up to date.';
    return `Windows finds this printer at ${out.conn.ip}. Its driver and settings are up to date.` + (out.share.shared ? ` It is shared with other PCs as ${out.share.shareName}.` : '');
  }
  function makeSnapshot(p, saved, mode, detail, folder) { return { date: `Today, ${timeNow()}`, mode, detail, folder, saved: deep(saved) }; }
  function previewResult(p, f, plan) {
    const out = deep(p);
    const saved = deep(f.savedState || p.snapshot?.saved || captureState(p));
    if (plan.isReinstall) {
      applyState(out, saved);
      out.removed = false; out.jobs = []; out.status = 'ready'; out.statusLabel = 'Ready'; out.flag = null;
      out._savedState = saved;
      out.description = healthyDescription(out);
      out.snapshot = makeSnapshot(out, saved, 'Reinstalled', `${out.driver.name} ${out.driver.version}`, plan.folder);
      return out;
    }
    out.removed = false; out._savedState = saved;
    if (plan.convertWsd && plan.targetIp) {
      out.wsd = false;
      out.conn = { ...out.conn, ip: plan.targetIp };
      out.port = { ...out.port, name: `IP_${plan.targetIp}`, ip: plan.targetIp, portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' };
    }
    if (plan.driver && !plan.isConn) {
      out.driver = { ...out.driver, name: plan.driver.displayName, version: plan.driver.version, date: plan.driver.driverDate, path: plan.driver.installedPath, generic: false, old: false };
      if (out.catalog && plan.driver.choice === 'catalog') out.catalog = { ...out.catalog, needsDownload: false };
    }
    out.status = 'ready'; out.statusLabel = 'Ready'; out.flag = null; out.jobs = [];
    out.description = healthyDescription(out);
    out.snapshot = makeSnapshot(out, saved, 'Fixed', plan.driver ? `${plan.driver.displayName} ${plan.driver.version}` : 'Connection restored', plan.folder);
    return out;
  }
  function applySuccessLive(p, f, plan) {
    const saved = deep(f.savedState || captureState(p));
    const folder = plan.folder || folderFor(p);
    if (plan.isReinstall) {
      applyState(p, saved);
      p.removed = false; p.jobs = []; p.status = 'ready'; p.statusLabel = 'Ready'; p.flag = null;
      p._savedState = deep(saved);
      p.description = healthyDescription(p);
      p.snapshot = makeSnapshot(p, saved, 'Reinstalled', `${p.driver.name} ${p.driver.version}`, folder);
      return p;
    }
    p.removed = false; p._savedState = deep(saved);
    if (plan.convertWsd && plan.targetIp) {
      p.wsd = false;
      p.conn = { ...p.conn, ip: plan.targetIp };
      p.port = { ...p.port, name: `IP_${plan.targetIp}`, ip: plan.targetIp, portNumber: 9100, protocol: 'Raw (TCP)', snmp: true, lprQueue: '' };
    }
    if (plan.driver && !plan.isConn) {
      p.driver = { ...p.driver, name: plan.driver.displayName, version: plan.driver.version, date: plan.driver.driverDate, path: plan.driver.installedPath, generic: false, old: false };
      if (p.catalog && plan.driver.choice === 'catalog') p.catalog = { ...p.catalog, needsDownload: false };
    }
    p.status = 'ready'; p.statusLabel = 'Ready'; p.flag = null; p.jobs = [];
    p.description = healthyDescription(p);
    p.snapshot = makeSnapshot(p, saved, 'Fixed', plan.driver ? `${plan.driver.displayName} ${plan.driver.version}` : 'Connection restored', folder);
    return p;
  }

  function newFlow(p, mode, opts = {}) {
    const saved = mode === 'reinstall' ? (p.snapshot?.saved || p._savedState || captureState(p)) : captureState(p);
    return { printerId: p.id, mode, savedState: deep(saved), driverChoice: opts.driverChoice || null, wsdInput: '', wsdCheckedIp: '', wsdState: 'idle', wsdError: '', overrideOffline: false, wuNote: false, detailsOpen: false, testState: 'idle', testIssue: null, isPreview: !!opts.preview, pausedPreview: false, failIndex: -1, failedAt: null, currentStep: 0, timer: null, cancelRequested: false, activePlan: null, progressSteps: [], previewResult: null, supportOpen: false };
  }
  function failIndexFor(plan) { const steps = plan.progressSteps; let i = steps.findIndex((s) => s.key === plan.failKey); if (i < 0) i = steps.findIndex((s) => !s.safe); return i < 0 ? Math.max(0, steps.length - 2) : i; }

  function openCheck(id, mode) {
    const p = getPrinter(id); if (!p) return;
    clearFlowTimer();
    state.selectedId = id; state.moreOpen = false; state.drawer = null; state.modal = null;
    state.flow = newFlow(p, mode, { preview: mode !== 'reinstall' ? false : false });
    state.screen = 'check'; state.focusNext = true; renderAll();
  }
  function updateFlowPlan() { const p = getPrinter(state.flow.printerId); state.flow.activePlan = buildPlan(p, state.flow); state.flow.progressSteps = state.flow.activePlan.progressSteps; }

  function startFlowFromCheck() {
    const f = state.flow; if (!f) return; const p = getPrinter(f.printerId); if (!p) return;
    updateFlowPlan();
    if (!f.activePlan.canStart) return;
    f.failIndex = state.prototype.failNext && f.mode !== 'rollback' ? failIndexFor(f.activePlan) : -1;
    if (state.prototype.failNext) state.prototype.failNext = false;
    f.pausedPreview = false; f.isPreview = false; f.currentStep = 0; f.cancelRequested = false; f.failedAt = null;
    state.screen = 'progress'; state.focusNext = false; renderAll(); scheduleAdvance(680);
  }
  function clearFlowTimer() { if (state.flow && state.flow.timer) { clearTimeout(state.flow.timer); state.flow.timer = null; } }
  function scheduleAdvance(delay = 620) {
    const f = state.flow; if (!f) return;
    clearFlowTimer();
    const willFail = f.failIndex === f.currentStep;
    f.timer = setTimeout(() => {
      if (state.flow !== f || state.screen !== 'progress') return;
      if (willFail) { failFlow(f); return; }
      f.currentStep += 1;
      if (f.currentStep >= f.progressSteps.length) { finishFlow(f); return; }
      renderAll(); scheduleAdvance();
    }, delay);
  }
  function failFlow(f) {
    clearFlowTimer();
    const p = getPrinter(f.printerId);
    f.failedAt = f.currentStep; f.pausedPreview = false; f.failedPlan = f.activePlan;
    if (!f.isPreview && p) {
      p.removed = true; p.status = 'removed'; p.statusLabel = 'Removed'; p.flag = null; p.jobs = [];
      p._savedState = deep(f.savedState);
      p.description = 'This printer was removed from this PC, but the repair did not finish. Its saved settings are ready.';
      p.snapshot = makeSnapshot(p, f.savedState, 'Repair stopped', 'Roll back or try again', folderFor(p));
    }
    if (state.prototype.failNext) state.prototype.failNext = false;
    state.screen = 'help'; state.focusNext = true; renderAll();
  }
  function finishFlow(f) {
    clearFlowTimer(); const p = getPrinter(f.printerId); if (!p) return;
    if (f.mode === 'rollback') {
      const saved = f.savedState || p._savedState || p.snapshot?.saved;
      if (saved) { applyState(p, saved); p.removed = false; p._savedState = deep(saved); p.snapshot = makeSnapshot(p, saved, 'Rolled back', 'Old settings restored', folderFor(p)); }
      state.flow = null; state.screen = 'main'; renderAll(); showToast('Old printer settings restored.'); return;
    }
    const plan = f.activePlan;
    if (f.mode === 'removeOnly') {
      const saved = deep(f.savedState);
      p._savedState = saved; p.removed = true; p.status = 'removed'; p.statusLabel = 'Removed'; p.flag = null; p.jobs = [];
      p.description = 'This printer was removed from this PC. Its settings and old driver are saved if you want to add it back.';
      p.snapshot = makeSnapshot(p, saved, 'Removed only', 'No reinstall', plan.folder);
      state.flow = null; state.screen = 'main'; state.focusNext = true; renderAll(); showToast(`${p.name} was removed. Saved settings are kept.`); return;
    }
    applySuccessLive(p, f, plan);
    f.testState = 'idle'; f.testIssue = null; f.supportOpen = false; f.currentStep = f.progressSteps.length;
    state.selectedId = p.id; state.flow = f; state.screen = 'done'; state.focusNext = true; renderAll();
  }

  // Rollback
  function rollbackSteps(p, saved) {
    const conn = saved.conn;
    let add;
    if (conn.kind === 'connection') add = { done: `Reconnected to ${conn.sharePath}`, active: `Reconnecting to ${conn.sharePath}...`, pending: `Reconnecting to ${conn.sharePath}` };
    else if (conn.kind === 'usb') add = { done: 'Added the printer back on the USB port', active: 'Adding the printer back on the USB port...', pending: 'Adding the printer back on the USB port' };
    else { const ip = conn.ip || saved.port.ip; add = ip ? { done: `Added the printer at ${ip}`, active: `Adding the printer at ${ip}...`, pending: `Adding the printer at ${ip}` } : { done: 'Added the printer back on its discovery port', active: 'Adding the printer back on its discovery port...', pending: 'Adding the printer back on its discovery port' }; }
    const steps = [
      mkStep('save', 'Read saved settings', 'Reading saved settings...', 'Read saved settings', true, '0.3s'),
      mkStep('driver', 'Restored the old driver', 'Restoring the old driver...', 'Restoring the old driver', false, '0.9s'),
      mkStep(conn.kind === 'connection' ? 'connect' : 'add', add.done, add.active, add.pending, false, '0.5s'),
      mkStep('settings', 'Put back your settings', 'Putting back your settings...', 'Putting back your settings', false, '0.3s'),
      mkStep('verify', 'Checked the result', 'Checking the result...', 'Checked the result', false, '0.3s')
    ];
    steps.forEach((s) => { s.tech = techFor(s.key, p, { mode: 'rollback', driver: null, saved, isReinstall: true, targetIp: conn.ip || saved.port.ip, targetPortName: saved.port.name }); });
    return steps;
  }
  function startRollbackFlow(p, saved) {
    clearFlowTimer(); state.moreOpen = false; state.modal = null; state.drawer = null;
    const f = newFlow(p, 'rollback', { preview: false });
    f.savedState = deep(saved || p._savedState || p.snapshot?.saved || captureState(p));
    f.progressSteps = rollbackSteps(p, f.savedState); f.failIndex = -1; f.currentStep = 0;
    state.selectedId = p.id; state.flow = f; state.screen = 'progress'; renderAll(); scheduleAdvance(680);
  }
  function requestRollback(p) {
    state.moreOpen = false;
    const saved = p._savedState || p.snapshot?.saved;
    if (!saved) { renderAll(); showToast('There are no saved settings for this printer yet.'); return; }
    if (p.removed) { startRollbackFlow(p, saved); return; }
    state.modal = { type: 'confirm-rollback', printerId: p.id, checked: false }; renderAll();
  }

  // Prototype navigation
  function goMain(toast) {
    clearFlowTimer(); state.flow = null; state.screen = 'main'; state.moreOpen = false; state.drawer = null; state.modal = null; state.focusNext = true; renderAll(); if (toast) showToast(toast);
  }
  function previewFlow(screen) {
    clearFlowTimer(); state.moreOpen = false; state.drawer = null; state.modal = null;
    let p = getPrinter(state.selectedId) || getPrinter('canon-office');
    state.selectedId = p.id;
    const mode = p.removed ? 'reinstall' : 'fix';
    const f = newFlow(p, mode, { preview: true });
    if (p.conn.kind !== 'connection' && !p.catalog) f.driverChoice = 'saved';
    state.flow = f;
    f.activePlan = buildPlan(p, f); f.progressSteps = f.activePlan.progressSteps;
    if (screen === 'check') {
      state.screen = 'check';
    } else if (screen === 'progress') {
      if (f.activePlan.convertWsd && !f.activePlan.targetIp) { f.wsdCheckedIp = '192.168.1.44'; f.wsdState = 'ok'; f.activePlan = buildPlan(p, f); f.progressSteps = f.activePlan.progressSteps; }
      const idx = Math.min(failIndexFor(f.activePlan), f.progressSteps.length - 2);
      f.currentStep = Math.max(1, Math.min(3, idx));
      f.pausedPreview = true; state.screen = 'progress';
    } else if (screen === 'done') {
      if (f.activePlan.convertWsd && !f.activePlan.targetIp) { f.wsdCheckedIp = '192.168.1.44'; f.wsdState = 'ok'; f.activePlan = buildPlan(p, f); f.progressSteps = f.activePlan.progressSteps; }
      f.previewResult = previewResult(p, f, f.activePlan); state.screen = 'done';
    } else {
      f.failIndex = failIndexFor(f.activePlan); f.failedAt = f.failIndex; f.failedPlan = f.activePlan; state.screen = 'help';
    }
    state.focusNext = false; renderAll();
  }
  function resumePreview() {
    const f = state.flow; if (!f || !f.pausedPreview) return;
    f.pausedPreview = false; f.isPreview = false;
    if (state.prototype.failNext) { f.failIndex = failIndexFor(f.activePlan); state.prototype.failNext = false; }
    renderAll(); scheduleAdvance(700);
  }
  function switchPreview(screen) {
    state.prototype.failNext = state.prototype.failNext;
    if (screen === 'main') { goMain(); return; }
    previewFlow(screen);
  }
  function resetDemo() {
    clearFlowTimer(); state.printers = cloneInitial(); state.selectedId = 'canon-office'; state.flow = null; state.screen = 'main'; state.moreOpen = false; state.drawer = null; state.modal = null; state.prototype.failNext = false; renderAll(); showToast('Mockup reset to its starting state.');
  }
  function showToast(msg) {
    state.toast = msg; if (state.toastTimer) clearTimeout(state.toastTimer);
    renderToast();
    state.toastTimer = setTimeout(() => { state.toast = null; renderToast(); }, 4800);
  }

  // Rendering
  function renderAll() {
    const p = getPrinter(state.selectedId) || state.printers[0];
    let titleName = p ? p.name : '';
    if (state.flow && state.screen === 'done') titleName = state.flow.previewResult ? state.flow.previewResult.name : (p ? p.name : '');
    document.getElementById('window-title').textContent = titleName ? `PrinterTool — ${titleName}` : 'PrinterTool';
    const header = document.getElementById('header-action');
    header.innerHTML = state.screen === 'main' ? `<button type="button" class="btn btn-ghost btn-sm" data-action="refresh">${icon('refresh')}Refresh</button>` : '';
    const body = document.getElementById('app-body');
    if (state.screen === 'main') body.innerHTML = renderMain();
    else if (state.screen === 'check') body.innerHTML = renderCheck();
    else if (state.screen === 'progress') body.innerHTML = renderProgress();
    else if (state.screen === 'done') body.innerHTML = renderDone();
    else body.innerHTML = renderHelp();
    renderDrawer(); renderModal(); renderToast(); updateToolbar(); bindFailToggle();
    if (state.focusNext) {
      state.focusNext = false;
      requestAnimationFrame(() => { const el = document.querySelector('.flow-title,.done-title,.help-title,.selection-title'); if (el) el.focus({ preventScroll: true }); });
    }
  }
  function renderMain() {
    const p = getPrinter(state.selectedId) || sortedPrinters()[0];
    const list = sortedPrinters();
    const rows = list.map((x) => {
      const selected = x.id === p.id;
      const flag = x.removed ? 'Saved settings are ready' : x.flag;
      return `<button type="button" class="printer-row ${selected ? 'is-selected' : ''}" data-action="select-printer" data-id="${x.id}" data-status="${x.status}" aria-current="${selected ? 'true' : 'false'}">
        <span class="printer-row-main"><span class="printer-name">${esc(x.name)}</span><span class="printer-meta">${esc(connLabel(x))} · ${esc(connAddress(x))} · ${esc(x.driver.name)}</span>${flag ? `<span class="printer-flag">${esc(flag)}</span>` : ''}</span>
        <span class="printer-side"><span class="row-status tone-${TONE[x.status] || 'gray'}"><span class="dot"></span>${esc(x.statusLabel || x.status)}</span><span class="row-chevron">${icon('chevronRight', 'ic-sm')}</span></span>
      </button>`;
    }).join('');
    const summary = mainSummary(p);
    return `<div class="screen main-view">
      <section class="printers-panel" aria-label="Printers">
        <div class="panel-head"><h2 class="panel-title">Printers</h2><span class="panel-count">${list.length} installed${list.some((x) => x.removed) ? ' or saved' : ''}</span></div>
        <div class="printer-list" role="list">${rows || `<div class="empty-state"><strong>No printers found</strong>Check that the printer is installed in Windows, then select Refresh.</div>`}</div>
      </section>
      <section class="selection-panel" aria-label="Selected printer">
        <div class="selection-top">${pill(p)}<span class="selection-top-note">Selected printer</span></div>
        <h1 class="selection-title" tabindex="-1">${esc(p.name)}</h1>
        <p class="selection-desc">${esc(summary.desc)}</p>
        <div class="change-sheet">${summary.rows.map((r) => `<div class="change-row"><span class="change-label">${esc(r.label)}</span><span class="change-value">${r.value}</span></div>`).join('')}</div>
        <div class="selection-actions">
          <button type="button" class="btn btn-primary btn-lg" data-action="${summary.primaryAction}">${esc(summary.primaryLabel)}</button>
          <div class="more-wrap">
            <button type="button" class="btn btn-ghost" data-action="toggle-more" aria-expanded="${state.moreOpen}" aria-haspopup="menu">More options ${icon(state.moreOpen ? 'chevronUp' : 'chevronDown', 'ic-sm')}</button>
            ${state.moreOpen ? summary.menu : ''}
          </div>
          <span class="push"></span>
          <button type="button" class="btn btn-ghost" data-action="toggle-drawer">${icon('list', 'ic-sm')}Details</button>
        </div>
      </section>
    </div>`;
  }
  function mainSummary(p) {
    const hasSnap = !!p.snapshot;
    if (p.removed) {
      return {
        desc: 'This printer was removed from this PC. Its settings and old driver are saved if you want to add it back.',
        rows: [
          { label: 'Saved settings', value: 'Ready to use' },
          { label: 'Next step', value: 'Add the printer back' },
          { label: 'Time', value: 'About 1–2 minutes' }
        ],
        primaryLabel: 'Reinstall from saved settings', primaryAction: 'primary-reinstall',
        menu: `<div class="more-menu" role="menu"><button type="button" class="menu-item" role="menuitem" data-action="menu-reinstall"><strong>Reinstall from saved settings</strong><span>Add the printer back with its saved driver and address.</span></button><button type="button" class="menu-item" role="menuitem" data-action="menu-rollback"><strong>Roll back to saved settings</strong><span>Restore the saved printer and its old settings.</span></button></div>`
      };
    }
    let addrVal, addrSub;
    if (p.conn.kind === 'connection') { addrVal = p.conn.sharePath; addrSub = 'Stays the same'; }
    else if (p.conn.kind === 'usb') { addrVal = p.port.name; addrSub = 'Stays the same'; }
    else if (p.conn.kind === 'network' && p.wsd && !p.conn.ip) { addrVal = 'Needs your check'; addrSub = 'Uses Windows network discovery'; }
    else if (p.conn.kind === 'network') { addrVal = p.conn.ip; addrSub = p.offline ? 'Not answering right now' : 'Stays the same'; }
    else { addrVal = p.port.name; addrSub = 'Stays the same'; }
    let drvVal, drvSub = '';
    if (p.conn.kind === 'connection') { drvVal = `From ${p.sharedFrom}`; drvSub = 'No local driver needed'; }
    else if (p.catalog) {
      if (p.catalog.version === p.driver.version) { drvVal = 'Up to date'; drvSub = `${p.driver.name} ${p.driver.version}`; }
      else { drvVal = `${esc(p.driver.version)} <span class="arrow">→</span> <span class="new">${esc(p.catalog.version)}</span>`; drvSub = `${p.catalog.displayName}`; }
    } else { drvVal = `${esc(p.driver.name)}`; drvSub = `${p.driver.version} · No recent driver`; }
    const menu = `<div class="more-menu" role="menu">
      <button type="button" class="menu-item" role="menuitem" data-action="menu-remove-only"><strong>Remove only</strong><span>Remove this printer without adding it back.</span></button>
      <button type="button" class="menu-item" role="menuitem" data-action="menu-reinstall" ${!hasSnap || !p.removed ? 'disabled' : ''}><strong>Reinstall from saved settings</strong><span>${!hasSnap ? 'No saved settings yet.' : !p.removed ? 'Available after the printer is removed.' : 'Add the printer back with its saved driver and address.'}</span></button>
      <div class="menu-sep"></div>
      <button type="button" class="menu-item" role="menuitem" data-action="menu-rollback" ${!hasSnap ? 'disabled' : ''}><strong>Roll back to saved settings</strong><span>${!hasSnap ? 'No saved settings yet.' : 'Replace this printer with the saved copy.'}</span></button>
    </div>`;
    return {
      desc: p.description,
      rows: [
        { label: p.conn.kind === 'network' ? 'Network address' : p.conn.kind === 'connection' ? 'Shared from' : 'Port', value: `${addrVal} <span class="sub"> · ${addrSub}</span>` },
        { label: 'Driver', value: `${drvVal} <span class="sub"> · ${drvSub}</span>` },
        { label: 'Time', value: 'About 1–3 minutes' }
      ],
      primaryLabel: 'Fix printer', primaryAction: 'open-check', menu
    };
  }

  function renderCheck() {
    const p = getPrinter(state.flow.printerId); const f = state.flow;
    updateFlowPlan(); const plan = f.activePlan;
    const driver = plan.driver;
    let html = `<div class="screen flow-view check-view"><div class="flow-inner">
      <div class="flow-topline"><button type="button" class="back-btn" data-action="back-main">${icon('arrowLeft', 'ic-sm')}Printers</button><span class="flow-kicker">Step 1 of 3 · Check</span></div>
      <div class="flow-heading"><h2 class="flow-title" tabindex="-1">${esc(p.name)}</h2>${pill(p)}</div>`;

    // WSD address panel
    if (plan.convertWsd) {
      const ok = f.wsdState === 'ok';
      const checking = f.wsdState === 'checking';
      const status = ok ? `<span class="input-status ok">${icon('check', 'ic-sm')} Printer found at ${esc(f.wsdCheckedIp)}.</span>` : f.wsdState === 'error' ? `<span class="input-status err">${esc(f.wsdError)}</span>` : checking ? `<span class="input-status wait">Checking address...</span>` : '';
      html += `<div class="context-card amber"><div class="context-icon tone-amber">${icon('broadcast')}</div><div>
        <div class="context-title">Use a fixed network address</div>
        <p class="context-copy">This printer uses Windows network discovery, which often stops working. ${ok ? `PrinterTool will add it back at the fixed address ${esc(f.wsdCheckedIp)}.` : 'Enter its network address so PrinterTool can add it back with a stable connection.'}</p>
        <div class="address-check">
          <input class="text-input" id="wsd-input" type="text" inputmode="decimal" placeholder="192.168.1.44" aria-label="Printer network address" value="${esc(f.wsdInput)}" ${ok || checking ? 'disabled' : ''}>
          ${ok ? `<button type="button" class="btn btn-secondary btn-sm" data-action="wsd-change">Change address</button>` : `<button type="button" class="btn btn-secondary btn-sm" data-action="check-address" ${checking ? 'disabled' : ''}>${checking ? 'Checking...' : 'Check address'}</button>`}
          ${status}
        </div>
      </div></div>`;
    }
    // Offline panel
    if (plan.offlineBlocked) {
      html += `<div class="context-card red"><div class="context-icon tone-red">${icon('alert')}</div><div>
        <div class="context-title">The printer did not answer at ${esc(p.conn.ip)}</div>
        <p class="context-copy">Check that it is turned on and connected. PrinterTool will not remove it until you confirm the address will stay the same.</p>
        <label class="check-line"><input type="checkbox" id="offline-override" ${f.overrideOffline ? 'checked' : ''}><span>Continue with this address<small>Only use this if you know the printer will keep ${esc(p.conn.ip)}.</small></span></label>
      </div></div>`;
    }
    // Driver help
    if (plan.driverHelp) {
      const savedSel = f.mode !== 'removeOnly' && f.driverChoice === 'saved';
      const manualSel = f.mode !== 'removeOnly' && f.driverChoice === 'manual';
      const removeSel = f.mode === 'removeOnly';
      html += `<div class="card driver-help">
        <div class="driver-help-head"><div class="context-icon">${icon('alert')}</div><div><div class="driver-help-title">We do not have a recent driver for this printer.</div><p class="context-copy">The driver list has no safe match for ${esc(p.model)}. Choose what you want to do.</p></div></div>
        <div class="driver-options">
          <button type="button" class="driver-option ${savedSel ? 'is-selected' : ''}" data-action="driver-option" data-choice="saved"><span class="radio"></span><span><span class="option-title">Use the saved driver</span><span class="option-desc">Keeps ${esc(p.driver.name)}, version ${esc(p.driver.version)}. Ready now.</span></span></button>
          <button type="button" class="driver-option" data-action="driver-option" data-choice="wu"><span class="radio"></span><span><span class="option-title">Open Windows Update</span><span class="option-desc">Search for a newer driver from Microsoft.</span></span></button>
          <button type="button" class="driver-option ${manualSel ? 'is-selected' : ''}" data-action="driver-option" data-choice="manual"><span class="radio"></span><span><span class="option-title">Choose driver folder...</span><span class="option-desc">${manualSel ? 'Using Xerox VersaLink C405 GPD from the folder you chose.' : 'Pick a folder with a driver file.'}</span></span></button>
          <button type="button" class="driver-option ${removeSel ? 'is-selected' : ''}" data-action="driver-option" data-choice="remove"><span class="radio"></span><span><span class="option-title">Remove only</span><span class="option-desc">No reinstall. Saved settings stay on this PC.</span></span></button>
        </div>
        ${f.wuNote ? `<p class="wu-note">${icon('info', 'ic-sm')}<span>Windows Update would open on this PC. Choose another option here when you return.</span></p>` : ''}
      </div>`;
    }

    html += `<div class="check-grid">
      <section class="card card-pad"><h3 class="card-title">${plan.isRemove ? 'What will happen' : plan.isReinstall ? 'What will happen' : 'What will happen'}</h3><ol class="plan-list">${plan.steps.map((s, i) => `<li class="plan-step"><span class="step-num">${i + 1}</span><span class="plan-step-text">${esc(s.text)}${s.note ? `<span class="step-note">${esc(s.note)}</span>` : ''}</span></li>`).join('')}</ol></section>
      <div class="side-stack">
        <section class="card good-card"><h3 class="card-title">Good to know</h3><ul class="tip-list">${plan.tips.map((t) => `<li>${icon(t.tone === 'ok' ? 'check' : t.tone === 'warn' ? 'alert' : 'info', t.tone === 'ok' ? '' : t.tone === 'warn' ? 'warn' : 'info')}<span>${esc(t.text)}</span></li>`).join('')}</ul></section>
        ${renderDriverCard(p, plan)}
      </div>
    </div>
    <div class="check-footer">
      <div class="check-meta"><div><strong>Saved settings:</strong> <span class="mono">${esc(plan.folder)}</span></div><div><strong>${esc(plan.metaLabel)}:</strong> ${esc(plan.metaDriver)}</div></div>
      <div class="check-end">${plan.hint ? `<div class="action-hint">${esc(plan.hint)}</div>` : ''}<div class="check-actions"><button type="button" class="btn btn-ghost" data-action="cancel-check">Cancel</button><button type="button" class="btn btn-primary btn-lg" data-action="start-flow" ${plan.canStart ? '' : 'disabled'}>${esc(plan.primaryLabel)}</button></div></div>
    </div>
    </div></div>`;
    return html;
  }
  function renderDriverCard(p, plan) {
    if (plan.isRemove || plan.isConn) {
      const title = plan.isRemove ? 'Reinstall later' : `Shared from ${p.sharedFrom}`;
      const copy = plan.isRemove ? 'No driver will be installed. Saved settings and the old driver stay on this PC.' : `Uses the driver from ${p.sharedFrom}. No local driver will be installed.`;
      return `<section class="card driver-card"><div class="driver-card-head"><span class="brand-chip" aria-hidden="true">${plan.isRemove ? '–' : icon('share', 'ic-sm')}</span><div><div class="driver-name">${title}</div><div class="driver-ver">No new driver needed</div></div></div><p class="driver-source">${copy}</p></section>`;
    }
    const d = plan.driver;
    if (!d) return `<section class="card driver-card"><div class="driver-card-head"><span class="brand-chip" aria-hidden="true">?</span><div><div class="driver-name">Driver needed</div><div class="driver-ver">Not chosen yet</div></div></div><p class="driver-source">Choose a driver source above to continue.</p></section>`;
    return `<section class="card driver-card" aria-label="New driver">
      <div class="driver-card-head"><span class="brand-chip" aria-hidden="true">${esc(driverLetter(d.brand || p.brand))}</span><div><div class="driver-name">${esc(d.displayName)}</div><div class="driver-ver">Version ${esc(d.version)}${d.needsDownload && d.size ? ` · ${esc(d.size)} download` : ''}</div></div></div>
      <p class="driver-source">${esc(sourceShort(d))}</p>${d.needsDownload ? '<p class="driver-source">PrinterTool downloads and checks it before removing anything.</p>' : d.choice === 'manual' ? '<p class="driver-source">The driver file is checked before anything is removed.</p>' : ''}
    </section>`;
  }

  function renderProgress() {
    const f = state.flow; const p = getPrinter(f.printerId); const steps = f.progressSteps; const total = steps.length;
    const idx = Math.min(f.currentStep, total - 1); const active = steps[idx];
    const kicker = f.mode === 'rollback' ? 'Rolling back' : 'Step 2 of 3 · Progress';
    const title = f.mode === 'rollback' ? `Restoring ${p.name}` : f.mode === 'removeOnly' ? `Removing ${p.name}` : f.mode === 'reinstall' ? `Reinstalling ${p.name}` : `Fixing ${p.name}`;
    const pct = Math.round((f.currentStep / total) * 100);
    const list = steps.map((s, i) => {
      const status = i < f.currentStep ? 'done' : i === f.currentStep ? 'active' : 'pending';
      const mark = status === 'done' ? icon('check', 'ic-sm') : status === 'active' ? '<span class="p-spinner" aria-hidden="true"></span>' : '<span class="dot-empty" aria-hidden="true"></span>';
      const label = status === 'done' ? s.doneLabel : status === 'active' ? s.activeLabel : s.pendingLabel;
      return `<li class="p-step is-${status}" ${status === 'active' ? 'aria-current="step"' : ''}><span class="marker">${mark}</span><span>${esc(label)}</span><span class="step-time">${status === 'done' ? esc(s.time || '') : ''}</span></li>`;
    }).join('');
    const log = steps.map((s, i) => {
      const status = i < f.currentStep ? 'done' : i === f.currentStep ? 'active' : 'pending';
      const tag = status === 'done' ? 'OK' : status === 'active' ? 'RUN' : '—';
      return `<div class="log-line"><span class="log-time">12:04:${String(8 + i).padStart(2, '0')}</span><span class="log-${status === 'done' ? 'ok' : status === 'active' ? 'active' : 'pending'}">${tag}</span><span>${esc(s.tech)}</span></div>`;
    }).join('');
    const cancelDisabled = !active || !active.safe || f.cancelRequested;
    const cancelLabel = f.cancelRequested ? 'Stopping after this step...' : 'Cancel';
    return `<div class="screen flow-view progress-view"><div class="flow-inner narrow">
      <div class="progress-top"><span class="flow-kicker" style="margin-left:0">${kicker}</span><span class="live-status"><span class="pulse"></span>${f.pausedPreview ? 'Paused for preview' : 'Working...'}</span></div>
      <div class="flow-heading progress-heading"><h2 class="flow-title" tabindex="-1">${esc(title)}</h2></div>
      <div class="card progress-card">
        <div class="progress-track" aria-hidden="true"><div class="progress-fill" style="width:${pct}%"></div></div>
        <ol class="progress-list" aria-label="Repair steps">${list}</ol>
      </div>
      <div class="progress-foot">
        <div class="progress-hint">${icon('clock', 'ic-sm')}<span>This can take 1–3 minutes. Keep the printer turned on.</span></div>
        <div class="progress-actions"><button type="button" class="btn btn-ghost btn-sm" data-action="toggle-progress-details" aria-expanded="${f.detailsOpen}">${icon('list')}${f.detailsOpen ? 'Hide details' : 'Details'}</button><button type="button" class="btn btn-secondary btn-sm" data-action="cancel-flow" ${cancelDisabled ? 'disabled' : ''} title="${cancelDisabled && !f.cancelRequested ? 'Windows cannot stop this step safely.' : ''}">${cancelLabel}</button></div>
      </div>
      ${f.detailsOpen ? `<div class="tech-details"><div class="tech-head"><span>Technical details</span><span>${esc(p.id)} · ${esc(f.mode)}</span></div><div class="log">${log}</div></div>` : ''}
    </div></div>`;
  }

  function displayDonePrinter() { const p = getPrinter(state.flow.printerId); return state.flow.previewResult || p; }
  function renderDone() {
    const f = state.flow; const p = getPrinter(f.printerId); const plan = f.activePlan; const out = displayDonePrinter();
    const title = plan.isReinstall ? `${p.name} is added again` : `${p.name} is ready to use`;
    const sub = plan.isConn ? 'The printer connection is back in place.' : plan.isReinstall ? 'Its saved driver and settings are back in place.' : 'The printer is added and its settings are back in place.';
    let testArea = '';
    if (f.testState === 'asking') {
      testArea = `<div class="card test-card"><div class="test-card-head"><div><div class="test-card-title">Did paper come out?</div><p class="test-card-copy">Windows sent a test page to the printer.</p></div></div><div class="test-choices"><button type="button" class="btn btn-primary" data-action="test-feedback" data-value="came-out">Paper came out</button><button type="button" class="btn btn-secondary" data-action="test-feedback" data-value="nothing">Nothing came out</button><button type="button" class="btn btn-secondary" data-action="test-feedback" data-value="wrong">It printed wrong</button></div></div>`;
    } else if (f.testState === 'passed') {
      testArea = `<p class="test-passed">${icon('check', 'ic-sm')}Test page sent. Paper came out.</p>`;
    } else if (f.testState === 'issue') {
      const nothing = f.testIssue === 'nothing';
      testArea = `<div class="card test-card issue"><div class="test-card-head"><div><div class="test-card-title">${nothing ? 'Nothing came out' : 'It printed wrong'}</div><p class="test-card-copy">${nothing ? 'Check that the printer is turned on, has paper, and is connected to the network. Then try again.' : 'Check the paper size and color settings. The printer may still be using an old setting that the new driver does not support.'}</p></div></div><div class="test-issue-actions"><button type="button" class="btn btn-secondary btn-sm" data-action="test-again">Print again</button><button type="button" class="btn btn-secondary btn-sm" data-action="test-view-details">View details</button><button type="button" class="btn-link muted" data-action="done-rollback">Roll back if something is wrong</button></div></div>`;
    } else {
      testArea = `<p class="flow-sub" style="text-align:center;margin:0 0 12px">Print a test page to check the printer.</p>`;
    }
    const printBtn = f.testState === 'idle' ? `<button type="button" class="btn btn-primary btn-lg" data-action="print-test">${icon('printer')}Print test page</button>` : '';
    const doneBtn = `<button type="button" class="btn ${f.testState === 'idle' ? 'btn-secondary' : 'btn-primary'} btn-lg" data-action="done-finish">Done</button>`;
    return `<div class="screen flow-view done-view"><div class="flow-inner">
      <div class="done-hero"><div class="done-badge" aria-hidden="true">${icon('check')}</div><h2 class="done-title" tabindex="-1">${esc(title)}</h2><p class="done-sub">${sub}</p></div>
      <div class="card done-card">${doneRowsFor(p, plan).map((r) => `<div class="done-row">${icon(r.icon)}<span>${esc(r.text)}${r.note ? `<span class="row-note">${esc(r.note)}</span>` : ''}</span></div>`).join('')}</div>
      ${testArea}
      <div class="done-actions">${printBtn}${doneBtn}</div>
      ${f.testState === 'idle' || f.testState === 'passed' ? `<div class="done-rollback"><button type="button" class="btn-link muted" data-action="done-rollback">Roll back if something is wrong</button></div>` : ''}
    </div></div>`;
  }

  function helpCopy(p, f) {
    if (f.mode === 'removeOnly') return { what: 'The printer could not be removed cleanly.', state: 'Some printer items may still be on this PC.' };
    if (f.mode === 'reinstall') return { what: 'The saved driver could not be installed.', state: 'The printer is not added on this PC right now.' };
    if (f.mode === 'rollback') return { what: 'The old printer settings could not be restored.', state: 'The printer is still not ready.' };
    if (p.conn.kind === 'connection') return { what: 'The printer connection could not be restored.', state: 'The printer is not connected on this PC right now.' };
    return { what: 'The new driver could not be installed.', state: 'The printer queue is not available right now.' };
  }
  function renderHelp() {
    const f = state.flow; const p = getPrinter(f.printerId); const copy = helpCopy(p, f);
    const steps = f.progressSteps; const idx = f.failedAt == null ? 0 : f.failedAt;
    const logLines = steps.slice(0, idx + 1).map((s, i) => {
      const failed = i === idx;
      return `<div class="log-line"><span class="log-time">12:04:${String(8 + i).padStart(2, '0')}</span><span class="${failed ? 'log-fail' : 'log-ok'}">${failed ? 'FAIL' : 'OK'}</span><span>${esc(s.tech)}${failed ? ' → Add-PrinterDriver failed: driver package not found (0x00000002)' : ''}</span></div>`;
    }).join('') + `<div class="log-line"><span class="log-time">12:04:${String(8 + idx + 1).padStart(2, '0')}</span><span class="log-fail">KEEP</span><span>journal.json → failed at ${esc(steps[idx]?.key || 'step')}; snapshot kept; no settings deleted</span></div>`;
    return `<div class="screen flow-view help-view"><div class="flow-inner">
      <div class="help-hero"><div class="help-badge" aria-hidden="true">${icon('alert')}</div><div><h2 class="help-title" tabindex="-1">PrinterTool could not finish</h2><p class="help-sub">Nothing else will change until you choose what to do.</p></div></div>
      <div class="card help-card">
        <div class="help-row"><span class="help-label">What happened</span><span class="help-value"><strong>${esc(copy.what)}</strong></span></div>
        <div class="help-row"><span class="help-label">Your printer</span><span class="help-value">${esc(copy.state)}</span></div>
        <div class="help-row"><span class="help-label">Saved settings</span><span class="help-value"><strong>Safe in PrinterTool snapshots.</strong></span></div>
      </div>
      <div class="help-actions"><button type="button" class="btn btn-primary btn-lg" data-action="help-rollback">Roll back now</button><button type="button" class="btn btn-secondary btn-lg" data-action="help-retry">Try again</button></div>
      <div class="help-secondary"><button type="button" class="btn btn-ghost btn-sm" data-action="help-details" aria-expanded="${f.supportOpen}">${f.supportOpen ? 'Hide details' : 'View details'}</button><button type="button" class="btn btn-ghost btn-sm" data-action="help-close">Close</button></div>
      ${f.supportOpen ? `<div class="tech-details"><div class="tech-head"><span>Technical details</span><span>journal.json · snapshot kept</span></div><div class="log">${logLines}</div></div>` : ''}
    </div></div>`;
  }

  // Drawer and modals
  function openDrawer(target) { state.moreOpen = false; state.drawer = { printer: deep(target), logOpen: false, catalogMsg: '' }; state.focusNext = false; renderAll(); }
  function drawerLogLines(p) {
    const lines = [];
    lines.push('[12:04:08] SnapshotService.CaptureAsync("' + p.name + '") → snapshot.json verified');
    lines.push('[12:04:10] DriverCatalogService.ResolveAsync("' + p.model + '") → ' + (p.catalog ? p.catalog.displayName + ' ' + p.catalog.version : 'no catalog entry'));
    lines.push('[12:04:11] PrintJobService.ClearAsync("' + p.name + '") → 0 jobs remain');
    lines.push('[12:04:12] Remove-Printer -Name "' + p.name + '" → exit 0');
    lines.push('[12:04:13] Add-PrinterDriver -Name "' + (p.catalog ? p.catalog.modelName : p.driver.name) + '" → exit 0');
    lines.push('[12:04:14] Set-Printer; Set-PrintConfiguration → restored 4 values');
    lines.push('[12:04:15] Get-Printer; Get-PrinterPort → queue present; settings match');
    return lines.join('\n');
  }
  function renderDrawer() {
    const root = document.getElementById('drawer-root'); if (!state.drawer) { root.innerHTML = ''; return; }
    const p = state.drawer.printer; const isConn = p.conn.kind === 'connection';
    const defaults = `${p.config.paper} · ${p.config.duplex} · ${p.config.color} · Collate ${p.config.collate.toLowerCase()}`;
    const ops = p.snapshot ? `<div class="op-row"><div class="op-main"><strong>${esc(p.snapshot.mode)}</strong><span>${esc(p.snapshot.date)} · ${esc(p.snapshot.detail)}</span></div><button type="button" class="btn-link" data-action="drawer-log">${state.drawer.logOpen ? 'Hide log' : 'View log'}</button></div>` : `<p class="d-empty">No saved operations yet. PrinterTool saves settings before each change.</p>`;
    const addr = isConn ? p.conn.sharePath : (p.conn.kind === 'network' ? (p.conn.ip || 'Not found') : p.port.name);
    root.innerHTML = `<div class="drawer-layer"><div class="overlay-backdrop" data-action="close-drawer"></div><aside class="drawer" role="dialog" aria-modal="true" aria-label="Details for ${esc(p.name)}">
      <div class="drawer-head"><div><div class="drawer-kicker">${esc(p.statusLabel)}</div><h3 class="drawer-title">${esc(p.name)}</h3></div><button type="button" class="drawer-close" data-action="close-drawer" aria-label="Close details">${icon('close')}</button></div>
      <div class="drawer-body">
        <section class="d-section"><h4 class="d-title">Connection</h4><div class="d-grid">
          <span class="d-key">Port name</span><span class="d-val mono">${esc(p.port.name)}</span>
          <span class="d-key">Address</span><span class="d-val">${esc(addr)}</span>
          <span class="d-key">Protocol</span><span class="d-val">${esc(p.port.protocol)}</span>
          <span class="d-key">Port number</span><span class="d-val">${p.port.portNumber ?? '—'}</span>
          <span class="d-key">SNMP</span><span class="d-val">${p.port.portNumber ? (p.port.snmp ? 'On' : 'Off') : '—'}</span>
          <span class="d-key">Print jobs</span><span class="d-val">${p.jobs.length}</span>
        </div></section>
        <section class="d-section"><h4 class="d-title">Driver</h4><div class="d-grid">
          <span class="d-key">Name</span><span class="d-val">${esc(p.driver.name)}</span>
          <span class="d-key">Version</span><span class="d-val">${esc(p.driver.version)}</span>
          <span class="d-key">Driver date</span><span class="d-val">${esc(p.driver.date)}</span>
          <span class="d-key">File</span><span class="d-val mono">${esc(p.driver.path)}</span>
        </div></section>
        <section class="d-section"><h4 class="d-title">Printer</h4><div class="d-grid">
          <span class="d-key">Queue name</span><span class="d-val">${esc(p.name)}</span>
          <span class="d-key">Share name</span><span class="d-val">${p.share.shared ? esc(p.share.shareName) : 'Not shared'}</span>
          <span class="d-key">Location</span><span class="d-val">${esc(p.share.location || '—')}</span>
          <span class="d-key">Comment</span><span class="d-val">${esc(p.share.comment || '—')}</span>
          <span class="d-key">Defaults</span><span class="d-val">${esc(defaults)}</span>
        </div>${p.jobs.length ? `<div class="d-log" style="margin-top:10px">${p.jobs.map((j) => `Job #${j.id} · ${esc(j.doc)} · ${esc(j.status)} · ${esc(j.age)}`).join('\n')}</div>` : ''}</section>
        <section class="d-section"><h4 class="d-title">Saved operations</h4>${ops}${state.drawer.logOpen ? `<div class="d-log">${esc(drawerLogLines(p))}</div>` : ''}</section>
      </div>
      <div class="drawer-foot"><button type="button" class="btn btn-secondary btn-sm" data-action="drawer-update">${icon('refresh', 'ic-sm')}Update driver list</button><span class="drawer-foot-note">${state.drawer.catalogMsg ? esc(state.drawer.catalogMsg) : 'Driver list updated 2026-12-14'}</span></div>
    </aside></div>`;
  }
  function renderModal() {
    const root = document.getElementById('modal-root');
    if (!state.modal) { root.innerHTML = ''; return; }
    if (state.modal.type === 'folder') {
      const c = state.modal.choice;
      root.innerHTML = `<div class="modal-layer"><div class="overlay-backdrop" data-action="close-modal"></div><div class="modal" role="dialog" aria-modal="true" aria-labelledby="modal-title">
        <h3 class="modal-title" id="modal-title">Choose a driver folder</h3><p class="modal-copy">Pick the folder that holds the printer's driver file. PrinterTool checks the driver before anything is removed.</p>
        <div class="folder-list">
          <label class="folder-option ${c === 'xerox' ? 'is-selected' : ''}"><input type="radio" name="folder-choice" value="xerox" ${c === 'xerox' ? 'checked' : ''}><span><span class="folder-name">${esc('C:\\Drivers\\Xerox\\VersaLink_C405')}</span><span class="folder-desc">Contains a Xerox VersaLink C405 driver file. Signed by Xerox.</span></span></label>
          <label class="folder-option ${c === 'scans' ? 'is-selected' : ''}"><input type="radio" name="folder-choice" value="scans" ${c === 'scans' ? 'checked' : ''}><span><span class="folder-name">${esc('C:\\Drivers\\Scans')}</span><span class="folder-desc">No printer driver file found in this folder.</span></span></label>
        </div>
        <p class="modal-msg ${state.modal.error ? 'error' : 'info'}" id="folder-msg">${state.modal.error ? esc(state.modal.error) : 'Files are only read. Nothing is installed until you select Start.'}</p>
        <div class="modal-actions"><button type="button" class="btn btn-ghost" data-action="close-modal">Cancel</button><button type="button" class="btn btn-primary" data-action="confirm-folder">Use this folder</button></div>
      </div></div>`;
    } else if (state.modal.type === 'confirm-rollback') {
      const p = getPrinter(state.modal.printerId);
      root.innerHTML = `<div class="modal-layer"><div class="overlay-backdrop" data-action="close-modal"></div><div class="modal" role="dialog" aria-modal="true" aria-labelledby="modal-title">
        <h3 class="modal-title" id="modal-title">Roll back ${esc(p.name)}?</h3>
        <p class="modal-copy">This printer is already installed. PrinterTool will replace it with the saved copy${p.snapshot ? ` from ${esc(p.snapshot.date)}` : ''}, including the old driver, address, and settings.</p>
        <label class="modal-check"><input type="checkbox" id="replace-check" ${state.modal.checked ? 'checked' : ''}><span>Replace the current printer with the saved copy.</span></label>
        <div class="modal-actions"><button type="button" class="btn btn-ghost" data-action="close-modal">Cancel</button><button type="button" class="btn btn-primary" data-action="confirm-rollback-yes" ${state.modal.checked ? '' : 'disabled'}>Replace printer</button></div>
      </div></div>`;
    }
  }
  function renderToast() {
    const root = document.getElementById('toast-root'); if (!root) return;
    root.innerHTML = state.toast ? `<div class="toast">${icon('check', 'ic-sm')}<span>${esc(state.toast)}</span></div>` : '';
  }
  function updateToolbar() {
    const active = state.screen;
    document.querySelectorAll('.proto-tab').forEach((b) => { const on = b.dataset.screen === active; b.classList.toggle('is-active', on); b.setAttribute('aria-selected', on ? 'true' : 'false'); });
    const cont = document.getElementById('proto-continue'); if (cont) cont.hidden = !(state.flow && state.flow.pausedPreview && state.screen === 'progress');
    const cb = document.getElementById('fail-next'); if (cb) cb.checked = !!state.prototype.failNext;
  }
  function bindFailToggle() { const cb = document.getElementById('fail-next'); if (cb) cb.checked = !!state.prototype.failNext; }

  // Actions
  function validateIp(value) {
    const parts = String(value).trim().split('.');
    if (parts.length !== 4) return false;
    if (!parts.every((x) => x.length >= 1 && x.length <= 3 && [...x].every((c) => c >= '0' && c <= '9'))) return false;
    const nums = parts.map(Number);
    return nums.every((n) => n >= 0 && n <= 255) && nums[0] !== 0 && nums[0] !== 255;
  }
  function checkAddress() {
    const f = state.flow; if (!f || f.wsdState === 'checking') return;
    const value = (f.wsdInput || '').trim();
    if (!value) { f.wsdState = 'error'; f.wsdError = 'Enter the printer\'s network address.'; renderAll(); focusAddressInput(); return; }
    if (!validateIp(value)) { f.wsdState = 'error'; f.wsdError = 'That does not look like a network address. Use a form like 192.168.1.44.'; renderAll(); focusAddressInput(); return; }
    f.wsdState = 'checking'; f.wsdError = ''; renderAll();
    setTimeout(() => { if (state.flow === f && state.screen === 'check') { f.wsdCheckedIp = value; f.wsdState = 'ok'; renderAll(); } }, 620);
  }
  function focusAddressInput() { const el = document.getElementById('wsd-input'); if (el) el.focus(); }

  document.addEventListener('click', (e) => {
    const target = e.target.closest('[data-action]');
    const action = target ? target.dataset.action : null;
    try {
      switch (action) {
        case 'proto-tab': switchPreview(target.dataset.screen); break;
        case 'proto-continue': resumePreview(); break;
        case 'proto-reset': resetDemo(); break;
        case 'refresh': { const btn = target; btn.disabled = true; const svg = btn.querySelector('svg'); if (svg) svg.classList.add('spin'); setTimeout(() => { if (svg) svg.classList.remove('spin'); btn.disabled = false; showToast('Printer list is up to date.'); }, 650); break; }
        case 'select-printer': if (state.screen === 'main') { state.selectedId = target.dataset.id; state.moreOpen = false; state.drawer = null; renderAll(); } break;
        case 'open-check': openCheck(state.selectedId, 'fix'); break;
        case 'primary-reinstall': openCheck(state.selectedId, 'reinstall'); break;
        case 'toggle-more': state.moreOpen = !state.moreOpen; renderAll(); break;
        case 'menu-remove-only': { const p = getPrinter(state.selectedId); state.moreOpen = false; openCheck(p.id, 'removeOnly'); break; }
        case 'menu-reinstall': { const p = getPrinter(state.selectedId); state.moreOpen = false; if (p.snapshot && p.removed) openCheck(p.id, 'reinstall'); break; }
        case 'menu-rollback': { const p = getPrinter(state.selectedId); requestRollback(p); break; }
        case 'toggle-drawer': {
          let p = getPrinter(state.selectedId);
          if (state.screen === 'done' && state.flow) p = displayDonePrinter();
          if (p) openDrawer(p); break;
        }
        case 'close-drawer': state.drawer = null; renderAll(); break;
        case 'drawer-update': if (state.drawer) { state.drawer.catalogMsg = 'Up to date. Checked just now.'; renderAll(); } break;
        case 'drawer-log': if (state.drawer) { state.drawer.logOpen = !state.drawer.logOpen; renderAll(); } break;
        case 'back-main': case 'cancel-check': goMain(); break;
        case 'check-address': checkAddress(); break;
        case 'wsd-change': { const f = state.flow; if (f) { f.wsdState = 'idle'; f.wsdCheckedIp = ''; f.wsdError = ''; renderAll(); requestAnimationFrame(() => { const el = document.getElementById('wsd-input'); if (el) el.focus(); }); } break; }
        case 'driver-option': { const f = state.flow; const choice = target.dataset.choice; if (!f) break; if (choice === 'manual') { state.modal = { type: 'folder', choice: 'xerox', error: '' }; renderAll(); break; } if (choice === 'wu') { f.wuNote = true; renderAll(); break; } if (choice === 'remove') { f.mode = 'removeOnly'; f.driverChoice = null; f.wuNote = false; renderAll(); break; } f.mode = 'fix'; f.driverChoice = choice; f.wuNote = false; renderAll(); break; }
        case 'close-modal': state.modal = null; renderAll(); break;
        case 'confirm-folder': {
          const m = state.modal; const f = state.flow; if (!m || !f) break;
          if (m.choice === 'scans') { m.error = 'No printer driver file was found in this folder. Choose a different folder or use the saved driver.'; renderModal(); break; }
          f.mode = 'fix'; f.driverChoice = 'manual'; f.wuNote = false; state.modal = null; renderAll(); break;
        }
        case 'start-flow': startFlowFromCheck(); break;
        case 'toggle-progress-details': { const f = state.flow; if (f) { f.detailsOpen = !f.detailsOpen; renderAll(); } break; }
        case 'cancel-flow': {
          const f = state.flow; if (!f) break; const step = f.progressSteps[Math.min(f.currentStep, f.progressSteps.length - 1)];
          if (!step || !step.safe || f.cancelRequested) break;
          clearFlowTimer(); f.cancelRequested = true; renderAll();
          setTimeout(() => { if (state.flow === f) { state.flow = null; state.screen = 'main'; state.focusNext = true; renderAll(); showToast(f.mode === 'rollback' ? 'Rollback stopped. Nothing else was changed.' : 'Repair stopped. Your printer is still installed.'); } }, 560);
          break;
        }
        case 'print-test': if (state.flow) { state.flow.testState = 'asking'; state.flow.testIssue = null; renderAll(); } break;
        case 'test-feedback': { const f = state.flow; if (!f) break; const v = target.dataset.value; if (v === 'came-out') { goMain('Test page sent. Paper came out.'); break; } f.testState = 'issue'; f.testIssue = v; renderAll(); break; }
        case 'test-again': if (state.flow) { state.flow.testState = 'asking'; state.flow.testIssue = null; renderAll(); } break;
        case 'test-view-details': if (state.flow) openDrawer(displayDonePrinter()); break;
        case 'done-finish': goMain(); break;
        case 'done-rollback': { const f = state.flow; if (!f) break; const p = getPrinter(f.printerId); startRollbackFlow(p, f.savedState || p._savedState); break; }
        case 'help-rollback': { const f = state.flow; if (!f) break; const p = getPrinter(f.printerId); startRollbackFlow(p, p._savedState || f.savedState); break; }
        case 'help-retry': {
          const f = state.flow; if (!f) break; const p = getPrinter(f.printerId);
          f.pausedPreview = false; f.isPreview = false;
          const retryAt = f.failedAt == null ? 0 : f.failedAt;
          f.failedAt = null; f.failIndex = -1; f.retryAt = retryAt; f.currentStep = retryAt;
          if (f.mode === 'rollback') f.mode = 'fix';
          f.activePlan = buildPlan(p, f); f.progressSteps = f.activePlan.progressSteps;
          state.screen = 'progress'; renderAll(); scheduleAdvance(700); break;
        }
        case 'help-details': { const f = state.flow; if (f) { f.supportOpen = !f.supportOpen; renderAll(); } break; }
        case 'help-close': goMain(); break;
        case 'confirm-rollback-yes': {
          const m = state.modal; if (!m || m.type !== 'confirm-rollback' || !m.checked) break; const p = getPrinter(m.printerId); state.modal = null; startRollbackFlow(p, p._savedState || p.snapshot?.saved); break;
        }
        default: break;
      }
    } catch (err) {
      console.error(err);
    }
    if (state.moreOpen && !(e.target.closest && e.target.closest('.more-wrap')) && !action) { state.moreOpen = false; renderAll(); }
  });

  document.addEventListener('input', (e) => {
    if (e.target && e.target.id === 'wsd-input' && state.flow) { state.flow.wsdInput = e.target.value; }
  });
  document.addEventListener('change', (e) => {
    const t = e.target; if (!t) return;
    if (t.id === 'fail-next') { state.prototype.failNext = t.checked; return; }
    if (t.id === 'offline-override' && state.flow) { state.flow.overrideOffline = t.checked; renderAll(); return; }
    if (t.id === 'replace-check' && state.modal) { state.modal.checked = t.checked; const btn = document.querySelector('[data-action="confirm-rollback-yes"]'); if (btn) btn.disabled = !t.checked; return; }
    if (t.name === 'folder-choice' && state.modal) {
      state.modal.choice = t.value; state.modal.error = '';
      document.querySelectorAll('.folder-option').forEach((el) => { const input = el.querySelector('input'); el.classList.toggle('is-selected', !!(input && input.checked)); });
      const msg = document.getElementById('folder-msg'); if (msg) { msg.textContent = 'Files are only read. Nothing is installed until you select Start.'; msg.className = 'modal-msg info'; }
    }
  });
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    if (state.modal) { state.modal = null; renderAll(); return; }
    if (state.drawer) { state.drawer = null; renderAll(); return; }
    if (state.moreOpen) { state.moreOpen = false; renderAll(); return; }
    if (state.screen === 'check') { goMain(); }
  });

  // Start
  renderAll();
})();
