<p align="center">
  <a href="README.md">English</a> · <b>简体中文</b>
</p>

<p align="center">
  <img src="src/Ordoa.App/Assets/ordoa.png" width="96" alt="Ordoa logo" />
</p>

> Vibe Coding 而成（DeepSeek V4.1 Flash 1017 / OpenCode / HITL）

<h1 align="center">Ordoa</h1>

<p align="center">
  <b>Ordoa（安序）= Ordo（秩序）+ A（Avalonia）</b><br/>
  Linux 优先、克制而完整的文件管理器。多标签、分屏、本地与远程、键盘与命令面板。
</p>

<p align="center">
  Android 版本：<a href="https://github.com/whynbnb/ordo">whynbnb/ordo</a>
</p>

<p align="center">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-512BD4" />
  <img alt="C#" src="https://img.shields.io/badge/C%23-14-239120" />
  <img alt="Avalonia" src="https://img.shields.io/badge/Avalonia-12.2-8B44AC" />
  <img alt="License" src="https://img.shields.io/badge/license-MIT-17937F" />
</p>

<p align="center">
  <img src="docs/screenshots/main-light.png" width="49%" alt="Ordoa 浅色主题" />
  <img src="docs/screenshots/main-dark.png" width="49%" alt="Ordoa 深色主题" />
</p>

## 快速开始

需要 [.NET 10 SDK](https://dotnet.microsoft.com/)。

```bash
git clone <your-repository-url> ordoa
cd ordoa

dotnet restore
dotnet build Ordoa.slnx
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj

dotnet run --project src/Ordoa.App/Ordoa.App.csproj
```

## 文档

| 主题 | English | 简体中文 |
| --- | --- | --- |
| 功能说明与截图 | [docs/en/features.md](docs/en/features.md) | [docs/zh-CN/features.md](docs/zh-CN/features.md) |
| 公文包规范 | [docs/en/briefcase-spec.md](docs/en/briefcase-spec.md) | [docs/zh-CN/briefcase-spec.md](docs/zh-CN/briefcase-spec.md) |
| 构建、发布与 Linux 安装 | [docs/en/building.md](docs/en/building.md) | [docs/zh-CN/building.md](docs/zh-CN/building.md) |
| 快捷键与配置 | [docs/en/usage.md](docs/en/usage.md) | [docs/zh-CN/usage.md](docs/zh-CN/usage.md) |
| 架构说明 | [docs/en/architecture.md](docs/en/architecture.md) | [docs/zh-CN/architecture.md](docs/zh-CN/architecture.md) |
| 已知限制 | [docs/en/limitations.md](docs/en/limitations.md) | [docs/zh-CN/limitations.md](docs/zh-CN/limitations.md) |
| 致谢 | [docs/en/acknowledgements.md](docs/en/acknowledgements.md) | [docs/zh-CN/acknowledgements.md](docs/zh-CN/acknowledgements.md) |

## 许可

MIT License。详见 [LICENSE](LICENSE)。
