'use strict';
// Ampel for Claude Code
// Reads Claude Code's session status files (~/.claude/sessions/<pid>.json) locally and, in
// remote windows, through VS Code's existing remote connection (vscode.workspace.fs).
// Writes nothing to servers, opens no ports, makes no network requests.
// Output: a status bar item plus a file in %LOCALAPPDATA%\ampel-for-claude-code\windows\ that the
// taskbar helper (helper/Ampel.cs) picks up.

const vscode = require('vscode');
const fs = require('fs');
const os = require('os');
const path = require('path');
const cp = require('child_process');
const crypto = require('crypto');

const POLL_MS = 1500;
const HOMES_REFRESH_MS = 60000;
const HELPER_RESPAWN_MS = 15000;

const STATE_DIR = path.join(process.env.LOCALAPPDATA || os.tmpdir(), 'ampel-for-claude-code');
// State directory of versions before the rename ("Claude Ampel")
const OLD_STATE_DIR = path.join(process.env.LOCALAPPDATA || os.tmpdir(), 'claude-ampel');
const WINDOWS_DIR = path.join(STATE_DIR, 'windows');
const PID_FILE = path.join(STATE_DIR, 'helper.pid');
const VERSION_FILE = path.join(STATE_DIR, 'helper.version');
const PAUSED_FILE = path.join(STATE_DIR, 'paused');

// The only files that are read: <home>/.claude/sessions/<pid>.json
const SESSION_FILE = /^(\d+)\.json$/;
// Values of nameSource for names Claude Code generated itself (not set by the user)
const AUTO_NAME_SOURCES = new Set(['derived', 'auto']);

const LOCAL_HOST = 'local';
const RANK = { waiting: 3, busy: 2, idle: 1 };
const LABEL = { waiting: 'waiting', busy: 'working', idle: 'idle' };
const COLOR = { waiting: '#f5b400', busy: '#e04040', idle: '#30b050' };

const vfs = vscode.workspace.fs;

let ctx;
let windowFile;
let statusItem;
let timer;
let remoteHomes = null;
let homesFetchedAt = 0;
let procAvailable = null;
let lastSpawn = 0;
let remoteCache = [];   // last successfully read remote sessions
let remoteAt = 0;       // when they were read (0 = not yet / local window)
let remoteBusy = false;

function activate(context) {
  ctx = context;
  migrateOldState();
  fs.mkdirSync(WINDOWS_DIR, { recursive: true });
  windowFile = path.join(WINDOWS_DIR, `${process.pid}-${crypto.randomBytes(4).toString('hex')}.json`);

  statusItem = vscode.window.createStatusBarItem('ampel.status', vscode.StatusBarAlignment.Left, 100);
  statusItem.name = 'Ampel for Claude Code';
  context.subscriptions.push(
    statusItem,
    vscode.commands.registerCommand('ampel.startTray', () => {
      rm(PAUSED_FILE);
      ensureHelper(true);
    }),
    // The settings window belongs to the taskbar helper; ask it to open (starting it if needed)
    vscode.commands.registerCommand('ampel.openSettings', () => {
      rm(PAUSED_FILE);
      try {
        fs.writeFileSync(path.join(STATE_DIR, 'open-settings'), '');
      } catch {
        // state directory not writable - nothing we can do
      }
      ensureHelper(true);
    }),
  );

  let running = false;
  const tick = async () => {
    if (running) return;
    running = true;
    try {
      await poll();
    } catch (e) {
      console.error('[ampel]', e);
    } finally {
      running = false;
    }
  };
  timer = setInterval(tick, POLL_MS);
  tick();
}

function deactivate() {
  clearInterval(timer);
  rm(windowFile);
}

async function poll() {
  refreshRemote();
  const sessions = [...readLocalSessions(), ...remoteCache];
  const own = ownSessions(sessions);
  writeWindowFile(sessions, own);
  updateStatusItem(own);
  ensureHelper(false);
}

// For the status bar: only this window's sessions (same host, cwd inside the workspace).
// The taskbar helper still gets all sessions.
function ownSessions(sessions) {
  const root = remoteRoot();
  const host = root ? hostLabel(root.authority) : LOCAL_HOST;
  const folders = (vscode.workspace.workspaceFolders || []).map((f) => normPath(root ? f.uri.path : f.uri.fsPath));
  return sessions.filter((s) => {
    if (s.host !== host) return false;
    const cwd = normPath(s.cwd);
    return !folders.length || folders.some((f) => cwd === f || cwd.startsWith(`${f}/`));
  });
}

function normPath(p) {
  return p.replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase();
}

// First start after the rename: take over settings and order, stop the old helper
function migrateOldState() {
  if (fs.existsSync(STATE_DIR) || !fs.existsSync(OLD_STATE_DIR)) return;
  fs.mkdirSync(STATE_DIR, { recursive: true });
  for (const name of ['settings.json', 'order.json']) {
    try {
      fs.copyFileSync(path.join(OLD_STATE_DIR, name), path.join(STATE_DIR, name));
    } catch {
      // not there
    }
  }
  try {
    const oldPid = Number(fs.readFileSync(path.join(OLD_STATE_DIR, 'helper.pid'), 'utf8'));
    if (pidAlive(oldPid)) process.kill(oldPid);
  } catch {
    // no old helper running
  }
}

// ---- Local sessions ----------------------------------------------------------

function readLocalSessions() {
  const dir = path.join(os.homedir(), '.claude', 'sessions');
  let names;
  try {
    names = fs.readdirSync(dir);
  } catch {
    return [];
  }
  const out = [];
  for (const name of names) {
    const m = SESSION_FILE.exec(name);
    if (!m || !pidAlive(Number(m[1]))) continue;
    try {
      out.push(toSession(LOCAL_HOST, JSON.parse(fs.readFileSync(path.join(dir, name), 'utf8'))));
    } catch {
      // file is being written - next poll
    }
  }
  return out;
}

// ---- Sessions in a remote window ----------------------------------------------

// Remote reads go through VS Code's remote connection, which belongs to the window. While Windows
// or Chromium let an unused window sleep, these reads hang until the window is used again. So
// they run in the background: the window file is still written every poll, with the last known
// remote sessions and their age (remoteAt), and the bar keeps showing them.
function refreshRemote() {
  if (remoteBusy || !remoteRoot()) return;
  remoteBusy = true;
  readRemoteSessions()
    .then((list) => {
      remoteCache = list;
      remoteAt = Date.now();
    })
    .catch(() => {
      // connection problem - keep the last known sessions
    })
    .finally(() => {
      remoteBusy = false;
    });
}

async function readRemoteSessions() {
  const root = remoteRoot();
  if (!root) return [];
  const host = hostLabel(root.authority);

  if (!remoteHomes || Date.now() - homesFetchedAt > HOMES_REFRESH_MS) {
    remoteHomes = await findRemoteHomes(root);
    homesFetchedAt = Date.now();
  }
  if (procAvailable === null) procAvailable = await exists(root.with({ path: '/proc/1' }));

  const out = [];
  let anyDir = false;
  for (const home of remoteHomes) {
    const dir = root.with({ path: `${home}/.claude/sessions` });
    let entries;
    try {
      entries = await vfs.readDirectory(dir);
      anyDir = true;
    } catch {
      continue;
    }
    for (const [name] of entries) {
      const m = SESSION_FILE.exec(name);
      if (!m) continue;
      // Crashed sessions leave their file behind: only count running processes
      if (procAvailable && !(await exists(root.with({ path: `/proc/${m[1]}` })))) continue;
      try {
        const bytes = await vfs.readFile(vscode.Uri.joinPath(dir, name));
        out.push(toSession(host, JSON.parse(Buffer.from(bytes).toString('utf8'))));
      } catch {
        // file is being written - next poll
      }
    }
  }
  // No sessions directory readable at all although there was one before: rather a connection
  // problem than "no sessions" - keep the last known state
  if (!anyDir && remoteAt > 0) throw new Error('remote sessions not readable');
  return out;
}

function remoteRoot() {
  if (!vscode.env.remoteName) return null;
  const uri = vscode.workspace.workspaceFolders?.[0]?.uri || vscode.workspace.workspaceFile;
  if (!uri || uri.scheme !== 'vscode-remote') return null;
  return uri.with({ path: '/', query: '', fragment: '' });
}

// Derive the connected user's home from the workspace path, otherwise try /root and /home/*
async function findRemoteHomes(root) {
  const wsPath = vscode.workspace.workspaceFolders?.[0]?.uri.path || '';
  const m = /^(\/root|\/home\/[^/]+|\/Users\/[^/]+)(\/|$)/.exec(wsPath);
  if (m) return [m[1]];
  const homes = ['/root'];
  try {
    for (const [name, type] of await vfs.readDirectory(root.with({ path: '/home' }))) {
      if (type & vscode.FileType.Directory) homes.push(`/home/${name}`);
    }
  } catch {
    // no /home
  }
  return homes;
}

// "ssh-remote+myserver" -> "myserver"; hex-encoded variants ({"hostName":...}) are decoded
function hostLabel(authority) {
  const i = authority.indexOf('+');
  const raw = i >= 0 ? authority.slice(i + 1) : authority;
  if (/^([0-9a-f]{2})+$/i.test(raw)) {
    try {
      return JSON.parse(Buffer.from(raw, 'hex').toString('utf8')).hostName || raw;
    } catch {
      // not JSON
    }
  }
  return raw;
}

// ---- Output --------------------------------------------------------------------

function toSession(host, d) {
  return {
    // One status file per Claude process. Its sessionId changes when the process switches to
    // another conversation (a fresh ID at startup, then the restored conversation), so the
    // pid identifies the session: otherwise the old ID lingers as a second, gray entry.
    key: `${host}|${d.pid || d.sessionId}`,
    host,
    short: shortLabel(host),
    // name: only a name the user set. Generated names are dropped: "derived" ("folder-b0") carries
    // no information, and "auto" (a title Claude writes from the conversation, e.g. "Commit ohne
    // Selbstnennung") changes over time.
    // title: Claude's name for the conversation, set by the user or generated; shown only if the
    // helper's "Names" setting asks for it.
    name: AUTO_NAME_SOURCES.has(d.nameSource) ? '' : d.name || '',
    title: d.nameSource === 'derived' ? '' : d.name || '',
    cwd: d.cwd || '',
    status: d.status || 'unknown',
    since: d.statusUpdatedAt || d.updatedAt || 0,
  };
}

// Abbreviation for the fallback tray icons: setting ampel.shortNames, otherwise the last
// IP octet or the first letter of the host name
function shortLabel(host) {
  const custom = vscode.workspace.getConfiguration('ampel').get('shortNames', {})[host];
  if (custom) return String(custom).slice(0, 3);
  const ip = /^\d+\.\d+\.\d+\.(\d+)$/.exec(host);
  if (ip) return ip[1];
  return (host.match(/[A-Za-z0-9]/)?.[0] || '?').toUpperCase();
}

// title: workspace name, used by the helper to find this window on the taskbar
// own:   sessions of this window, whose taskbar button gets flashed
function writeWindowFile(sessions, own) {
  try {
    fs.writeFileSync(windowFile, JSON.stringify({
      updated: Date.now(),
      remoteAt,
      title: vscode.workspace.name || '',
      own: own.map((s) => s.key),
      sessions,
    }));
  } catch {
    // helper is reading - next poll
  }
}

function updateStatusItem(sessions) {
  if (!sessions.length) {
    statusItem.hide();
    return;
  }
  const top = topStatus(sessions);
  statusItem.text = sessions.length === 1
    ? `$(circle-filled) Claude ${LABEL[top] || sessions[0].status}`
    : `$(circle-filled) Claude: ${summary(sessions)}`;
  statusItem.color = COLOR[top];
  statusItem.tooltip = sessions
    .map((s) => `${LABEL[s.status] || s.status}: ${s.host}${s.name ? ` (${s.name})` : ''} | ${s.cwd}`)
    .join('\n');
  statusItem.show();
}

function topStatus(sessions) {
  return sessions.reduce((top, s) => ((RANK[s.status] || 0) > (RANK[top] || 0) ? s.status : top), 'none');
}

function summary(sessions) {
  const counts = {};
  for (const s of sessions) counts[s.status] = (counts[s.status] || 0) + 1;
  return Object.keys(LABEL)
    .filter((k) => counts[k])
    .map((k) => `${counts[k]} ${LABEL[k]}`)
    .join(', ');
}

// ---- Taskbar helper ------------------------------------------------------------

function ensureHelper(force) {
  if (process.platform !== 'win32') return;
  if (!force && fs.existsSync(PAUSED_FILE)) return;
  const myVersion = ctx.extension.packageJSON.version;
  let helperPid = 0;
  try {
    helperPid = Number(fs.readFileSync(PID_FILE, 'utf8'));
  } catch {
    // no pid file
  }
  if (pidAlive(helperPid)) {
    // An older helper is replaced by ours; an equal or newer one stays
    let helperVersion = '0';
    try {
      helperVersion = fs.readFileSync(VERSION_FILE, 'utf8').trim();
    } catch {
      // helpers before 0.2.0 wrote no version
    }
    if (compareVersions(helperVersion, myVersion) >= 0) return;
    try {
      process.kill(helperPid);
    } catch {
      // already gone
    }
    force = true;
  }
  if (!force && Date.now() - lastSpawn < HELPER_RESPAWN_MS) return;
  lastSpawn = Date.now();
  // The helper is C# source (helper/Ampel.cs). Windows PowerShell compiles it in memory with
  // the C# compiler of the built-in .NET Framework and runs it: no executable is shipped or written,
  // and no script file is run, so the execution policy does not apply. Compile errors end up in
  // helper-error.log in the state directory.
  const source = path.join(ctx.extensionPath, 'helper', 'Ampel.cs');
  const references = ['System.Windows.Forms', 'System.Drawing', 'System.Web.Extensions', 'UIAutomationClient',
    'UIAutomationTypes', 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'WindowsFormsIntegration', 'System.Xaml', 'System.Management.Automation'];
  const host = [
    `$d = ${psQuote(STATE_DIR)}`,
    'try {',
    `  $n = ${references.map(psQuote).join(',')}`,
    '  Add-Type -AssemblyName $n',
    "  $r = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $n -contains $_.GetName().Name -or $_.GetName().Name -eq 'System.Core' } | ForEach-Object { $_.Location } | Select-Object -Unique)",
    `  Add-Type -Path ${psQuote(source)} -ReferencedAssemblies $r -ErrorAction Stop`,
    `  [AmpelForClaudeCode.Program]::Run($d, ${psQuote(myVersion)})`,
    "} catch { $_ | Out-File -LiteralPath (Join-Path $d 'helper-error.log') }",
  ].join('\n');
  // Spawned detached, PowerShell exits immediately; spawned attached, it dies with the window.
  // So a short-lived PowerShell starts the helper via Start-Process as an independent,
  // hidden process.
  const args = ['-NoProfile', '-NonInteractive', '-STA', '-Command', `"${host.replace(/\n/g, '; ').replace(/\{; /g, '{ ').replace(/; \}/g, ' }')}"`];
  const command = `Start-Process -FilePath powershell.exe -WindowStyle Hidden -ArgumentList @(${args.map(psQuote).join(',')})`;
  cp.spawn(
    'powershell.exe',
    ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(command, 'utf16le').toString('base64')],
    { stdio: 'ignore', windowsHide: true },
  );
}

function compareVersions(a, b) {
  const pa = a.split('.').map(Number);
  const pb = b.split('.').map(Number);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const d = (pa[i] || 0) - (pb[i] || 0);
    if (d) return Math.sign(d);
  }
  return 0;
}

function psQuote(s) {
  return `'${s.replace(/'/g, "''")}'`;
}

// ---- Helpers -------------------------------------------------------------------

function pidAlive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (e) {
    return e.code === 'EPERM';
  }
}

async function exists(uri) {
  try {
    await vfs.stat(uri);
    return true;
  } catch {
    return false;
  }
}

function rm(file) {
  try {
    fs.unlinkSync(file);
  } catch {
    // does not exist
  }
}

module.exports = { activate, deactivate };
