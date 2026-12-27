<p align="center"><b>English</b> · <a href="../zh-CN/limitations.md">简体中文</a></p>

# Known limitations

## Known limitations

- Trash: Linux fully supports browsing, restoring, and emptying. On macOS, `~/.Trash` is protected by TCC: Ordoa moves items with the system `trash` helper and asks Finder for listing/restore when Full Disk Access is not granted. Settings → System & Integration → Privacy & permissions shows the current Full Disk Access and Finder Automation status and links to the matching System Settings panes. On Windows, browsing and restore normally use the Shell; a direct `$Recycle.Bin/$I` parser keeps them working when `Shell.Application` is unavailable.
- SMB uses port 445 and does not yet support SMB over QUIC, encryption-required shares, or DFS redirection.
- SFTP `known_hosts` is read-only and is never written back to `~/.ssh/known_hosts`; unknown hosts have their fingerprints pinned in Ordoa's connection profile, and unknown raw ProxyJump hop keys fail closed (configured jump-host profiles can pin fingerprints). SSH `Include`, common `Match` conditions (`host`/`originalhost`/`user`), and single/multi-hop ProxyJump are supported; wildcard `Host` patterns and advanced `Match exec`/`localnetwork` conditions are ignored.
- WebDAV currently supports Basic authentication only; Digest, OAuth, and chunked uploads are not implemented.
- Quick Look is not a full media player; normal opening still uses the system default application unless a default was remembered in Open With.
- Markdown rendering is intentionally a preview subset, not a full CommonMark/GFM implementation; raw HTML is reduced to text and interactive scripts are never executed.
- Code highlighting is a compact lexer, not a language server; files larger than 64 KB skip highlighting and use a plain fast path, and uncommon languages fall back to plain monospaced text.
- Auto-format preview is view-only and limited to JSON/JSONC/XML/XAML/AXAML/SVG files up to 64 KB; it never writes to the source file and is disabled for larger files or unsupported types.
- The search index covers local files and the configured roots only. Content, tag, color, remote, and disabled/stale-index queries fall back to the scan-based search.
- Folder sync copies missing or newer files and creates directories; it does not delete extra items, so it is not a destructive mirror mode.
- A briefcase synchronizes only the current state and offers no version history, snapshots, or trash restore; deletions propagate to the other side, so it is not a backup. It synchronizes regular files and their implicit directories only, ignores empty directories, symlinks, and special files, rejects equal or nested workspace/briefcase roots, and reports case-only and file/directory path collisions as errors. v1 has no cross-device lock; do not sync the same briefcase from multiple devices simultaneously.
- Transfer journal recovery requeues unfinished copy/move operations after a restart, but a partially copied file is copied again from the start rather than resumed at a byte offset.
- Default file-manager registration and `org.freedesktop.FileManager1` are currently Linux-only. Windows and macOS provide opt-in Explorer/Finder context actions instead; they do not change the system default file manager.
- S3 uses single-request PUTs and does not yet implement multipart upload, bucket policy, versioning, object ACL or server-side encryption settings.
- Network discovery is best effort: mDNS/WS-Discovery may be blocked by firewalls, container networking or a busy port 5353.
- ProxyJump per-hop credentials are configured in the connection dialog and stored in the system keyring. Advanced `Match exec`/`localnetwork` rules are still ignored.
- Elevated operations are synchronous external commands without transfer progress; they are intended for occasional permission repairs, not bulk work.
- New language files cover the common UI; less common strings fall back to English until translated.
- Undo history is kept only for the current session and is cleared when Ordoa exits. Permanent deletion, emptying the trash, overwriting copies/moves, and operations outside the undo scope cannot be undone and clear the history, preventing `Ctrl+Z` from undoing older steps by mistake.
- System-level mounts are not implemented.
- Linux prefers the native Wayland backend (Avalonia 12.2, experimental) and falls back to X11/XWayland when no compositor is available. Set `ORDOA_NO_WAYLAND=1` to force X11. On Wayland, KDE global menus, window icons, and background blur are not yet available.
