# LoongArch64 支持

本目录提供 **LoongArch64（linux-loongarch64）** 的 NativeAOT 发布说明和可选配置。它不会影响主线构建：`NuGet.Config` 不放在仓库根目录，也不会被普通的 `dotnet restore/build` 自动加载。

## 背景

LoongArch64 属于 .NET 的社区支持架构，官方 nuget.org 目前不提供以下 Linux LoongArch64 NativeAOT 包：

- `Microsoft.NETCore.App.Runtime.NativeAOT.linux-loongarch64`
- `runtime.linux-loongarch64.Microsoft.DotNet.ILCompiler`

这些包由龙芯的 NuGet 源提供：

```text
https://lnuget.loongnix.cn/v3/index.json
```

参考：

- 龙芯 .NET SDK 发布：<https://github.com/loongson/dotnet/releases>
- LoongArch 开发指南：<https://loongfans.cn/en/sdk>
- AOSC OS 也提供 `dotnet-sdk-aot-10.0` 包，可作为替代方案。

## 使用脚本（推荐）

前提：本机为 Linux LoongArch64，已安装 .NET 10 SDK，以及 `clang` / `gcc`。

```bash
chmod +x docs/loongarch/publish-aot.sh
./docs/loongarch/publish-aot.sh
```

默认输出到：

```text
artifacts/publish/aot/linux-loongarch64/
```

可用参数：

```bash
./docs/loongarch/publish-aot.sh --output /tmp/ordoa-aot
./docs/loongarch/publish-aot.sh --configuration Release
./docs/loongarch/publish-aot.sh --no-restore
```

`--no-restore` 要求之前已经使用本目录的 `NuGet.Config` 完成过 LoongArch AOT 还原。

## 手动执行

还原时必须同时指定 `SelfContained=true` 和 `PublishAot=true`，否则 SDK 不会还原 NativeAOT 运行时包，并可能报：

```text
The PrivateSdkAssemblies ItemGroup is required for _ComputeAssembliesToCompileToNative
```

```bash
dotnet restore src/Ordoa.App/Ordoa.App.csproj \
  -r linux-loongarch64 \
  -p:SelfContained=true \
  -p:PublishAot=true \
  --configfile docs/loongarch/NuGet.Config

dotnet publish src/Ordoa.App/Ordoa.App.csproj \
  -c Release \
  -r linux-loongarch64 \
  --self-contained true \
  -p:PublishAot=true \
  -p:StripSymbols=true \
  -p:TrimmerSingleWarn=true \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  --no-restore \
  -o artifacts/publish/aot/linux-loongarch64
```

## 输出说明

发布目录中主要包含：

- `Ordoa`：LoongArch64 NativeAOT 原生可执行文件
- `libSkiaSharp.so`
- `libHarfBuzzSharp.so`

后两个原生库需要和可执行文件放在同一目录。调试符号文件（`*.dbg` / `*.pdb`）可删除。

编译时 `TrashService.Native.cs` 会出现一些 Windows 专用的动态调用裁剪警告，属于预期现象，不影响 Linux 运行。

## 为什么不把配置放到仓库根目录

NuGet 会自动向上查找 `NuGet.Config`。如果把龙芯源放进根目录配置：

- 所有平台的普通 restore/build 都会额外访问龙芯源；
- `allowInsecureConnections="true"` 会影响所有构建；
- 可能影响主线开发和发布环境。

因此这里采用 **显式传入 `--configfile`** 的方式，只对 LoongArch 发布生效。
