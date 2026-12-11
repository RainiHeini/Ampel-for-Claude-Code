# Changelog

## [0.21.2] - 2026-12-11

### Fixed

- The images in the README now show on the extension's page in VS Code. They are not part of the package; the build points them to the release's files on GitHub, as vsce does.

## [0.21.1] - 2026-12-11

### Changed

- README: new screenshot of the settings window with the *Names* choice, a note that a session name can be a title Claude generates from the conversation (shown only with the *Conversation title* setting), and updated tested versions (VS Code 1.143.1, Claude Code 2.1.345).

## [0.21.0] - 2026-12-11

### Added

- Settings window, *Taskbar bar*: choose which name the pills show. *Automatic* (as before: the name you gave the session with /rename, otherwise the window name), *Window name*, *Window name · session name*, or *Conversation title* (the title Claude gives the conversation, also when it generated it).

### Changed

- Tooltips, the context menu and notifications show the window name together with the session's name.
- Order and alert settings are remembered per window name (plus the name you gave the session), so they are kept when you switch the name setting. Alerts you turned off for a session with its own name need to be turned off again once.

## [0.20.2] - 2026-12-11

### Fixed

- Sessions are shown with their window name again instead of a title Claude Code generates from the conversation (newer Claude Code versions name sessions automatically). Names you set yourself are still shown.

## [0.20.1] - 2026-10-30

### Fixed

- A session no longer shows up twice for a few seconds (once gray, once in its color) when a VS Code window opens and Claude restores the last conversation. Sessions are now identified by their Claude process instead of the conversation ID, which changes at startup and on /resume or /clear.

## [0.20.0] - 2026-10-24

### Fixed

- Sessions of a VS Code window that Windows has put to sleep (covered and unused for a while) no longer disappear from the bar or get renamed to their folder name. The extension keeps reporting with the last known status of the remote sessions, and the tooltip says how old it is ("status from 5 min ago, window inactive").
- Closing a VS Code window removes its sessions from the bar right away, instead of showing them under their folder name for a few seconds.
- A session keeps its window name even while its window is not reporting.

## [0.19.1] - 2026-10-18

### Changed

- The *How it works* diagram also shows on the extension's details page in VS Code (PNG instead of SVG; VS Code does not display SVG images in extension READMEs).
- README: added the versions it was tested with.

## [0.19.0] - 2026-10-18

First public release.

- One status pill per Claude Code session in the Windows taskbar, for all open VS Code windows, local and Remote-SSH (also WSL and dev containers), with nothing installed on the servers.
- Click a session to bring its VS Code window to the front; drag to reorder; up to 3 rows; names shortened, then colored squares, then counts per status when space is short.
- Taskbar flashing, pulsing for finished sessions that were not opened yet, optional sounds and Windows notifications, alerts per session.
- Settings window, context menu, status bar item in every VS Code window.
