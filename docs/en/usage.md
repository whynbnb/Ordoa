<p align="center"><b>English</b> · <a href="../zh-CN/usage.md">简体中文</a></p>

# Usage and configuration

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+T` / `Ctrl+W` | New tab / close tab (closing the last tab closes the window) |
| `Ctrl+Shift+T` | Restore the most recently closed tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Alt+1…9` | Switch to tabs 1–9 |
| `Ctrl+\` | Toggle split panes |
| `Ctrl+L` | Edit the address |
| `Ctrl+F` | Focus search; `Enter` starts a recursive search |
| `Ctrl+H` | Show/hide hidden files |
| `Ctrl+D` | Add a bookmark |
| `Ctrl+1` / `Ctrl+2` | List / grid view |
| `Ctrl+Shift+P` | Command palette |
| `Ctrl+,` | Settings |
| `Space` | Quick Look the selected file / close the preview |
| `F3` | Show / hide the persistent preview panel |
| `Enter` / `Esc` | Open the file in preview / close preview |
| `Enter` / `Backspace` | Open / go to parent |
| `Alt+←` / `Alt+→` / `Alt+↑` | Back / forward / parent |
| `Alt+Home` | Home folder |
| `Alt+Enter` | Properties |
| `F1` | About and all shortcuts |
| `F2` | Rename |
| `Ctrl+Shift+R` | Batch rename |
| `Ctrl+Shift+O` | Open With |
| `Ctrl+N` | New window |
| `F5` | Refresh |
| `F9` | Show/hide the sidebar |
| `F11` | Fullscreen |
| `Delete` / `Shift+Delete` | Move to trash / delete permanently |
| `Ctrl+C` / `Ctrl+X` / `Ctrl+V` / `Ctrl+A` | Copy / cut / paste / select all |
| `Ctrl+Z` / `Ctrl+Shift+Z` | Undo / redo (`Cmd` on macOS) |
| `Ctrl+Shift+N` | New folder |

Mouse: double-click to open; side buttons navigate back/forward; `Ctrl+click` / `Shift+click` add to or extend the selection; drag a multi-selection as one unit to move or copy; drop on the sidebar's **Trash** to move to trash; `Ctrl`/`Shift` force copy/move. Middle-click a file to open its containing folder in a tab, middle-click a tab to close it, and right-click for the full context menu.
## Configuration and data

XDG paths are used on Linux:

| Content | Path |
| --- | --- |
| Settings | `~/.config/ordoa/settings.json` |
| Connections | `~/.config/ordoa/connections.json` |
| Credential fallback file (0600) | `~/.config/ordoa/credentials.json` |
| Bookmarks / session / recent | `~/.config/ordoa/{bookmarks,session,recent}.json` |
| Pending transfer journal | `~/.local/share/ordoa/pending-transfers.json` |
| Thumbnails / temporary downloads | `~/.cache/ordoa` |
| Search index | `~/.cache/ordoa/search-index` |
| Logs | `~/.local/state/ordoa/ordoa.log` |
| Trash | Linux: `~/.local/share/Trash` (see the XDG Trash specification); macOS: `~/.Trash` |
| Publish/package output | `artifacts/` (gitignored) |

macOS uses `~/Library/Application Support/Ordoa` and `~/Library/Caches/Ordoa`; Windows uses `%APPDATA%\Ordoa` and `%LOCALAPPDATA%\Ordoa`.

When registered as the default file manager on Linux, Ordoa writes the user-level `~/.local/share/applications/ordoa.desktop` and `~/.local/share/dbus-1/services/org.freedesktop.FileManager1.service`, and runs `xdg-mime default ordoa.desktop inode/directory`.

### Credential security

- Linux prefers `secret-tool` (Secret Service / libsecret) for passwords.
- macOS prefers `security` (Keychain).
- When unavailable, Ordoa falls back to a JSON file readable only by the current user (0600); this is a deliberate compatibility path, not encrypted storage.
- SFTP prefers `~/.ssh/known_hosts` for host-key validation (hashed hostnames, wildcards, and non-default ports are supported); first connections to unknown hosts use TOFU and record the SHA-256 fingerprint in the connection profile, rejecting later mismatches. `ORDOA_KNOWN_HOSTS` can point to a custom known_hosts file.
- FTPS/WebDAV validate certificates by default; self-signed or invalid certificates are accepted only when explicitly enabled in the connection settings.
- Plain FTP and HTTP WebDAV provide no transport encryption; prefer SFTP/FTPS/HTTPS.
## Architecture

See [architecture.md](architecture.md) for module responsibilities, the threading model, and the steps for adding a new protocol.

```
src/Ordoa.Core
├── Abstractions/      IFileSystem, FileSystemBase
├── FileSystems/       LocalFileSystem, TrashFileSystem
│   └── Remote/        FTP, SFTP, SMB, WebDAV
├── Models/            FileEntry, connection profiles, volumes, capabilities
├── Services/          operation queue, search, archives, trash, credentials, connections, settings, sessions
└── Util/              POSIX paths, natural sorting, formatting, XDG paths

src/Ordoa.App
├── Views/             MainWindow, PaneView, dialogs
├── ViewModels/        MainViewModel (with Palette partial), PaneViewModel
│                      (with Layout partial), tab/pane and dialog view models
├── Services/          themes, clipboard, thumbnails, shell, dialogs, icons
├── Styles/            colors, icons, control styles
└── Assets/            application icons

tests/Ordoa.Core.Tests
├── paths/formatting/sorting
├── local filesystem and operation engine
├── trash (XDG round trips)
├── compression/extraction
├── SHA-256
└── WebDAV (in-process WebDAV server end to end)
```

- **Path contract**: local paths use OS paths; remote filesystems use POSIX paths. `IFileSystem` exposes `Combine / GetParent / NormalizePath / GetDisplayPath`, and the UI never concatenates remote paths itself.
- **Operation engine**: a single background queue with cross-filesystem streaming copies, recursive folders, conflict policies, cancellation, and throttled progress; direct moves are attempted only within the same filesystem instance and fall back to copy-then-delete on failure.
- **UI thread safety**: the operation queue reports state through the Dispatcher; pane loading creates visual-related objects on the UI thread.
- **Linux-specific capabilities** are declared through `FileSystemCapabilities`; the UI enables or disables commands by capability rather than hard-coding protocol names.
