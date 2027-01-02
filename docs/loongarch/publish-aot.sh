#!/usr/bin/env bash
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$DIR/../.." && pwd)"
PROJECT="$ROOT/src/Ordoa.App/Ordoa.App.csproj"
NUGET_CONFIG="$DIR/NuGet.Config"

RID="linux-loongarch64"
CONFIGURATION="Release"
OUTPUT="$ROOT/artifacts/publish/aot/$RID"
RESTORE=true

usage() {
    cat <<EOF
用法: $(basename "$0") [选项]

为 LoongArch64 发布 NativeAOT 版本（显式使用 docs/loongarch/NuGet.Config）。

选项:
  -c, --configuration <name>   构建配置，默认 Release
  -r, --rid <rid>              目标 RID，默认 linux-loongarch64
  -o, --output <dir>           输出目录，默认 artifacts/publish/aot/linux-loongarch64
      --no-restore             跳过还原（需之前已按本目录配置还原过）
  -h, --help                   显示帮助
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        -c|--configuration)
            [[ $# -ge 2 ]] || { echo "缺少配置参数" >&2; exit 1; }
            CONFIGURATION="$2"
            shift 2
            ;;
        -r|--rid)
            [[ $# -ge 2 ]] || { echo "缺少 RID 参数" >&2; exit 1; }
            RID="$2"
            shift 2
            ;;
        -o|--output)
            [[ $# -ge 2 ]] || { echo "缺少输出目录参数" >&2; exit 1; }
            OUTPUT="$2"
            shift 2
            ;;
        --no-restore)
            RESTORE=false
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            echo "未知参数: $1" >&2
            usage >&2
            exit 1
            ;;
    esac
done

command -v dotnet >/dev/null 2>&1 || {
    echo "未找到 dotnet，请安装 .NET 10 SDK。" >&2
    exit 1
}

if ! command -v clang >/dev/null 2>&1 &&
   ! command -v gcc >/dev/null 2>&1 &&
   ! command -v cc >/dev/null 2>&1; then
    echo "警告: 未找到 clang/gcc；NativeAOT 需要本机 C/C++ 工具链。" >&2
fi

[[ -f "$NUGET_CONFIG" ]] || {
    echo "找不到配置文件: $NUGET_CONFIG" >&2
    exit 1
}

mkdir -p "$OUTPUT"

if [[ "$RESTORE" == true ]]; then
    echo "==> 还原 NativeAOT 工具链 ($RID)"
    dotnet restore "$PROJECT" \
        -r "$RID" \
        -p:SelfContained=true \
        -p:PublishAot=true \
        --configfile "$NUGET_CONFIG"
fi

echo "==> 发布 NativeAOT ($RID)"
dotnet publish "$PROJECT" \
    -c "$CONFIGURATION" \
    -r "$RID" \
    --self-contained true \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -p:TrimmerSingleWarn=true \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    --no-restore \
    -o "$OUTPUT"

echo
echo "完成，输出目录: $OUTPUT"
echo "提示: 运行时请将 libSkiaSharp.so / libHarfBuzzSharp.so 与 Ordoa 放在同一目录。"
