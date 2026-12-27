<p align="center"><b>English</b> · <a href="../zh-CN/features.md">简体中文</a></p>

# Features

## Design goals

A file manager should not bury everyday actions under layers of menus. Ordoa keeps **navigation, selection, and opening** front and center, while actions such as copy, cut, archive, checksum, permissions, and remote connections live in context menus, overflow menus, and the command palette. The interface stays quiet, but the features are there when needed.

- **Minimal chrome**: single-row tab strip, breadcrumbs, list/grid views, and a slim status bar; the list view shows permissions and ownership.
- **Power features**: cross-filesystem transfer queue, XDG trash, archive browsing and extraction, SHA-256, chmod, remote sessions, and bookmarks; the grid view virtualizes by viewport, so very large folders stay responsive.
- **Native Linux experience**: XDG paths, XDG Trash, Unix permissions, the system keyring (libsecret), terminal launching, and disk mount points.
- **Keyboard-friendly**: every major action has a shortcut, `Ctrl+Shift+P` opens a searchable command palette, and common shortcuts can be rebound in Settings.
- **Latest Avalonia**: Avalonia 12.2, C# 14, and .NET 10; macOS and Windows builds are produced from the same codebase.
## Features

### Browsing and organization

- Tabs: create, duplicate, close, close others, middle-click close, and switch; drag to reorder, pin tabs, and restore recently closed tabs with `Ctrl+Shift+T`.
- Multiple windows and single-instance mode: `Ctrl+N` opens a new window; launching Ordoa again reuses the running process by default. Settings can choose whether external folder requests open in the current window or a new one, and multi-window mode can be disabled.
- Split panes: two panes per tab with a draggable divider; narrow panes automatically simplify their toolbars.
- List and grid views, with local image, PDF and video thumbnails in the grid; PDF and video frames use optional poppler/ffmpeg tools and are capped per listing.
- Breadcrumb navigation, an editable path bar (`Ctrl+L`), and back/forward/up history.
- Natural sorting (`file2` before `file10`) by name, size, modified time, type, permissions, or owner, with folders first.
- List, grid, tree, and Miller column views: the tree view expands child folders on demand; the Miller view browses multiple directory levels in columns, appends a column when a folder is clicked, opens files on double-click, and keeps Git markers and tag dots.
- Configurable list columns: size, modified time, type, permissions, owner, and an optional tag/color column; show/hide columns, drag column borders to resize, double-click a border to auto-fit, and drag the header grip to reorder. Widths and order are remembered globally and per folder.
- Three grid thumbnail sizes (small, medium, large) and three list row densities (compact, standard, spacious).
- Optional grouping in the list view by type, modified time, or size, with collapsible-style group headings.
- Folder sizes are not computed while a listing loads; right-click **Calculate Folder Size** measures selected folders recursively on demand.
- Hidden-file toggle, live name filtering, and recursive search with configurable depth and result limits.
- Search syntax: glob, `-exclude`, `ext:`, `type:`, `size:`, `modified:`, `content:`, `tag:`, and `color:`; recent searches, named saved searches, current-folder/full-disk scope switching, and Git status on search results.
- Optional local search index (off by default): whitelist mode indexes exactly the listed roots, blacklist mode indexes those roots while applying exclusion rules; watcher-driven incremental updates, periodic/manual rebuilds, and automatic fallback to the scan-based search for content, tag, color, or remote queries.
- Bookmarks, recent locations, and session restore (tabs and split panes); the trash entry is pinned to the bottom of the sidebar and always visible.
- Settings can show or hide each common location in the sidebar's **Places** section, with one-click reset to defaults.
- Sidebar sections can be shown/hidden, individually pinned to the top or bottom outside the scrolling area, and reordered from Settings; pinned sections stay visible while the remaining sections scroll.
- On macOS the disk list shows the system disk and user volumes under `/Volumes` by default; Settings can disable disks, show hidden system volumes, or add arbitrary custom paths.
- Disks are classified as local, removable/USB, mounted disk images (DMG/ISO), optical media, or network volumes. Disk images and removable media can be ejected, network mounts can be disconnected, and non-system local volumes can be unmounted; Linux also supports mounting unmounted removable devices.
- Every disk in the sidebar can be shown or hidden individually in Settings; saving refreshes the sidebar immediately, and the disk section is omitted when everything is hidden.
- On macOS, `.app` directories can be treated as applications: they show an application icon and type, launch on double-click, and offer **Show Package Contents** in the context menu. This can be disabled in Settings and is off by default on Linux and Windows.
- Linux disks can be mounted, unmounted, and ejected (preferring `udisksctl`); unmounted removable devices also appear in the sidebar, and GVfs mounts (MTP cameras/phones, SMB, SFTP, and others) appear as disks automatically.
- Filesystem watching: local folders refresh automatically after external changes (debounced).
- Internal and cross-application drag and drop; drag a multi-selection as one unit, drop onto a folder to move items into it, or drop onto the sidebar's **Trash** entry or the trash panel to move items to the trash; hold `Shift` while dropping on the trash to delete permanently.
- Drag modifiers: `Ctrl` copies and `Shift` moves; the default is to move within the same filesystem and copy across filesystems.
- Selection modifiers: `Ctrl+click` toggles selection, `Shift+click` selects a range, and dragging on empty space draws a selection rectangle; hold `Ctrl` or `Shift` while rubber-band selecting to add to the selection.
- System clipboard: copying or cutting local files writes both the file list and text paths, so other file managers can interoperate.
- Open With: on Linux, choose from installed applications and remember a default per extension; other platforms fall back to the system default application.
- System file manager integration: register as the default file manager and expose the `org.freedesktop.FileManager1` D-Bus interface for browser/IDE "show in folder" requests on Linux; Finder and Explorer reveal actions are available on macOS and Windows.
- Optional system-menu integration, off by default: Windows Explorer **Open in Ordoa** / **Open Ordoa here** verbs and a macOS **Open in Ordoa** Finder Quick Action. Both only write to the current user's registry or `~/Library/Services`.
- Seven neutral palettes (Graphite, Midnight, Slate, Ocean, Forest, Warm, Black) each have a deep dark variant and a pale light variant, applied consistently to windows, sidebars, lists, menus and dialogs.

### Search and filtering

- Typing filters the current folder live and supports name, glob, exclusion, ext/type/size/modified/tag/color syntax (`content` requires `Enter` for recursive search); press `Enter` for a recursive search, and use the button next to the search box for syntax help, history, and saved searches.
- Name matching supports `*` and `?` globs; multiple words must all match, and `-word` excludes matches and skips same-named folders (for example `-node_modules`).
- `ext:cs,json` filters by extension; `type:file|folder|image|video|audio|text|document|archive|code|config` filters by category.
- `size:>10MB` and `size:1KB..2MB` filter by size; `modified:>7d`, `modified:today`, and `modified:2024-01-01..2025-01-01` filter by modification time.
- `content:TODO` or `content:"hello world"` searches file contents (grep-style, skipping binary files and files larger than 8 MB).
- `tag:work`, `tag:work,urgent`, and `color:red` filter search results by file tags and colors.
- Search scope can switch between **Current Folder** and **Entire Disk / Entire Connection**; Git status is filled in for results in the background.
- The 20 most recent searches are saved automatically; named searches are kept indefinitely and can be removed from the search panel.

### Quick preview

- Select a file and press `Space` for Quick Look; press `Space` or `Esc` to close, or `Enter` to open the file. The context menu and command palette also provide preview commands.
- Persistent preview panel: toggle with `F3` or the eye icon in the toolbar (off by default); dock it on the right or bottom in Settings, and it refreshes automatically when the selection changes.
- Text, source code, configuration, CSV, SVG, and similar files are read as text with size limits; UTF-8, UTF-16, UTF-32, and GB18030 are detected automatically, with file name, encoding, line count, and related details.
- Text and code previews use a custom fast view: long lines scroll horizontally, word wrap can be toggled, and line numbers are shown by default for all text and code files. Both toggles are remembered across sessions. Drag or `Shift+click` to select text, `Ctrl/Cmd+A` selects all, `Ctrl/Cmd+C` copies, and `Esc` or clicking blank space clears the selection; the selection highlight is clear and readable.
- Code and configuration files get lightweight syntax highlighting up to 64 KB; larger files skip highlighting and use a plain fast path. CSV/TSV files render as bounded tables (up to 200 rows × 64 columns).
- Optional read-only auto-format preview (off by default; toggle it from the preview toolbar or Settings → Preview): supports JSON/JSONC/XML/XAML/AXAML/SVG up to 64 KB, never modifies the source file, and shows an explicit formatted-preview banner. The format button stays visible even when unavailable, rendered disabled with a tooltip explaining that the file is too large or the type is unsupported.
- Images use Avalonia/Skia native decoding, supplemented by the fully managed [SimdCodecs](https://www.nuget.org/packages/Sdcb.SimdCodecs) package for TIFF, JPEG 2000, QOI, Netpbm, and other formats; EXIF orientation, zooming, and the first frame of animations are supported.
- Video previews show a first-frame thumbnail plus duration, resolution, codec, bitrate, and audio tracks; audio previews show container, duration, codec, sample rate, and channels. Both use optional `ffmpeg`/`ffprobe`, which Ordoa does not bundle.
- ZIP/JAR/tar/tar.gz previews list the first 200 entries; folder previews list folder contents.
- Markdown previews render headings, paragraphs, lists, quotes, fenced code, tables, links and inline emphasis through a native Avalonia renderer; documents are bounded to 128 KB, 500 blocks and tables of up to 200 rows × 64 columns. Markdig is used only as a .NET parser.
- PDF previews are multi-page with previous/next and zoom controls when poppler-utils (`pdftoppm`/`pdfinfo`) is installed; Office/ODF/EPUB previews try to read embedded document thumbnails.
- Other binary files show type, size, timestamps, and a hexadecimal file-header dump; unknown formats fail visibly rather than silently.
- No WebView, browser engine, or native image-processing dependency is introduced.

### Git status

- When browsing a folder inside a Git repository, the status bar shows the current branch, ahead/behind counts, and the number of uncommitted changes.
- List and grid views show Git markers next to files and folders: modified, staged, untracked, conflicted, and others; committed files and folders with no changes show a green check; Git-ignored files use a separate dimmed style and a gray `I`, so they are not confused with dimmed hidden files.
- While browsing a parent folder outside the repository, the repository folder itself shows a `GIT` marker, and submodules show a special `S` marker.
- The **Git Status** window lists every uncommitted item, staging state, branch, and upstream information; double-click an item to jump to it.
- Quick Look and the preview panel show the repository, branch, ahead/behind state, staging counts, the selected item's status and the latest commit touching it. Folder listings inside previews use the same Git badges, clean checks, repository markers and ignored-file dimming as the main file list.
- The **Git** category in Settings can disable Git integration or control the status bar, preview details, file markers, green check, repository markers, submodule markers, and ignored-file dimming independently.
- Ordoa only reads `git status` and `git ls-files`; it never stages, commits, or modifies a repository. A `git` executable must be available on `PATH`.

### Disk analysis

- Disk usage analysis: an interactive treemap shows recursive folder usage, with drill-down, go-up, and rescan actions; the right side lists current-folder items and the largest files on the disk.
- Duplicate finder: group files by size, compute quick head/tail fingerprints for candidates, then verify contents with SHA-256; supports a minimum file size, group selection, select-all duplicates, and move-to-trash.
- Both analyses scan in the background with progress display and cancellation, and can be started from the file area's **Analysis Tools** context menu, the sidebar context menu, or the command palette.
- File comparison: select two files to view a side-by-side text diff (line-level LCS, with a line-by-line fallback for very large files) or a binary diff (size, SHA-256, and the offset of the first difference).
- Folder comparison and sync: recursively compare two folders, show left-only/right-only/newer/different/type-mismatch states, optionally compare file contents by SHA-256, filter to differences, preview with dry run, and queue per-row or bulk copies through the transfer engine.
- Tags and colors: right-click **Tags & Colors** to assign a color and multiple tags to files or folders; list and grid views show color dots and tags on hover. Tag data is stored separately in `tags.json` and works for local, remote, and archive paths.
- Batch image conversion: select multiple images and choose JPEG/PNG/WebP, quality, maximum dimension, output folder, and filename suffix; the default `-converted` suffix avoids overwriting originals.

### File operations

- Copy, cut, paste, move, rename, create folders/empty files, and delete permanently.
- Copy to… / Move to… destination pickers, duplicate in place, and paste clipboard items as symbolic links.
- Archive browsing: double-click a zip, tar, tar.gz, tgz, 7z, or rar to browse it level by level like a folder; files are extracted to a cache on demand and can be copied locally or previewed with `Space`. 7z/rar requires the system `7z` command-line tool; encrypted archives prompt for a password.
- Search inside archives: the search box and `content:` syntax also work inside archives, recursively from the current archive path.
- Extract selection to any folder: inside an archive, right-click **Extract To…** on selected files or folders; in a normal folder, the same command works on selected archives.
- Write inside archives: add files, rename, and delete entries in zip, tar, tar.gz, and 7z; rar is read-only. zip uses the built-in updater when 7z is unavailable; other formats require the system 7z.
- Undo/redo: session-level history covering rename, move, move-to-trash, create, and copy; a batch operation is merged into one entry. Before undoing, Ordoa checks whether targets are occupied or modified and reports conflicts instead of overwriting.
- Links: create symbolic links, relative symbolic links, or hard links from the context menu; hard links apply to files only.
- The Properties window can show extended attributes and POSIX ACLs and change owner/group with `chown`; on Linux, extended attributes and ACL text are editable directly, while macOS attributes are read through `xattr`. The latter usually requires administrator privileges.
- Optional administrator operations: delete, copy and move using pkexec on Linux, osascript on macOS, or Windows UAC. They are off by default and always require a system confirmation prompt.
- Local copies preserve extended attributes where possible; permissions and modification times follow the existing handling.
- Undo scope can be system-following, full (including copies), structural operations only, or disabled; Windows/macOS default to full undo, while Linux defaults to renaming, moving, trash, and creation only.
- Batch rename: find/replace, regex capture groups (`$1`, `${name}`), numbering, case conversion, extension and date variables; live preview checks illegal names, duplicates, and existing-file conflicts, and works on local and remote filesystems.
- Batch permissions/ownership: set the octal mode and owner/group for a multi-selection in one dialog; ownership changes are limited to local files and usually require administrator privileges.
- Before a batch copy/move, if same-named items are detected, Ordoa shows the destination paths and conflict list and can apply replace, skip, or keep-both to all; above 500 items only the first 500 are previewed, and the rest are asked about during execution.
- Operation queue: progress, speed, ETA, cancel, and error summaries; streaming copies across filesystems.
- The transfer panel expands automatically only for lengthy operations, so quick moves/deletes of small files do not interrupt browsing; transfers can be paused, resumed, and cancelled.
- Retries are per-file: failed items stay in the transfer panel, can be expanded, and only the failed files are retried instead of the whole batch.
- After copying, Ordoa verifies the destination file size by default; Settings can switch to SHA-256 or disable verification. Files that fail verification are marked and can be retried.
- Cross-filesystem copies can ignore matching file/folder rules (one glob per line, supporting `*` and `?`; macOS enables this by default and ignores `.DS_Store` and `._*`). Toggle or customize the rules in Settings → Browsing → Transfer.
- Settings can limit transfer speed (MB/s) and the number of concurrent transfer jobs (1–4); the speed limit is shared by all transfers.
- Transfer journal: unfinished copy/move requests are persisted and requeued after a restart. A resumed operation restarts the affected file copy; it does not resume a partially written file at a byte offset.
- The operation history window records this session's copies, moves, deletes, trash operations, and restores, including success/failure counts and error details.
- The undo history panel shows undoable and redoable steps with timestamps and can perform undo/redo directly.
- Conflict handling: replace, skip, keep both (auto-rename), and apply to all.
- Trash: Linux fully implements the freedesktop.org Trash specification (home trash and `.Trash-$uid` / `.Trash/$uid`) with restore, permanent delete, and empty; macOS uses the Finder Trash and `/usr/bin/trash`, falls back to Finder automation when Full Disk Access is not granted, and keeps Ordoa restore information; Windows uses the system Recycle Bin, with a direct `$I`/`$R` parser as a fallback when `Shell.Application` is unavailable. Settings → System & Integration → Permissions & Recycle Bin reports elevation, the Recycle Bin policy, and Controlled Folder Access state.
- Compression: ZIP, tar, tar.gz, tar.zst, tar.xz, and 7z; 7z supports compression level, split size, and optional password/header encryption; zstd/xz use the optional system command-line tools. Extraction validates paths and rejects zip-slip and archive links.
- Legacy ZIP filename encodings are detected automatically (UTF-8, GBK, Shift-JIS, CP437) and can be overridden in Settings for archives written without the UTF-8 flag.
- SSH config import reads concrete Host aliases, HostName, User, Port, IdentityFile and ProxyJump; Include globs and simple Match blocks are supported. Complex exec/localnetwork conditions are intentionally ignored.
- Passwords prefer the desktop keyring: libsecret on Linux, Keychain on macOS, and Windows Credential Manager on Windows; the 0600 JSON file remains only a fallback.
- Checksums: MD5, SHA-1, SHA-256, and SHA-512 with batch calculation and copy support; verify against GNU/BSD checksum files and switch algorithms without closing the dialog.
- Properties: type, path, size, timestamps, MIME type, Unix permissions (rwx and octal), owner/group (local and remote), symlink target, trash original location, and folder content statistics.
- Local chmod editing (and SFTP `chmod`).
- Copy path/name, open in terminal, and open with the system default application.
- Remote files can be downloaded to the cache and opened with a system application; changes saved externally are synced back automatically (can be disabled in Settings).
- The remote status bar shows the most recent directory listing latency (green ≤300 ms, yellow ≤1 s, red slower) and shows **Offline** on failure.
- Failed remote directory loads automatically rebuild the session and retry once; panes sharing a connection reuse the latest session to avoid unnecessary reconnects.
- Remote grid view can load image thumbnails (remote images up to 24 MB, local up to 200 MB).
- Remote video, audio, PDF, Office, and archive previews are downloaded to the cache on demand and passed to the built-in previewer or ffmpeg/pdftoppm; download limits are 512 MB (media), 128 MB (PDF/Office), and 256 MB (archives).

### Briefcase

- Briefcase: synchronize changes between a workspace folder and an ordinary folder on a USB drive, NAS, or another disk, similar to the classic Windows Briefcase. See the [Briefcase specification](briefcase-spec.md); desktop and future Android versions share the same hidden configuration and sync rules.
- Create and bind: open the **Briefcase** window from **Tools → Briefcase…** or the command palette, choose a local folder or the current pane's remote connection (for example an SMB/SFTP/WebDAV NAS) as the briefcase location, then bind a workspace folder; existing briefcases created by another device can also be opened.
- The briefcase root stores a hidden `.ordoa-briefcase.json` configuration containing format, version, UUID, name, creation time, and exclusion rules. This file never participates in sync and is never overwritten or deleted by sync.
- Exclusions: one rule per line, supporting `*`, `?`, `**`, trailing `/` for directories, and leading `/` for root anchoring, matched case-insensitively. Rules live in the briefcase's hidden file and travel with the USB or NAS folder. Excluded files and directories are never uploaded, downloaded, deleted, or modified on either side.
- Sync preview: scan both sides and show every relative path with its action (upload, download, delete, conflict) and explanation; click **Start Sync** to apply. Deletions and conflicts require an extra confirmation. Changes are detected by file SHA-256 content hash, not timestamps.
- Conflict handling: **Keep both** is the default—the briefcase version stays at the original path and the local version is saved on both sides as a matching ` (ordoa-conflict-<device short id>-<UTC time>)` conflict copy. Prefer local or prefer briefcase can also be selected. Modifications win over deletions.
- Safe writes: revalidate the current hash before writing and skip/report files changed after scanning; stream to a temporary file, verify the hash, then replace; report failures per item and keep the old baseline for failed items so they retry.
- Only regular files and their implicit directory structure are synced; empty directories, symlinks, and special files are ignored. Workspace and briefcase roots must not be equal or nested; case-only collisions and file/directory path collisions fail with an error.
- Not a backup: a briefcase synchronizes only the current state with no history, snapshots, or trash, and deletions propagate to the other side; keep another copy of important files.
- Per-device bindings and baselines are stored in a separate `briefcases.json` configuration; **Remove Binding** only clears this device's sync state and deletes no files on either side. v1 has no cross-device distributed lock, so do not sync the same briefcase from multiple devices simultaneously.

### Terminal and custom commands

- Terminal discovery: automatically detects common Linux, macOS, and Windows terminals and lets you choose the default terminal and which terminals appear in the context menu. On macOS it checks `PATH`, Homebrew/MacPorts paths, and locations such as `/Applications` and `~/Applications`, supporting Terminal, iTerm2, Ghostty, WezTerm, Kitty, Alacritty, Rio, Warp, Tabby, Hyper, MacTerm, and others. A manual-path mode can specify an executable and arguments directly.
- Open in terminal: available from the file area, sidebar, and command palette; the context menu can also choose among enabled terminals via **Open with Another Terminal**.
- Herdr: when `herdr` is detected, Ordoa offers a separate **Open in Herdr** action (off by default, enabled in Settings); it creates or attaches a Herdr workspace inside the current terminal.
- Custom commands: run scripts with placeholders such as `%f`, `%F`, `%n`, `%N`, `%d`, `%p`, and `%%`; configure the working directory, context-menu visibility, run-in-terminal, selection requirement, confirmation before running, piping selected paths to stdin, extra environment variables, and whether to pin the command to the toolbar. Commands are also added to the command palette.
- Command palette: ordered by usage frequency and recency; execution history is stored in Settings.
- Workspaces: save the current tabs and split layout from the command palette and restore them later as named workspaces; the workspace list is stored in a separate file.
- Cross-window tab dragging: drag a tab out of one window and drop it on another Ordoa window's tab strip; if the source window loses its last tab, it closes automatically.
- Recently closed windows: after closing a window, restore its tabs and split panes from the command palette's **Reopen Closed Window** command.
- Shortcut conflict detection: the shortcut list in Settings reports duplicate combinations live.

### Remote filesystems

| Protocol | Implementation | Notes |
| --- | --- | --- |
| FTP / FTPS | FluentFTP | Active/passive modes and explicit FTPS; optional manual trust for self-signed certificates |
| SFTP | SSH.NET | Password, private key (with passphrase), and SSH Agent authentication; known_hosts validation and TOFU |
| SMB 2/3 | SMBLibrary | List shares, browse, read/write, rename, and delete; fixed TCP port 445 |
| WebDAV | HttpClient | PROPFIND / GET / PUT / MKCOL / DELETE / MOVE / COPY with Basic authentication |
| S3 / S3-compatible | Built-in SigV4 client | AWS S3, MinIO, Cloudflare R2 and B2-compatible endpoints; path-style or virtual-host URLs; list, read, upload, copy, move and delete |

- Connection manager: save connections, initial paths, and password/private-key passphrase storage policies; supports password, private key, and SSH Agent authentication. Failed connections remain editable; saved connections can be hidden, duplicated, or deleted in Settings.
- Remote session reuse; the address bar accepts `sftp://`, `ftp://`, `ftps://`, `smb://`, `webdav://`, `https://`, `s3://`, and similar URLs.
- `~/.ssh/config` import expands `Include` globs, applies host/originalhost/user `Match` blocks, and reads HostName, User, Port, IdentityFile and ProxyJump.
- SFTP ProxyJump supports single and multi-hop SSH port forwarding; jump hosts are checked against known_hosts, and every hop can have its own username, port, password, private key or SSH Agent.
- Local network discovery uses native mDNS queries plus WS-Discovery and can fill in SFTP, SMB, FTP and WebDAV hosts without typing addresses.
- Remote-to-local and remote-to-remote copies/moves use the same streaming engine.
- In-dialog connection tests and friendly error messages.

### Interface and themes

- Light, dark, follow-system and high-contrast themes; five accent colors (jade, indigo, amber, rose, and violet).
- Seven neutral palettes with dark and pale light variants: Graphite, Midnight, Slate, Ocean, Forest, Warm and Black.
- Context menu customization: open-with, quick look, reveal, copy/move, tags, links, archive, tools, compare, terminal and other groups can be hidden from Settings → Context menu. Compression/extraction, checksum/analysis and comparison actions are grouped into submenus, popup height is configurable at 40%, 60% (default) or 80% of the screen, and an optional Windows 11 style quick action row is on by default on Windows and can be enabled on other platforms; actions already in the quick action row are not repeated in the list below. Less common actions (symlinks, batch rename, tags, links, tools, compare, image conversion, administrator actions, batch permissions and properties) live in an **Advanced options** submenu by default, and each can be hidden, kept there, or promoted to the top level in Settings.
- Compact mode; adjustable sidebar width; window size, sidebar state, sorting, and view preferences are persisted.
- Command palette (`Ctrl+Shift+P`) covering all major actions.
- Transfer panel, lightweight toasts, and an immersive custom title bar by default; tiling compositors such as niri, Sway, and Hyprland hide the custom window buttons automatically, and Settings can force them visible or restore the system title bar.
- Chinese, English, Japanese, Korean, German, French and Spanish UI; switch languages in Settings or follow the system. Untranslated entries fall back to English.
- Keyboard focus rings, accessible names for the main file list, search, path, preview and connection fields, and automation metadata for screen readers.
- Explanatory hints collapse into an info icon by default with the full text on hover; Settings → Appearance can disable collapsing and show the full text again.
- The About window shows a two-part version aligned with the git tag, a six-character commit hash, and AOT/runtime information.
- UI icons use embedded Phosphor Bold vector paths normalized onto a fixed 256×256 frame for consistent optical size and centering; file types share a unified page family, window caption glyphs keep the Breeze style, and no icon font is required.

## Not yet implemented

The following core file-related features are not currently implemented or scheduled for this release; they remain candidates for future work.

### Search and indexing

- Persistent full-text content index: maintain an incremental per-source index for text, source code, Markdown, JSON, CSV, PDF and DOCX; support BM25 ranking, highlighted snippets, paging, pending-index counters and index rebuilds, while keeping the existing `content:`, glob, exclusion, tag and color search syntax and saved searches. The current `content:` query scans on demand, reads only the first 8 MB, and does not extract text from PDF or DOCX.
- Image and video metadata index: index EXIF capture time, GPS, camera, lens, exposure and dimensions, plus video duration, resolution and codec; expose metadata columns, sorting by capture time, and filtering by date and location, and connect this to organize-by-capture-date. Only a small subset of EXIF orientation is read today, and video metadata is read only while previewing.
- Portable and offline index: keep an independent index directory per source that can live on the drive; allow browsing names and metadata and searching offline after the drive is disconnected, relocate it by volume identity after remounting or mount-path changes, and reconcile incrementally. The current index is a local cache only and falls back to scanning when unavailable.
- Indexing reliability: retry only failed rows when a batch contains bad records; keep unreadable files with an error reason; refuse a full sweep that would remove more than half of the source's records; reconcile changes made while Ordoa was stopped; handle case-only renames on case-insensitive volumes and non-UTF-8 file names; exclude Ordoa's own data directories.

### Media and preview

- Built-in video and audio preview playback: play, pause, seek, volume, fullscreen and zoom inside Quick Preview; show hover frame previews on the video timeline (thumbstrips); optionally fall back to proxy files when the original cannot be decoded; and provide a batch thumbnail generation/rebuild job with missing, stale and force modes plus progress, pause and resume. Currently only the first video frame and audio parameters are shown, and full playback is handed to the system application.
- Unified inspector: multi-selection properties; separate sections for metadata, derived files (thumbnails, caches and conversion outputs) and operation history; and an optional pop-out inspector window. The current UI has a single properties dialog and a preview panel.

### File operations

- Rule-based organize, flattening and folder merge: automatically move files into subfolders by modified time, created time or capture time (year, year-month or year-month-day), file kind or extension; flatten a directory with keep-both and skip conflict policies; preview the structure and conflict policy before merging folders. The current version has batch rename, conflict preview and folder-compare dry runs, but not rule-based organize, flattening or folder merging.
- Operation result preview: preview the final directory tree before copy, move, rename, organize and merge operations, and revalidate paths, conflicts and source state at dispatch so stale plans are not written. Conflict lists and some dry runs exist, but there is no unified result-tree preview with dispatch-time revalidation.
- S3 and object storage completion: multipart upload for large files, server-side copy, conditional writes (`If-Match` / `If-None-Match`), bucket-prefix indexing and search, and optional version-aware deletion and bucket trash prefixes. The current S3 implementation uses single-request PUTs and has limited support for these features.

### Filesystems and mounts

- System-level mounts by platform: use FUSE on Linux (with `/dev/fuse` and `fusermount3`); a localhost NFSv3 server with `/sbin/mount_nfs` on macOS (no kernel extension, with FSKit considered later); and evaluate WinFsp, Dokan, the Cloud Files API or a local SMB share on Windows. Mount local sources and remote connections as read-only directories first, serve listings and attributes from the index, read bytes on demand with block caching and read-ahead, report disconnected, permission and offline errors clearly, and unmount on exit. Writeable mounts are left for later evaluation.
- Copy-on-write fast copy and volume topology: use `clonefile` on APFS, reflink on Btrfs and ZFS, and block cloning on ReFS when source and destination share a volume, falling back to streaming copy; detect APFS containers and firmlinks, Btrfs subvolumes, and ZFS datasets and pools with capacity correction; show mounted, unmounted, locked and offline states accurately; and keep a stable volume identity across remounts and drive-letter changes.
- Hierarchical, drive-portable tags: support path hierarchy, color and icon; store tag data with the source or drive so it can rebind after the drive is moved to another machine. This is local drive portability only, not cross-device sync.

## More screenshots

| Grid view | Split panes |
| --- | --- |
| ![Grid](../screenshots/grid.png) | ![Split](../screenshots/split.png) |

| Command palette | Connection settings |
| --- | --- |
| ![Command palette](../screenshots/palette.png) | ![Connection](../screenshots/connection.png) |

| Remote SFTP | Quick preview |
| --- | --- |
| ![Remote](../screenshots/remote-sftp.png) | ![Quick preview](../screenshots/preview.png) |
