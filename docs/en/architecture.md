<p align="center"><b>English</b> · <a href="../zh-CN/architecture.md">简体中文</a></p>

# Architecture

This document describes how Ordoa is organized and where new code should go. For features and usage see [features.md](features.md) and [usage.md](usage.md).

## Overview

```text
Ordoa.App
  Views / ViewModels        MainWindow, PaneView, dialogs, sidebar, preview
  App services              preview, thumbnails, themes, clipboard, undo, dialogs,
                            single-instance, platform / FileManager1 integration
        │  IFileSystem, FileOperationService, SearchService, preview and dialog APIs
        ▼
Ordoa.Core
  Abstractions / Models     IFileSystem, FileEntry, capabilities, profiles
  FileSystems               Local, Trash, Archive, FTP/FTPS, SFTP, SMB, WebDAV, S3
  Services                  operations, search/index, archives, trash, tags, Git,
                            analysis tools, connections, settings, session, i18n
        │
        ▼
OS APIs / .NET libraries / optional external tools
```

File browsing and file mutations in the UI go through `IFileSystem`, not `System.IO` or a remote SDK directly. Local files, the trash, archives, and remote connections therefore share the same listing, sorting, selection, drag and drop, copy, search, preview, and properties pipeline.

## Projects and composition

| Project | Responsibility |
| --- | --- |
| `src/Ordoa.Core` | UI-independent models, file systems, services, utilities and localization maps |
| `src/Ordoa.App` | Avalonia views, view models, styles, assets, and app-level services |
| `tests/Ordoa.Core.Tests` | xUnit tests for Core behavior and in-process protocol servers |

`AppServices` is the application composition root: it creates settings, file system manager, operation queue, search/index, preview, themes, dialogs, clipboard, undo, and platform integrations. `MainViewModel` coordinates windows, tabs, sidebar, command palette, toasts, and session restore. `TabViewModel` owns up to two `PaneViewModel` instances; `PaneViewModel` (with its `Layout` partial) owns file-list state and view modes. Dialog view models live under `ViewModels/Dialogs`, with matching views under `Views`.

## File system abstraction

`IFileSystem` exposes path helpers (`NormalizePath`, `Combine`, `GetParent`, `GetName`, `IsRoot`, `GetDisplayPath`), metadata and I/O (`ListAsync`, `GetEntryAsync`, `ExistsAsync`, `OpenReadAsync`, `OpenWriteAsync`, `CreateDirectoryAsync`, `DeleteAsync`, `MoveAsync`, `CopyFileAsync`, `SetModifiedAsync`, `SetUnixModeAsync`, `GetSpaceAsync`), and `FileSystemCapabilities`.

| Provider | Backing implementation | Notes |
| --- | --- | --- |
| `LocalFileSystem` | .NET local I/O | OS paths, hidden files, symlinks, Unix permissions, extended attributes |
| `TrashFileSystem` | `TrashService` | Read-only facade for listing/opening trash; restore and delete go through `TrashService` |
| `ArchiveFileSystem` | ZIP/tar/7z/rar index | Virtual tree; entries are extracted to cache on demand |
| `FtpFileSystem` | FluentFTP | FTP and explicit FTPS |
| `SftpFileSystem` | SSH.NET | Password, key, and SSH Agent auth; ProxyJump |
| `SmbFileSystem` | SMBLibrary | SMB 2/3, port 445 |
| `WebDavFileSystem` | `HttpClient` | PROPFIND/GET/PUT/MKCOL/DELETE/MOVE/COPY |
| `S3FileSystem` | Built-in SigV4 client | Path-style or virtual-host requests, list/read/upload/copy/move/delete |

Capabilities are flags declared by each provider (`Read`, `Write`, `Delete`, `Rename`, `Symlinks`, `UnixPermissions`, `Trash`, `SpaceInfo`, `ServerSideCopy`, `SetModifiedTime`, …). The UI enables commands from capabilities instead of hard-coding provider names. Extend flags and defaults rather than adding type checks to views.

Path contract: local providers use OS paths (`/...`, `C:\...`); remote and archive providers use POSIX paths, with shared helpers in `FileSystemBase` (`PosixPath`). SMB converts separators internally, WebDAV maps paths to URLs, and `GetDisplayPath` removes credentials from displayed paths.

`FileSystemManager` caches one lazy session per saved profile ID (`ConcurrentDictionary<string, Lazy<Task<IFileSystem>>>`). Failed connections are removed from the cache; `ReconnectAsync` reuses a newer session created by another pane and disposes the old one. `CredentialStore` prefers `secret-tool` on Linux, Keychain (`security`) on macOS, and Windows Credential Manager, with a 0600 JSON fallback file.

## Operation engine

`FileOperationService` is a background queue built on `System.Threading.Channels` with up to four workers, a `ConcurrencyGate` for the configurable job limit, and a shared `BandwidthLimiter`.

- Copy/move requests are scanned first for total size, then stream in 128 KiB buffers (always streamed so pause can take effect mid-file).
- Local moves are attempted directly on the same file system; cross-file-system work streams through copy and delete. Cross-filesystem copies can skip paths matching the configured ignore rules (defaults on macOS: `.DS_Store` and `._*`) before scanning. Local copies preserve extended attributes, modification time, and Unix permissions where supported, and recreate symlinks when possible.
- Conflicts are resolved through `IConflictResolver`, returning replace, skip, keep-both/rename, or cancel, optionally applied to the whole batch. `DialogConflictResolver` in the App provides the UI.
- Progress is throttled and posted to the UI through the injected dispatcher; completion updates operation history and raises `Finished` for view-model refreshes and notifications.
- Pause/resume/cancel are per operation. Failed files are retained in `FailedTransfers` so retry only re-enqueues failed items instead of the whole batch.
- After copying, verification follows `CopyVerificationMode` (size, SHA-256, or off). Files that fail verification are marked as failures.
- `TransferJournal` persists pending copy/move requests to `pending-transfers.json` before queueing and removes them when done. On restart, `ResumePendingTransfersAsync` re-enqueues them; an affected file is copied again from the start, not resumed by byte offset.
- Undo/redo lives in `Ordoa.App.Services.UndoService` as session history for rename, move, trash, create, and copy operations, and checks target state before reverting. It is intentionally separate from the transfer queue.

## Search and indexing

`SearchQuery` parses name/glob terms, exclusions (`-word`), and field filters (`ext:`, `type:`, `size:`, `modified:`, `content:`, `tag:`, `color:`). `SearchService` walks any `IFileSystem` breadth-first with depth/result limits and progress reporting; `content:` scans up to 8 MB and skips binary files. Live filtering uses the same query parser without recursive scanning.

`SearchIndexService` is optional and disabled by default. It stores a local index under `~/.cache/ordoa/search-index` as 64 name-prefix buckets plus Bloom filters, metadata, and an append-only delta log. Watchers update the delta log incrementally; full rebuilds are written into a temporary directory and swapped into place. Configuration supports whitelist roots or blacklist roots with exclusions. Content, tag, color, remote, unavailable, or stale-index queries fall back to scan-based search.

## Archives, trash, preview and tools

- **Archives**: `ArchiveService` handles ZIP, tar, tar.gz, tar.zst, tar.xz, 7z, and rar; `ArchiveFileSystem` builds an index once and lazily extracts files to cache. Extraction validates destination paths to reject zip-slip and archive links. `ArchiveEditService` updates ZIP, tar, tar.gz, and 7z in place (built-in ZIP fallback when 7z is absent). Optional external tools: `7z` for 7z/rar, `zstd`/`xz` for compressed tar.
- **Trash**: `TrashService` is partial across platforms. Linux implements the freedesktop.org Trash specification (home trash plus `.Trash/$uid` / `.Trash-$uid`). macOS moves items with `/usr/bin/trash`, falls back to Finder automation when Full Disk Access is unavailable, and keeps sidecar restore metadata. Windows uses the Shell Recycle Bin, `SHFileOperation` fallback, and direct `$Recycle.Bin/$I`/`$R` parsing/merge.
- **Preview**: `PreviewService` reads bounded content for text (up to 512 KB), images, media metadata/thumbnails, archives, folders, Markdown, code, CSV, PDF, Office thumbnails, and binary info. Optional tools are `ffmpeg`/`ffprobe` and `pdftoppm`/`pdfinfo`; there is no WebView or browser engine. Code and plain text render through the custom-drawn `CodeView`/`CodeTextView`, which culls to the viewport, supports horizontal scrolling or wrapping, aligned line numbers, drag/reverse selection, copy and clear-on-blank. Syntax highlighting is skipped above 64 KB; `PreviewFormatter` provides read-only formatting for JSON/JSONC/XML/XAML/AXAML/SVG up to 64 KB. Markdown previews are capped at 128 KB, 500 blocks and 200-row × 64-column tables; CSV and Markdown tables render through a lazily drawn view with visible-only cells.
- **Analysis and Git**: `DiskUsageScanner` + `TreemapLayout`, `DuplicateScanner` (size → head/tail fingerprint → SHA-256), `FileCompareService`, `FolderCompareService`, `ImageConversionService`, and `GitService` (read-only `git status` / `git ls-files`).
- **Briefcase**: `BriefcaseService` implements the [Briefcase specification](briefcase-spec.md) as a three-way sync between any two `IFileSystem` instances. Scanning applies `BriefcaseExclusions` (case-insensitive `*`/`?`/`**`, trailing `/` directory and leading `/` anchoring rules) and compares workspace, briefcase, and local baseline by SHA-256 content hash; it produces a plan of uploads, downloads, deletions, and conflicts, revalidates hashes before writing, and writes to a temporary file before replacement. `BriefcaseConfig` maps to the hidden `.ordoa-briefcase.json` at the briefcase root (with exclusion rules, UUID, version, and preserved unknown fields), while `BriefcaseStore` keeps the local device ID, binding endpoints, and baselines in `AppPaths.BriefcaseFile` (`briefcases.json`). `BriefcaseDialogViewModel` / `BriefcaseWindow` provide binding management, exclusion editing, conflict policy, and sync preview for local folders and the current pane's remote NAS connections. Configuration persistence uses source-generated `CoreJsonContext` metadata for NativeAOT compatibility.
- **Metadata and files**: `TagService` persists tags/colors in `tags.json`; `BookmarkService`, `RecentService`, `SessionService`, and `WorkspaceService` persist user state through `JsonFile` and the source-generated `CoreJsonContext` (AOT-safe).

## Memory and resource bounds

- Preview loads are serialized through a semaphore. Local images decode directly through Skia without buffering the full encoded file; large local image byte fallback is capped at 64 MB and decoded dimensions are clamped. Quick Look suspends and clears the persistent preview panel content while open and refreshes it on close.
- `ThumbnailService` keeps a 160-entry, 4,000,000-pixel LRU cache with concurrency limit 3, reference-counted ownership and clamped decode sizes (width up to 256 px, height up to 2× width). Panes request at most 240 local or 64 remote thumbnails per directory and release thumbnails on navigation, tab deactivation and disposal.
- `CodeTextView` and `PreviewTableView` keep bounded 512-entry `FormattedText` caches and draw only visible rows/cells. Pane navigation history is capped at 100 entries and the Miller view caches at most 24 directories.
- Git status is filtered to displayed paths while cached repository counts are preserved (`CoversFile` distinguishes filtered results). Undo snapshots clear operation results after use, failure lists are capped at 500 entries, and search index, archive, closed-tab and dialog result collections release state on stop, close or dispose.

## UI patterns and threading

- **Context menus**: `PaneView` builds the file context menu from settings. `ContextMenuAdvancedCatalog` provides stable ids and normalization for advanced actions, which default into the **Advanced options** submenu and can be hidden, kept there, or promoted per item. The optional quick action row deduplicates list entries and preserves explicit permanent delete for local files.
- **Sidebar**: `SidebarSectionCatalog` defines section ids, default order, and default pins. `MainViewModel` distributes sections into top-pinned, scrolling, and bottom-pinned collections. Bookmark row compacting is scoped by the `bookmark` style class. On macOS, `VolumeInfo` classifies volumes as system, local fixed, removable/USB, mounted disk image, optical or network from `mount`, `hdiutil` and `diskutil`; disk images eject with `hdiutil detach`, removable/optical media with `diskutil eject`, local volumes unmount with `diskutil unmount`, and network mounts disconnect.
- **Drag and drop**: `FileDragContext` carries the in-process payload; `FileDropHelper` falls back to external file lists or text paths. `TransferModifiers` (pure Core logic) resolves copy/move from modifiers and same-file-system state. No-op drops onto the current folder or onto self are detected before enqueueing. The drop overlay shows copy/move/trash hints and stable target highlighting.
- **Threading**: Avalonia visual objects, including geometry and bitmap bindings, are created and accessed on the UI thread. `PaneViewModel.LoadAsync` marshals back to the UI thread. File system providers may use the thread pool internally, and callers decide their continuation context. `FileSystemWatcher` events are debounced and dispatched to the UI. Background operations use `CancellationToken`.
- **Settings and state**: `SettingsService` loads/saves JSON in `AppPaths` and exposes a `Changed` event. Platform integrations, search index configuration, and operation limits subscribe to setting changes. Compiled bindings are enabled by default, and the localization markup extension binds through compiled paths.
- **Icons and layout**: `Styles/Icons.axaml` is the single source for Phosphor Bold geometries on a fixed 256×256 frame; `FileIconCatalog` maps file kinds to the shared page icon family, while window caption glyphs use a 36×36 Breeze frame. List header drag/resize grips are overlays so labels align with cell content, and dialogs share a 32×32 icon badge and standardized gutters.

## Localization

Chinese source strings are the lookup keys: `L10n.T("设置")` in C# and `{loc:Tr 设置}` in XAML. Translation maps are embedded JSON resources under `Ordoa.Core/Localization` (`en`, `ja`, `ko`, `de`, `fr`, `es`; Chinese is the source language). Missing keys fall back to English and then to the Chinese source string.

`TrExtension` binds each UI string to a slot in `TrProxy.Values`, which refreshes on `L10n.LanguageChanged` so all XAML text updates without recreating windows. C# code calls `L10n.T` when building menus and messages; `MainViewModel` listens for language changes to rebuild sidebar, palette, and status text. `AppSettings.Language` (`System` or an explicit language) is applied before the main window is created.

## Extending the code

### Adding a remote protocol

1. Add the enum value, default port, display label, and URL/scheme parsing in `Models/ConnectionProfile.cs`.
2. Implement `IFileSystem` (prefer inheriting `FileSystemBase`) with listing, stream read/write, directory creation, delete, and move, and declare accurate capabilities.
3. Add the factory branch in `FileSystemManager.ConnectAsync`/`OpenAsync` and any connection-specific credentials or session handling.
4. Add the protocol choice and required fields in the connection dialog model/view.
5. Add tests with an in-process fake server for paths, encoding, recursive delete, and error mapping (see `WebDavTests` and `S3FileSystemTests`).

### Adding a context-menu action

Add an id/label to `ContextMenuAdvancedCatalog` if it belongs in Advanced options, add the relevant `ContextMenuShow*` setting and default (`ContextMenuTopLevelAdvancedItems` stores promoted ids), update the settings view model/UI, and place the item in `PaneView` where the action is available. Keep shortcut/command-palette behavior independent of context-menu placement.

## Testing

`Ordoa.Core.Tests` uses xUnit. Coverage includes path/sorting/formatting, local file system and operation state/verification, trash round trips, archives and compression, checksums, batch rename, compare/folder sync, briefcase (config round trips, exclusions, three-way sync, conflict copies, multiple devices, safe failures, and binding storage), image conversion, tags, Git, search/index, settings JSON, localization, sidebar/context-menu catalogs, and end-to-end protocol tests using in-process servers for WebDAV and S3.

- Trash tests point `XDG_DATA_HOME` at a temporary directory and disable parallel execution for the test collection.
- WebDAV tests use a minimal `HttpListener` server; S3 tests use a fake S3-compatible `HttpListener` server verifying SigV4 requests.
- Analysis, preview format, S3, search index, transfer journal, and platform helper tests cover platform-independent logic.

```bash
dotnet build Ordoa.slnx -c Release
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj -c Release
```
