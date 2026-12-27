<p align="center"><a href="../en/usage.md">English</a> · <b>简体中文</b></p>

# 使用与配置

## 快捷键

| 快捷键 | 操作 |
| --- | --- |
| `Ctrl+T` / `Ctrl+W` | 新建标签页 / 关闭标签页（最后一个关闭窗口） |
| `Ctrl+Shift+T` | 恢复最近关闭的标签页 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 下一个 / 上一个标签页 |
| `Alt+1…9` | 切换到第 1–9 个标签页 |
| `Ctrl+\` | 切换分屏 |
| `Ctrl+L` | 编辑地址 |
| `Ctrl+F` | 聚焦搜索；`Enter` 进行递归搜索 |
| `Ctrl+H` | 显示/隐藏隐藏文件 |
| `Ctrl+D` | 添加书签 |
| `Ctrl+1` / `Ctrl+2` | 列表 / 网格视图 |
| `Ctrl+Shift+P` | 命令面板 |
| `Ctrl+,` | 设置 |
| `Space` | 快速预览选中的文件 / 关闭预览 |
| `F3` | 显示 / 隐藏常驻预览面板 |
| `Enter` / `Esc` | 预览中打开文件 / 关闭预览 |
| `Enter` / `Backspace` | 打开 / 上一级 |
| `Alt+←` / `Alt+→` / `Alt+↑` | 后退 / 前进 / 上一级 |
| `Alt+Home` | 主目录 |
| `Alt+Enter` | 属性 |
| `F1` | 关于与全部快捷键 |
| `F2` | 重命名 |
| `Ctrl+Shift+R` | 批量重命名 |
| `Ctrl+Shift+O` | 打开方式 |
| `Ctrl+N` | 新建窗口 |
| `F5` | 刷新 |
| `F9` | 显示/隐藏侧栏 |
| `F11` | 全屏 |
| `Delete` / `Shift+Delete` | 移到回收站 / 永久删除 |
| `Ctrl+C` / `Ctrl+X` / `Ctrl+V` / `Ctrl+A` | 复制 / 剪切 / 粘贴 / 全选 |
| `Ctrl+Z` / `Ctrl+Shift+Z` | 撤销 / 重做（macOS 使用 `Cmd`） |
| `Ctrl+Shift+N` | 新建文件夹 |

鼠标：双击打开；鼠标侧键（后退/前进）切换浏览历史；`Ctrl+单击` / `Shift+单击` 加选与连选；拖动多选项目可整体移动或复制；拖到侧栏「回收站」即移到回收站；`Ctrl`/`Shift` 可强制复制/移动。中键点击文件在标签页中打开其所在目录；中键点击标签关闭标签；右键打开完整上下文菜单。

预览控制：在快速预览（`Space`）或常驻预览面板（`F3`）中，点击头部按钮可切换自动换行、行号（默认开启）以及支持类型下的只读自动格式化。文本/代码预览中可拖动或 `Shift+单击` 选择，`Ctrl/Cmd+A` 全选，`Ctrl/Cmd+C` 复制；`Esc` 会先清除选区（没有选区时关闭快速预览），点击空白处也会清除选区。

## 配置与数据

遵循 XDG 路径（Linux）：

| 内容 | 路径 |
| --- | --- |
| 设置 | `~/.config/ordoa/settings.json` |
| 连接 | `~/.config/ordoa/connections.json` |
| 凭据回退文件（0600） | `~/.config/ordoa/credentials.json` |
| 书签 / 会话 / 最近 | `~/.config/ordoa/{bookmarks,session,recent}.json` |
| 公文包绑定与基线 | `~/.config/ordoa/briefcases.json` |
| 标签与颜色 | `~/.local/share/ordoa/tags.json` |
| 已保存工作区 | `~/.local/share/ordoa/workspaces.json` |
| 未完成传输日志 | `~/.local/share/ordoa/pending-transfers.json` |
| 缩略图 / 临时下载 | `~/.cache/ordoa` |
| 搜索索引 | `~/.cache/ordoa/search-index` |
| 日志 | `~/.local/state/ordoa/ordoa.log` |
| 回收站 | Linux: `~/.local/share/Trash`（见 XDG Trash 规范）；macOS: `~/.Trash` |
| 发布/打包产物 | `artifacts/`（gitignored） |

macOS 使用 `~/Library/Application Support/Ordoa` 保存配置与数据、`~/Library/Caches/Ordoa` 保存缓存、`~/Library/Logs/Ordoa` 保存日志；Windows 使用 `%APPDATA%\Ordoa` 与 `%LOCALAPPDATA%\Ordoa`。

在 Linux 设置中注册为默认文件管理器时，会写入用户级 `~/.local/share/applications/ordoa.desktop` 和 `~/.local/share/dbus-1/services/org.freedesktop.FileManager1.service`，并执行 `xdg-mime default ordoa.desktop inode/directory`。

### 凭据安全

- Linux 优先使用 `secret-tool`（Secret Service / libsecret）保存密码。
- macOS 优先使用 `security`（Keychain）。
- 不可用时回退到仅当前用户可读（0600）的 JSON 文件；这是有意的兼容路径，不是加密存储。
- SFTP 优先读取 `~/.ssh/known_hosts` 校验主机密钥（支持 hashed 主机名、通配符和非默认端口）；known_hosts 中不存在的首次连接采用 TOFU，并将 SHA-256 指纹固定到连接配置，后续不匹配即拒绝连接。跳板机同样校验主机密钥，来自 ssh_config 的跳板机若密钥未知会直接拒绝连接，除非在连接配置的逐跳配置中固定指纹。可通过 `ORDOA_KNOWN_HOSTS` 指定自定义 known_hosts 文件。
- FTPS / WebDAV 默认校验证书；只有在连接设置中显式勾选后才接受自签名或无效证书。
- 明文 FTP 与 HTTP WebDAV 不提供传输加密，请优先使用 SFTP/FTPS/HTTPS。

## 架构

更详细的模块职责、线程模型与扩展协议步骤见 [architecture.md](architecture.md)。

```
src/Ordoa.Core
├── Abstractions/      IFileSystem、FileSystemBase
├── FileSystems/       LocalFileSystem、TrashFileSystem、ArchiveFileSystem
│   └── Remote/        FTP、SFTP、SMB、WebDAV、S3
├── Models/            FileEntry、连接配置、卷、能力
├── Services/          操作队列、搜索/索引、压缩、回收站、Git、分析、公文包、
│                      凭据、连接、设置、会话、本地化
└── Util/              POSIX 路径、自然排序、格式化、应用路径

src/Ordoa.App
├── Views/             MainWindow、PaneView、对话框窗口、预览面板
├── ViewModels/        MainViewModel（Palette 部分类）、PaneViewModel（Layout 部分类）、
│                      Tab/Pane、预览与对话框 VM
├── Services/          主题、剪贴板、预览、代码/Markdown/表格视图、缩略图、
│                      Shell、对话框、图标
├── Styles/            颜色、Phosphor 图标几何、控件样式
└── Assets/            应用图标

tests/Ordoa.Core.Tests
├── 路径/格式化/排序、本地文件系统
├── 操作引擎、回收站、压缩包、校验和
├── 公文包、Git、搜索/索引、预览格式化
└── WebDAV 与 S3（进程内协议服务器）
```

- **路径契约**：本地路径使用 OS 路径；远程文件系统使用 POSIX 路径。`IFileSystem` 暴露 `Combine / GetParent / NormalizePath / GetDisplayPath`，UI 不自行拼接远程路径。
- **操作引擎**：单后台队列，跨文件系统流式复制，递归目录、冲突策略、取消、进度节流；直接移动仅在同一个文件系统实例内尝试，失败自动回退为复制后删除。
- **UI 线程安全**：操作队列通过 Dispatcher 回传状态；面板加载强制在 UI 线程创建视觉相关对象。
- **Linux 专用能力**通过 `FileSystemCapabilities` 声明，UI 按能力启用/禁用命令，而不是按协议名硬编码。
