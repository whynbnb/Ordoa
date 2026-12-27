<p align="center"><a href="../en/building.md">English</a> · <b>简体中文</b></p>

# 构建与安装

## 构建

### 依赖

- [.NET 10 SDK](https://dotnet.microsoft.com/)（C# 14）
- Linux：原生 Wayland（Avalonia 12.2.2 实验性后端，可用时优先启用）或 X11/XWayland；fontconfig；可选 `libsecret` / `secret-tool` 用于系统密钥环
- 构建不依赖系统原生文件管理器组件
- 快速预览可选：视频/音频信息与缩略图需要 `ffmpeg` / `ffprobe`（可通过设置或 `ORDOA_FFMPEG` / `FFMPEG_PATH` 指定）；PDF 首页需要 `pdftoppm`（poppler-utils）

### 命令

```bash
git clone <你的仓库地址> ordoa
cd ordoa

dotnet restore
dotnet build Ordoa.slnx
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj

dotnet run --project src/Ordoa.App/Ordoa.App.csproj
```

打开指定目录或 URL：

```bash
dotnet run --project src/Ordoa.App/Ordoa.App.csproj -- /home/user/Downloads
dotnet run --project src/Ordoa.App/Ordoa.App.csproj -- sftp://user@example.com/
```

Linux 集成相关参数：

```bash
ordoa --new-window /path/to/folder   # 强制新窗口
ordoa --new-tab /path/to/folder      # 强制当前窗口新标签
ordoa --register-file-manager        # 注册桌面项、D-Bus 服务和默认文件管理器
ordoa --no-single-instance           # 本次启动不使用单实例
ordoa --undo                         # 让运行中的实例撤销上一步
ordoa --redo                         # 让运行中的实例重做上一步
```

### 发布脚本

类 Unix 使用 `scripts/publish.sh`：

```bash
# 托管发布：多文件，目标机需要 .NET 10 Desktop Runtime
./scripts/publish.sh framework

# 托管单文件：目标机需要 .NET 10 Desktop Runtime
./scripts/publish.sh single --rid linux-arm64

# NativeAOT：自包含，不需要 .NET 运行时
./scripts/publish.sh aot

# NativeAOT 静态单文件：SkiaSharp / HarfBuzz / ANGLE 静态链接
./scripts/publish.sh aot-static
```

Windows 提供批处理和 PowerShell 两套入口（需要 Windows PowerShell 5.1 或 PowerShell 7；`publish.bat` 会自动选择可用的那个）：

```bat
scripts\publish.bat framework
scripts\publish.bat single -Rid win-x64
scripts\publish.bat aot
scripts\publish.bat aot-static
```

也可以直接运行 PowerShell：

```powershell
.\scripts\publish.ps1 aot -Rid win-x64 -Configuration Release
```

四种模式：

| 模式 | 运行时 | 输出 |
| --- | --- | --- |
| `framework` | 依赖 .NET 10 Desktop Runtime | 多文件；默认自动检测当前 RID，加 `--portable` 可输出可移植版本 |
| `single` | 依赖 .NET 10 Desktop Runtime | 单文件；原生库首次启动时自解压 |
| `aot` | 不依赖 .NET | NativeAOT 原生程序，仍需携带 SkiaSharp / HarfBuzz 原生库 |
| `aot-static` | 不依赖 .NET | 单文件；通过 `StaticLink.Avalonia` 静态链接 SkiaSharp / HarfBuzz / ANGLE，仍依赖系统 fontconfig / freetype / zlib 等库 |

默认输出到项目根目录下的 `artifacts/publish/<模式>/<RID|portable>`。该目录已在 `.gitignore` 中忽略，只保留 `artifacts/README.md` 作为说明。省略 `RID` 时会自动检测当前平台；framework 模式可用 `--portable` 生成不绑定 RID 的版本（会包含多个平台的原生资源，目录更大）。常用选项：

```bash
./scripts/publish.sh framework --rid linux-x64 --configuration Release
./scripts/publish.sh framework --portable
./scripts/publish.sh single --output /tmp/ordoa-single --no-clean
./scripts/publish.sh aot --no-restore
./scripts/publish.sh aot-static --rid linux-x64
```

NativeAOT 需要本机 C/C++ 工具链：Linux 上为 clang 或 gcc，Windows 上为 Visual Studio C++ 生成工具与 Windows SDK。

`aot-static` 还需要：

- `lld`（Linux）
- `StaticLink.Avalonia` 对应的系统开发库：fontconfig、freetype、zlib、libx11、libxext、libxcb、wayland、libffi 等
- 首次还原会下载较大的静态库包（约 115 MB，解压约 533 MB）

`aot-static` 输出为单文件；`aot` 输出不是单文件，`libSkiaSharp.so` / `libHarfBuzzSharp.so`（Windows 为对应 DLL）需要与可执行文件放在同一目录。

`aot-static` 使用的是第三方 MIT 包 [StaticLink.Avalonia](https://github.com/greepar/StaticLink.Avalonia) 3.119.4.1（SkiaSharp 3.119.4 / HarfBuzzSharp 8.3.1.3），macOS 额外使用与 Avalonia 12.2.2 匹配的 StaticLink.Avalonia.Native 12.2.2.1。它不是完全静态可执行文件，运行时仍依赖 glibc、fontconfig、freetype 等系统库。

macOS 使用 `aot-static` 时还需要 `StaticLink.Avalonia.Native`（脚本/项目已按 macOS RID 条件引用），并要求 macOS 13 或更高。

### GitHub Actions 自动发布

推送 `v*` 标签会自动触发 `.github/workflows/release.yml`：

```bash
git tag v0.5
git push origin v0.5
```

发布会生成：

- Windows x64 框架依赖 zip
- Windows x64 AOT zip
- Windows x64 AOT 静态单文件 zip
- macOS arm64 框架依赖 zip
- macOS arm64 AOT DMG
- Linux x64 框架依赖 tar.gz
- Linux x64 AOT deb
- Linux x64 AOT AppImage
- Linux x64 AOT 静态单文件 tar.gz

macOS DMG **未做代码签名，也未做公证**：项目没有 Apple Developer ID 证书，CI 无法提交 Apple 公证服务，因此 Gatekeeper 可能阻止首次启动。确认下载来源后，可在 Finder 中右键应用选择“打开”，或执行 `xattr -dr com.apple.quarantine /Applications/Ordoa.app` 移除隔离属性。

AOT 发布仍会出现非致命提示：`SMBLibrary` 的 `IL2104`、非 Windows 目标上仅 Windows 使用的 `TrashService` 动态代码提示，以及 macOS 上的平台链接器/模块缓存提示。Avalonia 已启用编译绑定（所有 Window/UserControl 与 DataTemplate 都声明了 `x:DataType`），本地化 `{loc:Tr}` 扩展也使用编译绑定路径；同时通过 `TrimmerRootAssembly` 保留应用程序集，release 输出会自动移除 `*.pdb`。

macOS 与 Windows 使用对应的 RID（`osx-arm64`、`osx-x64`、`win-x64`）即可构建。
## 安装（Linux）

```bash
chmod +x scripts/install.sh scripts/uninstall.sh
./scripts/install.sh
```

默认安装到 `~/.local`：程序、`ordoa` 命令、桌面菜单项与多尺寸图标。也可：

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

`install-arch.sh` 会用 NativeAOT 发布，生成 `.pkg.tar.zst`，再通过 `pacman -U` 安装到系统。需要 `pacman`、`makepkg`、`fakeroot`、`sudo` 和 .NET 10 SDK；缺少 `clang` 时会尝试用 pacman 安装。

支持：

```bash
./scripts/install-arch.sh --yes          # 不询问确认
./scripts/install-arch.sh --build-only   # 只生成 pacman 包
./scripts/install-arch.sh --rid linux-arm64
```
