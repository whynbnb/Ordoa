<p align="center">
  <b>English</b> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <img src="src/Ordoa.App/Assets/ordoa.png" width="96" alt="Ordoa logo" />
</p>

> Vibe-coded with DeepSeek V4.1 Flash 1017 / OpenCode / HITL

<h1 align="center">Ordoa</h1>

<p align="center">
  <b>Ordoa (安序) = Ordo (order) + A (Avalonia)</b><br/>
  A Linux-first, restrained but complete file manager. Tabs, split panes, local and remote files, a keyboard-first workflow, and a command palette.
</p>

<p align="center">
  Android version: <a href="https://github.com/whynbnb/ordo">whynbnb/ordo</a>
</p>

<p align="center">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-512BD4" />
  <img alt="C#" src="https://img.shields.io/badge/C%23-14-239120" />
  <img alt="Avalonia" src="https://img.shields.io/badge/Avalonia-12.2-8B44AC" />
  <img alt="License" src="https://img.shields.io/badge/license-MIT-17937F" />
</p>

<p align="center">
  <img src="docs/screenshots/main-light.png" width="49%" alt="Ordoa light theme" />
  <img src="docs/screenshots/main-dark.png" width="49%" alt="Ordoa dark theme" />
</p>

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/).

```bash
git clone <your-repository-url> ordoa
cd ordoa

dotnet restore
dotnet build Ordoa.slnx
dotnet test tests/Ordoa.Core.Tests/Ordoa.Core.Tests.csproj

dotnet run --project src/Ordoa.App/Ordoa.App.csproj
```

## Documentation

| Topic | English | 简体中文 |
| --- | --- | --- |
| Features and screenshots | [docs/en/features.md](docs/en/features.md) | [docs/zh-CN/features.md](docs/zh-CN/features.md) |
| Briefcase specification | [docs/en/briefcase-spec.md](docs/en/briefcase-spec.md) | [docs/zh-CN/briefcase-spec.md](docs/zh-CN/briefcase-spec.md) |
| Building, publishing and Linux installation | [docs/en/building.md](docs/en/building.md) | [docs/zh-CN/building.md](docs/zh-CN/building.md) |
| Shortcuts and configuration | [docs/en/usage.md](docs/en/usage.md) | [docs/zh-CN/usage.md](docs/zh-CN/usage.md) |
| Architecture | [docs/en/architecture.md](docs/en/architecture.md) | [docs/zh-CN/architecture.md](docs/zh-CN/architecture.md) |
| Known limitations | [docs/en/limitations.md](docs/en/limitations.md) | [docs/zh-CN/limitations.md](docs/zh-CN/limitations.md) |
| Acknowledgements | [docs/en/acknowledgements.md](docs/en/acknowledgements.md) | [docs/zh-CN/acknowledgements.md](docs/zh-CN/acknowledgements.md) |

## License

MIT License. See [LICENSE](LICENSE) for details.
