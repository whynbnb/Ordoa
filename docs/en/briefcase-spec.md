<p align="center"><b>English</b> · <a href="../zh-CN/briefcase-spec.md">简体中文</a></p>

# Ordoa Briefcase Specification (Version 1)

Status: **stable**. This document defines the portable "briefcase" directory format and sync rules shared by Ordoa desktop and future Ordoa Android versions. Implementations must follow this document; fields or behavior not defined here must not be required for interoperability.

## 1. Purpose and boundaries

A briefcase is an ordinary folder containing payload files and one hidden configuration file. It synchronizes a local workspace folder with a folder on a USB drive, NAS, or another disk:

- Multiple devices can exchange changes through the same briefcase, similar to the classic Windows Briefcase;
- **It is a simplified backup-like sync, not a backup**: it stores only the current state and has no history, snapshots, trash, or restore features;
- Deletions propagate to the other side;
- There is no cross-device network protocol; all sync happens by reading and writing the same folder;
- No server, database, or specific filesystem is required. A client only needs to list, read, write, rename, and delete regular files.

Examples of supported storage: local paths, mounted USB drives on exFAT/FAT32/NTFS, and Ordoa connections such as SMB, SFTP, WebDAV, FTP, and S3. v1 synchronizes regular files only; empty directories, symbolic links, devices, sockets, FIFOs, and other special entries are neither synchronized nor followed.

## 2. Directory layout and reserved names

```text
<briefcase-root>/
  .ordoa-briefcase.json        # required hidden config/control file
  ...                          # regular files at their relative paths
  subdir/
    file.txt
```

- `.ordoa-briefcase.json` must live at the briefcase root and is the only persistent control file in v1. Clients must never treat it as payload, overwrite it, or delete it during sync.
- Any path whose file name starts with `.ordoa-briefcase.tmp-` is a temporary file created by a client. All clients must ignore these names, clean up after failures where possible, and may ignore or clean leftovers during scanning.
- Apart from the reserved names above, other dot-prefixed files are normal payload and must be synchronized unless excluded.
- Directories are implied by file paths. Empty directories are not tracked, and directory timestamps are not preserved.
- Paths other than the reserved control names are preserved verbatim: no renaming, no Unicode normalization, and no case folding.

## 3. Configuration file `.ordoa-briefcase.json`

UTF-8 encoded. Writers emit no BOM; readers may accept an optional UTF-8 BOM. JSON whitespace and indentation are insignificant. Pretty-printed JSON with a trailing newline is recommended.

| Field | Type | Required | Meaning |
| --- | --- | --- | --- |
| `format` | string | yes | Must be `"ordoa-briefcase"`. |
| `version` | integer | yes | Must be `1`. Values greater than 1 are newer versions; clients must refuse to write and ask the user to upgrade. Values less than or equal to 0 are invalid. |
| `id` | string | yes | Unique briefcase identifier, recommended lowercase hyphenated UUID (RFC 4122). It must not change during the briefcase's lifetime and identifies local bindings. |
| `name` | string | no | Display name for UI; it has no effect on sync logic. |
| `createdAt` | string | no | ISO 8601 / RFC 3339 timestamp, UTC recommended, e.g. `2026-12-14T12:34:56Z`. |
| `exclude` | string[] | no (default `[]`) | Exclusion rules; see section 4. |
| Other fields | any | no | Clients must ignore unknown fields and should preserve them when updating the configuration to avoid losing data written by newer versions. |

Example:

```json
{
  "format": "ordoa-briefcase",
  "version": 1,
  "id": "8f0c7e1a-4b2d-4f10-9a51-6d7e8f901234",
  "name": "32G USB drive",
  "createdAt": "2026-12-14T12:34:56Z",
  "exclude": [
    ".DS_Store",
    "Thumbs.db",
    "desktop.ini",
    "*.tmp",
    "node_modules/",
    "/docs/drafts/**"
  ]
}
```

Creators generate `id` as UUID v4 (lowercase, hyphenated). On Windows, local writers may also set the Hidden attribute on `.ordoa-briefcase.json`; other platforms rely on the dot prefix.

## 4. Exclusion rules

Exclusions affect sync only. Excluded files are never moved, deleted, or modified. An excluded path is treated as absent on both sides: it is not uploaded, downloaded, propagated as a deletion, or stored in the baseline.

### 4.1 Matching semantics

- Patterns are UTF-8 strings using `/` as the path separator, relative to the briefcase/workspace root.
- **Matching is case-insensitive** (Unicode case-insensitive comparison) on every platform, so FAT/exFAT/NTFS and case-sensitive Linux filesystems behave identically.
- Negation, escaping, brace expansion, and character classes are not supported. A backslash has no special meaning.
- Wildcards:
  - `*` matches zero or more characters within one path segment and never crosses `/`;
  - `?` matches one character within one path segment and never crosses `/`;
  - `**` as a complete path segment matches zero or more path segments.
- Anchoring:
  - If the pattern starts with `/` or contains `/`, it is anchored to the root and matches the complete relative path (or one of its directory prefixes);
  - Otherwise it is a name pattern that matches any path segment (file name or directory name) at any depth.
- Directory rule: a trailing `/` makes the pattern match directories only, not a regular file with the same name. When any rule matches a directory, that directory and its entire subtree are excluded.
- Blank/whitespace-only patterns are ignored. UI editors may split rules by line and trim leading/trailing whitespace.

### 4.2 Examples

| Pattern | Excludes | Does not exclude |
| --- | --- | --- |
| `*.tmp` | `a.tmp`, `dir/b.TMP`, any directory named `x.tmp` and its subtree | `a.tmp.txt` |
| `node_modules/` | any `node_modules` directory at any depth and its contents | a regular file named `node_modules` |
| `/root.txt` | `root.txt` at the root | `sub/root.txt` |
| `docs/*.md` | `docs/a.md` | `docs/sub/a.md`, `docs/a.txt` |
| `a/**/b` | `a/b`, `a/x/b`, `a/x/y/b` | `other/a/b` |
| `**/*.log` | `.log` files at any depth | `app.log.txt` |
| `cache/**` | `cache/` and everything under it | other directories beside `cache` |

## 5. Sync model

### 5.1 Content identity and baseline

- File content identity is the **SHA-256 of the file bytes**, written as 64 lowercase hexadecimal characters.
- Modification time, permissions, owner, and extended attributes do not determine changes and are not part of sync results. Clients may preserve modification time on a best-effort basis when copying.
- Each client/device keeps a local baseline per binding: `relative path -> SHA-256 after the last successful sync`. The baseline is private client state. It is not stored in the briefcase and need not be shared across devices (Android may store the same structure in app-private storage).
- The baseline is empty on first bind or when rebinding to a new workspace; each successful sync updates it by path. If an exclusion rule is later added, the affected path is removed from the baseline on the next plan, without deleting the actual file.
- Clients should generate a stable device ID (UUID) on first run and derive an 8-character lowercase hexadecimal `shortId` from the first 8 hex digits of the device ID without hyphens, for conflict file names.

### 5.2 Scan and verification preconditions

Before syncing, clients must scan both the workspace and briefcase:

- Apply the exclusions from section 4; skip reserved control names, temporary prefixes, symbolic links, and non-regular files;
- Read every file completely and compute SHA-256;
- Any directory-listing, file-reading, or hashing failure must abort planning with an error. **Never** treat an unreadable file as deleted;
- The workspace and briefcase roots must not be the same folder and must not contain each other on the same storage;
- If a target filesystem is case-insensitive and two paths differ only by case, report an error instead of silently overwriting;
- If the current path set contains both a file path and another path with that file path as a directory prefix (for example a file `foo` on one side and `foo/bar` on the other), report a path conflict for manual resolution.

### 5.3 Three-way decision table

Let:

- `L` = SHA-256 of the relative path in the workspace (`∅` if absent);
- `R` = SHA-256 of the relative path in the briefcase (`∅` if absent);
- `B` = SHA-256 in the local baseline (`∅` if absent).

For every relative path in the union of both file sets and baseline keys:

| Condition | Action | Baseline after success |
| --- | --- | --- |
| `L = R` | No action | `L` (remove key if `∅`) |
| `L = B`, `R = ∅` | Delete local file | Remove key |
| `L = B`, `R ≠ ∅` | Download briefcase file over local | `R` |
| `R = B`, `L = ∅` | Delete briefcase file | Remove key |
| `R = B`, `L ≠ ∅` | Upload local file over briefcase | `L` |
| `L ≠ B`, `R ≠ B`, `L = ∅`, `R ≠ ∅` | Download `R` to local (modification beats deletion) | `R` |
| `L ≠ B`, `R ≠ B`, `R = ∅`, `L ≠ ∅` | Upload `L` to briefcase (modification beats deletion) | `L` |
| `L ≠ B`, `R ≠ B`, `L ≠ ∅`, `R ≠ ∅`, `L ≠ R` | Conflict; see 5.4 | See 5.4 |

When both sides are `∅` and the baseline has a key, it is equivalent to `L = R = ∅` and the key is removed from the baseline.

### 5.4 Conflict handling

A conflict exists when both sides changed relative to the baseline and both currently contain different content at the same path. The default policy is **`keep-both`**, and every compliant client must implement it:

1. The briefcase version `R` stays at the original path;
2. The local version `L` is saved as a conflict copy `C` on both the local side and the briefcase;
3. The briefcase version `R` replaces the original local path;
4. On success the baseline becomes `C -> L` and original path -> `R`.

Conflict copy naming rules:

- Same directory as the original file;
- Insert ` (ordoa-conflict-<shortId>-<UTC timestamp>)` before the extension (the last `.`, not at the start or end of the name); for extensionless files and dot-prefixed hidden files, append it to the end of the name;
- `<shortId>` is the first 8 lowercase hex characters of the device ID without hyphens (safe `[a-z0-9]{1,8}` in implementations);
- `<UTC timestamp>` is UTC time formatted `yyyyMMdd-HHmmss`;
- If that name already exists in either side or the baseline (or conflicts with a directory prefix), append `-2`, `-3`, ... after the timestamp until unique.

Example: for `report.tar.gz` with `shortId=a1b2c3d4` at UTC `20261214-123456`, the conflict copy is `report.tar (ordoa-conflict-a1b2c3d4-20261214-123456).gz`; for extensionless `.env` it is `.env (ordoa-conflict-a1b2c3d4-20261214-123456)`.

Clients may offer additional local policies as options:

- `prefer-local`: local version overwrites the briefcase original, baseline becomes `L`;
- `prefer-briefcase`: briefcase version overwrites the local original, baseline becomes `R`.

When clients have no shared agreement, `keep-both` is the default. Under every policy, delete-vs-modify conflicts follow the "modification wins" rows in 5.3 and do not create conflict copies.

### 5.5 Write safety and failure handling

- Before modifying or deleting anything, revalidate that the current file content hash matches the plan; if it changed, skip that item and report an error instead of overwriting or deleting it.
- Writes must stream to a sibling temporary file named `.ordoa-briefcase.tmp-*`, verify the source SHA-256 computed while copying matches the expected hash, then replace the target. Use atomic rename where the filesystem supports it. Clean up temporary files on failure.
- A failed action must not discard other successful actions: update the new baseline for every successful action immediately and keep the old baseline for failed actions so they retry next time. Successful actions before cancellation are also kept.
- For `keep-both`, order operations so partial failures do not lose either original: create the local conflict copy, write the briefcase conflict copy, and only then replace the original local path with the briefcase version. Best-effort cleanup of created conflict copies on failure.
- Do not silently swallow deletion or overwrite failures; report the path and reason in the result.

## 6. Typical workflows

- **USB drive**: Create a briefcase at a USB root or subfolder; bind a workspace on computer A and sync. Plug the drive into computer B, bind B's workspace, and open the same briefcase; B receives the USB contents. Later changes on either side propagate on the next sync according to the decision table; if both sides changed, a conflict copy is created.
- **NAS**: Create/open a briefcase in a NAS share (or a folder in an Ordoa remote connection); devices bind their own local workspaces and merge via the decision table and conflict rules. v1 has no distributed lock; **do not sync the same briefcase from two devices at the same time**.
- **Simple sync between drives**: make an ordinary folder on one drive the briefcase and bind a folder on the other drive as the workspace.
- **Exclusions travel with the drive**: exclusion rules live in the briefcase's `.ordoa-briefcase.json`; another device or Ordoa version reads the same rules, and editing them in the UI writes back to that hidden file.

## 7. Local state (reference implementation, not an interoperability requirement)

Ordoa desktop stores its device ID and bindings in `briefcases.json` under the config directory:

- Linux: `~/.config/ordoa/briefcases.json`
- macOS: `~/Library/Application Support/Ordoa/briefcases.json`
- Windows: `%APPDATA%\Ordoa\briefcases.json`

It contains a version, `deviceId`, `deviceName`, and a binding list. Each binding holds `briefcaseId`, display name, briefcase and workspace endpoints (local path or Ordoa connection ID + path), last sync time, conflict policy, and the baseline `files: { relative path: sha256 }`. Other implementations (including Android) may choose any local persistence format as long as they keep the baseline semantics and behavior from section 5.

## 8. Android interoperability checklist

A future Ordoa Android implementation interoperates with desktop at minimum by:

1. Reading/writing `.ordoa-briefcase.json`, validating `format`/`version`/`id`, and preserving unknown fields and `exclude`;
2. Implementing section 4 exclusion matching (case-insensitive, `*`, `?`, `**`, trailing `/`, leading `/`) and always ignoring reserved names;
3. Syncing regular files recursively only, skipping empty directories, symlinks, and special files;
4. Using lowercase hex SHA-256 as content identity and storing its own local baseline and device ID;
5. Planning and applying per the section 5.3 decision table, defaulting conflicts to the section 5.4 `keep-both` naming;
6. Revalidating hashes before writes, writing temporary files before replacement, reporting delete/overwrite failures per item, and updating the baseline only for successful items;
7. Preventing concurrent syncs of the same briefcase inside the app; do not assume v1 has a cross-device lock.

Implementations meeting the above can exchange files and merge changes correctly through the same USB or NAS briefcase even with a completely different local state format.
