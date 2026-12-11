# Ampel for Claude Code

*"Ampel" is German for traffic light.*

**Status lights for your [Claude Code](https://code.claude.com) sessions in VS Code — right in the Windows taskbar, for all your VS Code windows at once.**

Ampel for Claude Code is a **VS Code extension** that you **install locally on your Windows machine**. It watches the sessions of the Claude Code extension in **every VS Code window you have open in parallel** — local workspaces as well as **remote sessions over Remote-SSH** (also WSL and dev containers) — and shows each session as a small pill right inside the Windows taskbar. You see at a glance which session is still working, which one is waiting for you and which one is done, even while VS Code is in the background — and a click on a session takes you straight to its VS Code window.

![Ampel for Claude Code in the Windows taskbar: three sessions changing between working, waiting and idle; finished sessions pulse until opened](docs/status-changes.gif)

- **One extension, all windows:** install it once locally; it picks up the sessions of all open VS Code windows, local and remote.
- **Nothing on the servers:** remote sessions are read through the connection VS Code already has open. No agent, no hooks, no open ports.

It is made for **Claude Code in VS Code**; other Claude Code surfaces such as the desktop app or the web are not covered.

| Color | Claude status | Meaning |
|---|---|---|
| 🟡 yellow | `waiting` | waiting for you (question, permission prompt) |
| 🔴 red | `busy` | working |
| 🟢 green | `idle` | done / nothing to do |

> **Unofficial.** This project is not affiliated with or endorsed by Anthropic. Claude and Claude Code are trademarks of Anthropic. The extension relies on an internal, undocumented status file of Claude Code that may change with any update.

## Features

- **One pill per session** in the taskbar, labelled with the VS Code workspace name (or the folder name for sessions without a VS Code window, e.g. in tmux), or with the session's own name if you gave it one; the [settings window](#settings-window) offers other choices.
- **Finished, not opened yet:** when a session finishes while you are looking elsewhere, its green square pulses slowly until you open its window (or Claude continues there), so you know which one is new. Optionally it also pulses for a few seconds when its window is already in front.
- **Hover** for details: name, status, since when, host and folder of every session.
- **Click** a session to bring its VS Code window to the front.
- **Drag** a session to reorder; the order is remembered per host and workspace (and the session's own name, if you gave it one). New sessions are appended at the end.

  ![Dragging a session to another position](docs/drag-reorder.gif)

- **Right-click** for the [context menu](#context-menu): all sessions, alerts per session, settings.
- **[Settings window](#settings-window)** for the bar, flashing, sound (per event, volume, custom WAV files, preview) and notifications.
- **Many sessions:** sessions are laid out in a grid of up to 3 rows (automatic mode picks the row count that shows the most readable text). Drag the bar's left edge to make it narrower. When space runs short, names are shortened, then only the colored squares remain, then one count per status; if not even that fits, the notification area icons take over.

  | Six sessions in two rows | Summary when space is very short |
  |---|---|
  | ![Six sessions in two rows](docs/bar-two-rows.png) | ![Counts per status: 4 waiting, 8 working, 12 idle](docs/bar-summary.png) |

- **Taskbar flashing:** when a session starts waiting for you or finishes, the taskbar button of its VS Code window flashes and stays highlighted until you click it (not if that window is already in front). If Claude continues working in the meantime, the highlight is removed. With combined (grouped) taskbar buttons — the Windows default, where all VS Code windows share one button — the whole VS Code button lights up, but when you hover over it, only the window that needs you is highlighted in the thumbnail previews. Which events flash can be configured in the settings, globally and per session.
- **Sound (optional, off by default):** a noticeable Windows sound when a session waits for you, a subtle one when it finishes (the built-in Windows sounds, amplified because they are mastered very quietly), or any WAV file you choose, each with its own volume. By default no sound while that session's window is in front; at most one sound at a time.
- **Windows notifications (optional, off by default):** a notification when a session waits for you and/or finishes, showing only the session name and host.
- **Status bar item** in every VS Code window showing that window's own sessions.
- **Remote-SSH, WSL, containers:** works for every VS Code remote window without installing anything on the server.
- **Fallback:** if the taskbar can't be embedded into, the helper shows colored icons in the notification area instead.

## Context menu

Right-click the bar (or a session in it):

![Context menu with the session list and settings](docs/context-menu.png)

| Entry | Effect |
|---|---|
| **Alerts for *session*** | Only when you right-click a session: switch flashing, sound and notifications off or on for that session. Remembered per host and workspace. |
| *session list* | All sessions with status, since when, host and folder; click one to bring its window to the front. |
| **Settings...** | Opens the [settings window](#settings-window). |
| **Quit Ampel** | Stops the taskbar helper until you run **Ampel: Start taskbar helper** from the command palette. |

## Settings window

Opened from the context menu (**Settings...**) or with **Ampel: Settings** from the VS Code command palette. It belongs to the taskbar bar, not to a particular VS Code window, and the settings apply to all windows on this machine. Changes take effect immediately and are saved.

![Settings window with bar, flashing, sound and session options](docs/settings.png)

- **Taskbar bar:** number of rows (*Automatic*, 1, 2, 3); which name the pills show (*Automatic*: the name you gave the session with `/rename`, otherwise the window name; *Window name*; *Window name · session name*; *Conversation title*, the title Claude gives the conversation); *Reset width* after you limited the width by dragging the bar's left edge, whether finished sessions pulse until you open their window (on by default), and whether they also pulse for 5-30 seconds when their window is in front (off by default).
- **Flash taskbar button:** when waiting for input and/or when finished (both on by default).
- **Sound:** per event on/off (both off by default), the sound (default, any Windows sound or a custom WAV file), volume and a *Play* button; optionally also when the session's window is in front.
- **Notifications:** Windows notifications when waiting for input and/or when finished (off by default), optionally also when the window is in front, with a *Send test notification* button. They appear with "Windows PowerShell" as sender (the helper runs in Windows PowerShell) and follow the Windows notification settings.
- **Sessions:** alerts (flashing, sound and notifications) per session.

## How it works

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/how-it-works-dark.png">
  <img alt="Claude Code sessions on remote machines (read through VS Code's existing remote connection) and local sessions are read by the Ampel extension in every VS Code window, which writes one status file per window; the taskbar helper turns them into the pill bar, flashing, sound, notifications and the settings window." src="docs/how-it-works-light.png" width="900">
</picture>

1. **Claude Code** maintains a status file per running session in `~/.claude/sessions/<pid>.json` (`busy`, `waiting`, `idle`), on whatever machine it runs.
2. **The extension** (`extension.js`) is a *UI extension*: it is installed once on your Windows machine and runs locally in every VS Code window — including remote windows. Every 1.5 s it reads the status files locally and, in remote windows, through VS Code's own remote file system API, i.e. over the connection VS Code already has open. Crashed sessions are filtered out via `/proc/<pid>` (Linux) or the process list (Windows). The result goes into a small JSON file per window under `%LOCALAPPDATA%\ampel-for-claude-code\windows\`.
3. **The helper** (`helper/Ampel.cs`, C# with WinForms and WPF) is started by the extension once, merges the files of all windows, draws the bar and provides the settings window. It is shipped as source: Windows PowerShell compiles it in memory with the C# compiler of the .NET Framework that is part of Windows, so no executable is shipped or written to disk. Like [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor), it embeds a child window into the taskbar; on Windows 11 it has to be a layered window, otherwise the XAML taskbar covers it. The helper exits by itself about 30 s after the last VS Code window is closed.

## Requirements

- Windows 10 or 11 (the taskbar helper is Windows-only; on other systems only the status bar item works)
- VS Code 1.94 or newer with the Claude Code extension
- .NET Framework 4.8 and Windows PowerShell 5.1 — both part of every supported Windows 10 and 11, nothing to install

**Tested with:**

| Component | Version |
|---|---|
| Windows | Windows 11 Pro 26H2 (build 26300), at 100 % (1920×1080) and 200 % (3840×2160) scaling |
| VS Code | 1.143.1, with Remote - SSH 0.128.0 |
| Claude Code extension | 2.1.345 (local and remote) |
| .NET Framework | 4.8.1 |
| Windows PowerShell | 5.1.26100 |
| Remote machines | Debian Linux via Remote-SSH (servers and a Debian 12 container) |

Older versions within the requirements above will likely work but have not been tested.

## Installation

1. Download `ampel-for-claude-code-<version>.vsix` from the [releases](../../releases) page (or build it yourself, see [Development](#development)).
2. Install it in VS Code — any of these works:
   - **Extensions view:** open the Extensions view (`Ctrl+Shift+X`), click the `···` menu at the top → **Install from VSIX…** and pick the file.
   - **Drag & drop:** drag the `.vsix` file onto the Extensions view.
   - **Command line:** `code --install-extension ampel-for-claude-code-<version>.vsix`

   Double-clicking the `.vsix` does not work reliably: VS Code doesn't register the file type, and if Visual Studio is installed, its own installer grabs the file and fails.
3. That's it. VS Code activates the extension in all open windows right away (including remote windows); the bar appears in the taskbar as soon as a Claude Code session is running.

Install it once on every Windows machine you work from. **Nothing needs to be installed or configured on your servers.**

To update, install the newer `.vsix` the same way; to uninstall, remove *Ampel for Claude Code* in the Extensions view.

## VS Code settings

| Setting | Description |
|---|---|
| `ampel.shortNames` | Abbreviations (max. 3 characters) per host for the fallback notification area icons, e.g. `{ "debian": "D", "local": "PC" }`. |

Commands: **Ampel: Settings** opens the settings window; **Ampel: Start taskbar helper** restarts the helper after you quit it from its menu.

The bar, flashing and sound are configured in the [settings window](#settings-window).

## Security & privacy

- Reads only `~/.claude/sessions/<pid>.json` (pid, session id, folder, name, status — no conversation content, no credentials) and checks `/proc/<pid>`. Note that the name can be a title Claude Code generates from the conversation; it is shown only with the *Conversation title* setting, which is off by default. If the workspace is not inside a home directory, it also lists `/home` to find the sessions directory.
- Writes nothing to servers, opens no ports, makes no network requests, opens no additional SSH connections, has no dependencies.
- Like any VS Code extension, it technically has the same reach as your VS Code remote connection; the code is small enough to review in a few minutes.
- No executable: the helper is C# source that Windows PowerShell compiles in memory at start (`Add-Type`). No script file is run, so the PowerShell execution policy is not involved, and no system setting is changed. The process you see is `powershell.exe`; it runs as your user without admin rights.

## Limitations

- **Undocumented data source:** the session status file is internal to Claude Code and may change or disappear with an update.
- **Taskbar embedding is not an official Windows API** and may break with Windows updates or be blocked by security software; the helper then falls back to notification area icons.
- Primary monitor only. Tested at 100 % (Full HD) and 200 % (4K) scaling; the scaling factor is taken from the taskbar, so a changed scaling applies right away without signing out.
- The bar sits between the last app button and the notification area and never grows over app buttons.
- A window is matched to its sessions by the workspace name in the window title; two windows with the same workspace name are ambiguous.
- Sessions on a server are only visible while a VS Code window is connected to that server.

## Troubleshooting

Set these environment variables for your user and restart VS Code:

| Variable | Effect |
|---|---|
| `AMPEL_LOG=C:\path\to\ampel.log` | helper writes a log (embedding, errors, windows not found) |
| `AMPEL_ICONS=1` | force notification area icons instead of the taskbar bar |

If the bar does not appear at all, look at `%LOCALAPPDATA%\ampel-for-claude-code\helper-error.log` (e.g. compile errors, or PowerShell running in Constrained Language Mode on managed machines, which blocks compiling).

State files live in `%LOCALAPPDATA%\ampel-for-claude-code\` (window files, `helper.pid`, `helper.version`, `order.json`, `settings.json`, `paused`, `helper-error.log`).

## Development

- `extension.js` — VS Code extension (plain JavaScript, no build step)
- `helper/Ampel.cs` — taskbar helper and settings window (C# 5, the language level of the compiler built into .NET Framework; keep it ASCII-only)
- `docs/make-diagram.py` — generates the light and dark *How it works* diagrams as SVG; the README uses PNGs rendered from them at 2x (e.g. with a browser), because VS Code's extension page does not show SVG images
- `build-vsix.py` — packages the extension as `.vsix` without npm/vsce (Python 3). Like vsce, it rewrites the README's relative image paths to the files of the release tag on GitHub (`raw.githubusercontent.com/…/v<version>/docs/…`), so in a local build they show only once that tag is pushed:

  ```
  python build-vsix.py
  code --install-extension ampel-for-claude-code-<version>.vsix
  ```

- `scripts/check-helper.ps1` — compiles the helper the way the extension does at runtime (also run by CI): `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-helper.ps1`
- `CHANGELOG.md` — changes per version; also used as release notes

After changing the helper, bump the version in `package.json`: a newer extension replaces an older running helper automatically.

**CI and releases** (GitHub Actions, on a Windows runner): every push to `main` checks the extension, compiles the helper with Windows PowerShell 5.1 and .NET Framework, and builds the `.vsix`. To publish a release, bump the version in `package.json`, add a section for it to `CHANGELOG.md`, commit, and push a tag `v<version>` (e.g. `v0.20.0`). The release workflow checks that tag and version match, builds the `.vsix` and creates the GitHub release with the changelog section as release notes.

## License

[MIT](LICENSE)
