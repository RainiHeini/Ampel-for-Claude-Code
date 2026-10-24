# Changelog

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
