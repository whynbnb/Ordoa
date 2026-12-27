<p align="center"><b>English</b> · <a href="../zh-CN/building.md">简体中文</a></p>

# Building and installation

## Building

### Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/) (C# 14)
- Linux: native Wayland (Avalonia 12.2.2 experimental backend, preferred when available) or X11/XWayland; fontconfig; optional `libsecret`/`secret-tool` for the system keyring
- No system-native file manager components are required to build
- Optional for Quick Look: `ffmpeg`/`ffprobe` for video/audio information and thumbnails (configurable in Settings or via `ORDOA_FFMPEG`/`FFMPEG_PATH`); `pdftoppm` (poppler-utils) for PDF first-page rendering

### Commands

```bash
git clone <your-repository-url> ordoa
cd ordoa

dotnet restore
dotnet build Ordoa.slnx
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj

dotnet run --project src/Ordoa.App/Ordoa.App.csproj
```

Open a specific folder or URL:

```bash
dotnet run --project src/Ordoa.App/Ordoa.App.csproj -- /home/user/Downloads
dotnet run --project src/Ordoa.App/Ordoa.App.csproj -- sftp://user@example.com/
```

Linux integration arguments:

```bash
ordoa --new-window /path/to/folder   # Force a new window
ordoa --new-tab /path/to/folder      # Force a new tab in the current window
ordoa --register-file-manager        # Register the desktop entry, D-Bus service, and default file manager
ordoa --no-single-instance           # Do not use single-instance mode for this launch
ordoa --undo                         # Ask the running instance to undo the last step
ordoa --redo                         # Ask the running instance to redo the last step
```

### Publish scripts

On Unix-like systems, use `scripts/publish.sh`:

```bash
# Framework-dependent: multiple files; requires the .NET 10 Desktop Runtime on the target
./scripts/publish.sh framework

# Framework-dependent single file: requires the .NET 10 Desktop Runtime on the target
./scripts/publish.sh single --rid linux-arm64

# NativeAOT: self-contained, no .NET runtime required
./scripts/publish.sh aot

# NativeAOT static single file: SkiaSharp / HarfBuzz / ANGLE statically linked
./scripts/publish.sh aot-static
```

Windows provides both batch and PowerShell entry points (Windows PowerShell 5.1 or PowerShell 7; `publish.bat` picks an available one automatically):

```bat
scripts\publish.bat framework
scripts\publish.bat single -Rid win-x64
scripts\publish.bat aot
scripts\publish.bat aot-static
```

You can also run PowerShell directly:

```powershell
.\scripts\publish.ps1 aot -Rid win-x64 -Configuration Release
```

Four modes:

| Mode | Runtime | Output |
| --- | --- | --- |
| `framework` | Requires .NET 10 Desktop Runtime | Multiple files; detects the current RID by default, and `--portable` produces a portable build |
| `single` | Requires .NET 10 Desktop Runtime | Single file; native libraries self-extract on first launch |
| `aot` | No .NET runtime required | NativeAOT executable; SkiaSharp/HarfBuzz native libraries are still shipped alongside it |
| `aot-static` | No .NET runtime required | Single file; SkiaSharp/HarfBuzz/ANGLE are statically linked via `StaticLink.Avalonia`, but system fontconfig/freetype/zlib and other libraries are still required |

Output defaults to `artifacts/publish/<mode>/<RID|portable>` under the repository root. The directory is ignored by `.gitignore`, with only `artifacts/README.md` kept for documentation. Omitting `RID` detects the current platform; in `framework` mode, `--portable` produces a RID-independent build (larger, with native assets for multiple platforms). Common options:

```bash
./scripts/publish.sh framework --rid linux-x64 --configuration Release
./scripts/publish.sh framework --portable
./scripts/publish.sh single --output /tmp/ordoa-single --no-clean
./scripts/publish.sh aot --no-restore
./scripts/publish.sh aot-static --rid linux-x64
```

NativeAOT requires a local C/C++ toolchain: clang or gcc on Linux, and Visual Studio C++ Build Tools plus the Windows SDK on Windows.

`aot-static` additionally requires:

- `lld` (Linux)
- The system development libraries expected by `StaticLink.Avalonia`: fontconfig, freetype, zlib, libx11, libxext, libxcb, wayland, libffi, and others
- A large static-library package on first restore (about 115 MB download, about 533 MB extracted)

`aot-static` produces a single file; `aot` is not single-file, and `libSkiaSharp.so` / `libHarfBuzzSharp.so` (or the corresponding DLLs on Windows) must sit next to the executable.

`aot-static` uses the third-party MIT package [StaticLink.Avalonia](https://github.com/greepar/StaticLink.Avalonia) 3.119.4.1 (SkiaSharp 3.119.4 / HarfBuzzSharp 8.3.1.3) and, on macOS, StaticLink.Avalonia.Native 12.2.2.1 matching Avalonia 12.2.2. It is not a fully static executable and still depends on system libraries such as glibc, fontconfig, and freetype at runtime.

On macOS, `aot-static` also requires `StaticLink.Avalonia.Native` (the scripts/projects reference it conditionally for macOS RIDs) and macOS 13 or later.

### GitHub Actions releases

Pushing a `v*` tag triggers `.github/workflows/release.yml`:

```bash
git tag v0.5
git push origin v0.5
```

The release produces:

- Windows x64 framework-dependent zip
- Windows x64 AOT zip
- Windows x64 AOT static single-file zip
- macOS arm64 framework-dependent zip
- macOS arm64 AOT DMG
- Linux x64 framework-dependent tar.gz
- Linux x64 AOT deb
- Linux x64 AOT AppImage
- Linux x64 AOT static single-file tar.gz

The macOS DMG is **not code-signed and not notarized**: the project does not own an Apple Developer ID certificate, so CI cannot submit it to Apple's notary service. Gatekeeper may block the first launch. After verifying the download, right-click the app in Finder and choose **Open**, or remove the quarantine attribute with `xattr -dr com.apple.quarantine /Applications/Ordoa.app`.

AOT publishing still emits non-fatal warnings: `SMBLibrary` `IL2104`, a dynamic-code warning for the Windows-only `TrashService` on non-Windows targets, and platform linker/module-cache notes on macOS. Avalonia compiled bindings are enabled (all Window/UserControl and DataTemplate declarations specify `x:DataType`), and the localization `{loc:Tr}` extension uses compiled binding paths as well. `TrimmerRootAssembly` keeps the application assemblies, and release output removes `*.pdb` automatically.

Use the appropriate RID for macOS and Windows (`osx-arm64`, `osx-x64`, `win-x64`).
## Installation (Linux)

```bash
chmod +x scripts/install.sh scripts/uninstall.sh
./scripts/install.sh
```

By default this installs into `~/.local`: the program, the `ordoa` command, a desktop menu entry, and multi-size icons. Alternatives:

```bash
PREFIX=/usr/local sudo -E ./scripts/install.sh
./scripts/install.sh --self-contained
./scripts/uninstall.sh [--purge]
```

### Arch Linux / Arch Linux ARM

```bash
chmod +x scripts/install-arch.sh scripts/uninstall-arch.sh
./scripts/install-arch.sh
./scripts/uninstall-arch.sh [--purge] [--yes]
```

`install-arch.sh` publishes with NativeAOT, builds a `.pkg.tar.zst`, and installs it with `pacman -U`. It requires `pacman`, `makepkg`, `fakeroot`, `sudo`, and the .NET 10 SDK; if `clang` is missing it tries to install it with pacman.

Supported options:

```bash
./scripts/install-arch.sh --yes          # Do not ask for confirmation
./scripts/install-arch.sh --build-only   # Only build the pacman package
./scripts/install-arch.sh --rid linux-arm64
```
