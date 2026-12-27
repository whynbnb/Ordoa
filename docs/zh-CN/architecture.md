<p align="center"><a href="../en/architecture.md">English</a> · <b>简体中文</b></p>

# 架构说明

本文说明 Ordoa 的代码组织方式以及新功能应该放在哪里。功能与使用方法见 [features.md](features.md) 和 [usage.md](usage.md)。

## 总览

```text
Ordoa.App
  Views / ViewModels        主窗口、文件面板、对话框、侧栏与预览
  App 服务                  预览、缩略图、主题、剪贴板、撤销、对话框、
                            单实例、平台集成与 FileManager1
        │  IFileSystem、FileOperationService、SearchService、预览与对话框 API
        ▼
Ordoa.Core
  Abstractions / Models     IFileSystem、FileEntry、能力标志、连接配置
  FileSystems               本地、回收站、压缩包、FTP/FTPS、SFTP、SMB、WebDAV、S3
  Services                  操作队列、搜索/索引、压缩、回收站、标签、Git、
                            分析工具、连接、设置、会话、本地化
        │
        ▼
操作系统 API / .NET 库 / 可选外部工具
```

界面层浏览和修改文件都经过 `IFileSystem`，不直接调用 `System.IO` 或远程 SDK。因此本地文件、回收站、压缩包和远程连接共享同一套列表、排序、选择、拖放、复制、搜索、预览与属性逻辑。

## 项目与组合

| 项目 | 职责 |
| --- | --- |
| `src/Ordoa.Core` | 与 UI 无关的模型、文件系统、服务、工具类与本地化映射 |
| `src/Ordoa.App` | Avalonia 视图、视图模型、样式、资源与应用级服务 |
| `tests/Ordoa.Core.Tests` | xUnit 测试、Core 行为与进程内协议服务器测试 |

`AppServices` 是应用组合根：创建设置、文件系统管理器、操作队列、搜索与索引、预览、主题、对话框、剪贴板、撤销和平台集成。`MainViewModel` 协调窗口、标签页、侧栏、命令面板、Toast 与会话恢复。`TabViewModel` 持有最多两个 `PaneViewModel`；`PaneViewModel`（含 `Layout` 部分类）负责文件列表状态和视图模式。对话框视图模型位于 `ViewModels/Dialogs`，对应视图位于 `Views`。

## 文件系统抽象

`IFileSystem` 暴露路径辅助方法（`NormalizePath`、`Combine`、`GetParent`、`GetName`、`IsRoot`、`GetDisplayPath`）、元数据与 I/O（`ListAsync`、`GetEntryAsync`、`ExistsAsync`、`OpenReadAsync`、`OpenWriteAsync`、`CreateDirectoryAsync`、`DeleteAsync`、`MoveAsync`、`CopyFileAsync`、`SetModifiedAsync`、`SetUnixModeAsync`、`GetSpaceAsync`）以及 `FileSystemCapabilities`。

| 提供者 | 实现 | 说明 |
| --- | --- | --- |
| `LocalFileSystem` | .NET 本地 I/O | OS 路径、隐藏文件、符号链接、Unix 权限、扩展属性 |
| `TrashFileSystem` | `TrashService` | 只读外观，用于列出/读取回收站；恢复和删除走 `TrashService` |
| `ArchiveFileSystem` | ZIP/tar/7z/rar 索引 | 虚拟目录树；按需解压条目到缓存 |
| `FtpFileSystem` | FluentFTP | FTP 与显式 FTPS |
| `SftpFileSystem` | SSH.NET | 密码、密钥与 SSH Agent 认证；ProxyJump |
| `SmbFileSystem` | SMBLibrary | SMB 2/3，445 端口 |
| `WebDavFileSystem` | `HttpClient` | PROPFIND/GET/PUT/MKCOL/DELETE/MOVE/COPY |
| `S3FileSystem` | 内置 SigV4 客户端 | 路径风格或虚拟主机请求，列出/读取/上传/复制/移动/删除 |

能力由各提供者用标志声明（`Read`、`Write`、`Delete`、`Rename`、`Symlinks`、`UnixPermissions`、`Trash`、`SpaceInfo`、`ServerSideCopy`、`SetModifiedTime` 等）。界面根据能力启用命令，而不是按协议名硬编码。需要扩展时优先增加能力标志与默认实现，避免在视图中判断类型。

路径契约：本地提供者使用 OS 路径（`/...`、`C:\...`）；远程和压缩包提供者使用 POSIX 路径，并复用 `FileSystemBase` 中的辅助方法（`PosixPath`）。SMB 在内部转换分隔符，WebDAV 把路径映射为 URL，`GetDisplayPath` 会去除显示路径中的凭据。

`FileSystemManager` 按已保存的 profile ID 缓存一个延迟会话（`ConcurrentDictionary<string, Lazy<Task<IFileSystem>>>`）。连接失败会从缓存移除；`ReconnectAsync` 会复用其他面板新建的会话并释放旧会话。`CredentialStore` 在 Linux 优先使用 `secret-tool`，macOS 使用钥匙串（`security`），Windows 使用凭据管理器，不可用时回退到 0600 JSON 文件。

## 操作引擎

`FileOperationService` 是基于 `System.Threading.Channels` 的后台队列，最多四个工作线程，使用 `ConcurrencyGate` 控制可配置的并发数，并共享 `BandwidthLimiter` 限速。

- 复制/移动前先扫描源以统计总量，随后以 128 KiB 缓冲流式传输（始终流式，确保暂停可在文件中间生效）。
- 同一文件系统上的移动会先尝试直接移动；跨文件系统则通过复制后删除完成。跨文件系统复制在扫描前会按配置的忽略规则跳过匹配路径（macOS 默认忽略 `.DS_Store` 和 `._*`）。本地复制会尽量保留扩展属性、修改时间和 Unix 权限，并优先重建符号链接。
- 冲突通过 `IConflictResolver` 返回替换、跳过、保留两者（重命名）或取消，并可应用到整批。App 中的 `DialogConflictResolver` 提供界面。
- 进度经节流后通过注入的调度器回传 UI；完成后写入操作历史并触发 `Finished`，供视图模型刷新与提示。
- 暂停/继续/取消按操作生效。失败文件保存在 `FailedTransfers` 中，重试只重新入队失败项，而非整批重来。
- 复制完成后根据 `CopyVerificationMode` 校验（大小、SHA-256 或关闭）；校验失败的文件会标记为失败。
- `TransferJournal` 在入队前把未完成的复制/移动请求写入 `pending-transfers.json`，完成后移除。重启时 `ResumePendingTransfersAsync` 重新入队；受影响文件会从头重新复制，而不是按字节偏移续传。
- 撤销/重做位于 `Ordoa.App.Services.UndoService`，是重命名、移动、回收站、新建和复制操作的会话级历史，回退前会检查目标状态，且有意与传输队列分离。

## 搜索与索引

`SearchQuery` 解析名称/glob 词项、排除词（`-词`）和字段过滤器（`ext:`、`type:`、`size:`、`modified:`、`content:`、`tag:`、`color:`）。`SearchService` 在任意 `IFileSystem` 上广度优先遍历，支持深度/结果数限制与进度上报；`content:` 最多扫描 8 MB 并跳过二进制文件。实时过滤复用同一查询解析器，但不递归扫描。

`SearchIndexService` 可选且默认关闭。索引保存在 `~/.cache/ordoa/search-index`，按文件名前缀分成 64 个桶，配合 Bloom 过滤器、元数据和仅追加的 delta 日志。文件监听会增量写入 delta；完整重建先写到临时目录再整体替换。配置支持白名单目录，或黑名单目录加排除规则。内容、标签、颜色、远程、索引不可用或过期查询会回退到扫描式搜索。

## 压缩包、回收站、预览与工具

- **压缩包**：`ArchiveService` 处理 ZIP、tar、tar.gz、tar.zst、tar.xz、7z 和 rar；`ArchiveFileSystem` 一次建立索引并按需解压到缓存。解压会校验目标路径以拒绝 zip-slip 和压缩包内链接。`ArchiveEditService` 可原地修改 ZIP、tar、tar.gz 和 7z（缺少 7z 时 ZIP 使用内置实现）。可选外部工具：`7z` 用于 7z/rar，`zstd`/`xz` 用于压缩 tar。
- **回收站**：`TrashService` 按平台拆分为 partial 文件。Linux 实现 freedesktop.org Trash 规范（home trash 与 `.Trash/$uid` / `.Trash-$uid`）。macOS 使用 `/usr/bin/trash` 移入回收站，没有完全磁盘访问权限时回退到 Finder 自动化，并保留用于恢复的旁路元数据。Windows 使用 Shell 回收站、`SHFileOperation` 回退，以及直接解析/合并 `$Recycle.Bin/$I` 与 `$R`。
- **预览**：`PreviewService` 按大小上限读取文本（最多 512 KB）、图片、媒体信息/缩略图、压缩包、文件夹、Markdown、代码、CSV、PDF、Office 缩略图和二进制信息。可选工具为 `ffmpeg`/`ffprobe` 与 `pdftoppm`/`pdfinfo`；不引入 WebView 或浏览器内核。代码和纯文本由自绘的 `CodeView`/`CodeTextView` 渲染：只绘制可视区域，支持横向滚动或自动换行、对齐行号、拖选/反向选择、复制和点击空白清除选区。超过 64 KB 的代码跳过高亮；`PreviewFormatter` 为 64 KB 以内的 JSON/JSONC/XML/XAML/AXAML/SVG 提供只读格式化。Markdown 预览限制 128 KB、500 个块和 200 行 × 64 列的表格；CSV 与 Markdown 表格通过按可视单元惰性绘制的视图显示。
- **分析与 Git**：`DiskUsageScanner` + `TreemapLayout`、`DuplicateScanner`（大小 → 首尾指纹 → SHA-256）、`FileCompareService`、`FolderCompareService`、`ImageConversionService` 以及只读的 `GitService`（`git status` / `git ls-files`）。
- **公文包**：`BriefcaseService` 按 [公文包规范](briefcase-spec.md) 在任意两个 `IFileSystem` 之间做三方同步：扫描时应用 `BriefcaseExclusions`（大小写不敏感的 `*`/`?`/`**`、目录 `/` 与根锚定 `/` 规则），用 SHA-256 内容哈希比较工作文件夹、公文包和本地基线，生成包含上传、下载、删除与冲突的计划，写入前复验哈希并先写临时文件再替换。`BriefcaseConfig` 对应公文包根目录的隐藏文件 `.ordoa-briefcase.json`（含排除规则、UUID、版本并保留未知字段），`BriefcaseStore` 在 `AppPaths.BriefcaseFile`（`briefcases.json`）保存本机设备 ID、绑定端点和基线；`BriefcaseDialogViewModel` / `BriefcaseWindow` 提供绑定、排除规则编辑、冲突策略和同步预览，支持本地文件夹以及当前面板的远程连接（NAS）。配置读写通过 `CoreJsonContext` 源生成元数据兼容 NativeAOT。
- **元数据与文件**：`TagService` 把标签/颜色保存在 `tags.json`；`BookmarkService`、`RecentService`、`SessionService` 和 `WorkspaceService` 通过 `JsonFile` 与源生成的 `CoreJsonContext` 持久化状态（兼容 AOT）。

## 内存与资源边界

- 预览加载通过信号量串行化。本地图片直接经 Skia 解码，不先整文件读入托管字节数组；本地图片字节回退上限为 64 MB，并钳制解码尺寸。快速预览打开时会暂停并清空常驻预览面板内容，关闭后自动刷新。
- `ThumbnailService` 使用 160 项、4,000,000 像素的 LRU 缓存，并发上限 3，采用引用计数管理位图，并钳制解码尺寸（宽最多 256 px、高最多 2 倍宽）。面板每个目录最多请求 240（本地）或 64（远程）个缩略图，并在导航、标签失活和释放时归还。
- `CodeTextView` 与 `PreviewTableView` 使用上限 512 项的 `FormattedText` 缓存，只绘制可见行/单元格。面板历史记录最多保留 100 条，Miller 视图最多缓存 24 个目录。
- Git 状态按当前显示路径过滤，同时保留仓库级计数（`CoversFile` 区分过滤结果）。撤销快照使用后清除操作结果，失败列表上限 500 条；搜索索引、压缩包、已关闭标签和对话框结果集合会在停止、关闭或释放时清空状态。

## 界面模式与线程

- **右键菜单**：`PaneView` 根据设置构建文件右键菜单。`ContextMenuAdvancedCatalog` 提供高级操作的稳定 id 与规范化逻辑；高级操作默认放入「高级选项」子菜单，可逐项设为隐藏、保留或放到第一级。可选快捷操作行会去重列表项，同时为本地文件保留明确的永久删除入口。
- **侧栏**：`SidebarSectionCatalog` 定义分组 id、默认顺序和默认固定位置。`MainViewModel` 把分组分配到顶部固定、滚动区域和底部固定集合。书签行紧凑样式通过 `bookmark` 样式类限定作用范围。macOS 下 `VolumeInfo` 通过 `mount`、`hdiutil` 和 `diskutil` 将卷分类为系统盘、本地固定卷、可移动/U 盘、挂载的磁盘映像、光盘或网络卷；磁盘映像用 `hdiutil detach` 推出，可移动/光盘用 `diskutil eject` 弹出，本地卷用 `diskutil unmount` 卸载，网络卷断开连接。
- **拖放**：`FileDragContext` 承载进程内载荷；`FileDropHelper` 回退到外部文件列表或文本路径。纯 Core 逻辑 `TransferModifiers` 根据修饰键和是否同一文件系统决定复制或移动。拖到当前文件夹或自身会在入队前识别为无操作。拖放遮罩显示复制/移动/回收站提示与稳定的目标高亮。
- **线程**：Avalonia 视觉对象（包括几何图形与位图绑定）必须在 UI 线程创建和访问；`PaneViewModel.LoadAsync` 会切回 UI 线程。文件系统提供者内部可使用线程池，由调用方决定后续上下文。`FileSystemWatcher` 事件经防抖后通过 Dispatcher 刷新。后台操作使用 `CancellationToken`。
- **设置与状态**：`SettingsService` 读写 `AppPaths` 下的 JSON，并暴露 `Changed` 事件。平台集成、搜索索引配置和操作限制会订阅设置变化。默认启用编译绑定，本地化标记扩展也通过编译绑定路径工作。
- **图标与布局**：`Styles/Icons.axaml` 是固定 256×256 网格上 Phosphor Bold 几何路径的唯一来源；`FileIconCatalog` 把文件类型映射到统一的文档页图标族，窗口控制按钮使用 36×36 Breeze 网格。列表表头的拖动/缩放手柄改为覆盖层，使标签与单元格内容对齐；对话框统一使用 32×32 图标底和一致的边距。

## 本地化

以中文源串作为查找 key：C# 使用 `L10n.T("设置")`，XAML 使用 `{loc:Tr 设置}`。翻译映射作为嵌入 JSON 资源放在 `Ordoa.Core/Localization`（`en`、`ja`、`ko`、`de`、`fr`、`es`；中文是源语言）。缺失 key 时先回退英文，再回退中文源串。

`TrExtension` 把每个界面字符串绑定到 `TrProxy.Values` 的槽位；`L10n.LanguageChanged` 时统一刷新，因此无需重建窗口即可更新全部 XAML 文案。C# 侧在构建菜单和提示时调用 `L10n.T`；`MainViewModel` 监听语言变化并重建侧栏、命令面板和状态文本。`AppSettings.Language`（`System` 或指定语言）在创建主窗口前应用。

## 扩展代码

### 新增远程协议

1. 在 `Models/ConnectionProfile.cs` 增加枚举值、默认端口、显示标签以及 URL/scheme 解析。
2. 实现 `IFileSystem`（推荐继承 `FileSystemBase`），至少提供列表、流式读写、创建目录、删除和移动，并准确声明能力。
3. 在 `FileSystemManager.ConnectAsync`/`OpenAsync` 中加入工厂分支及对应的凭据或会话处理。
4. 在连接对话框的模型/视图中加入协议选项和必要字段。
5. 使用进程内模拟服务器为路径、编码、递归删除和错误映射编写测试（参考 `WebDavTests` 与 `S3FileSystemTests`）。

### 新增右键菜单操作

如果属于高级操作，在 `ContextMenuAdvancedCatalog` 中加入 id 与标签，同时增加对应的 `ContextMenuShow*` 设置和默认值（`ContextMenuTopLevelAdvancedItems` 保存被提升到第一级的 id），更新设置视图模型与界面，并在 `PaneView` 中该操作可用的位置添加菜单项。快捷键与命令面板不应依赖右键菜单的位置设置。

## 测试

`Ordoa.Core.Tests` 使用 xUnit，覆盖路径/排序/格式化、本地文件系统与操作状态/校验、回收站往返、压缩与解压、校验和、批量重命名、比较/文件夹同步、公文包（配置往返、排除规则、三方同步、冲突副本、多设备、安全失败与绑定存储）、图片转换、标签、Git、搜索/索引、设置 JSON、本地化、侧栏/右键菜单目录，以及使用进程内服务器的 WebDAV 与 S3 端到端协议测试。

- 回收站测试把 `XDG_DATA_HOME` 指向临时目录，并为测试集合禁用并行执行。
- WebDAV 测试使用最小 `HttpListener` 服务器；S3 测试使用模拟 S3 兼容 `HttpListener` 服务器验证 SigV4 请求。
- 分析工具、预览格式、S3、搜索索引、传输日志与平台辅助逻辑都有对应测试。

```bash
dotnet build Ordoa.slnx -c Release
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj -c Release
```
