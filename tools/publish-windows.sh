#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.." || exit 1

OUT=${1:-dist/Spica-Kg-win-x64}
if [ -z "$OUT" ] || [ "$OUT" = "/" ]; then
  echo "输出目录无效: $OUT"
  exit 2
fi

mkdir -p "$(dirname "$OUT")"
rm -rf "$OUT"

PUBLISH_ARGS=(
  -c Release -r win-x64 --self-contained true
  -p:PublishProfile=win-x64
  -p:DebugType=None -p:DebugSymbols=false
)
if [ -n "${SPICA_KG_VERSION:-}" ]; then
  PUBLISH_ARGS+=(
    "-p:Version=${SPICA_KG_VERSION}"
    "-p:IncludeSourceRevisionInInformationalVersion=false"
  )
fi

case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*|Windows_NT)
    dotnet publish src/Spica-Kg/Spica-Kg.csproj "${PUBLISH_ARGS[@]}" -o "$OUT"
    ;;
  *)
    LLD_LINK=${SpicaKgLldLink:-}
    if [ -z "$LLD_LINK" ]; then
      LLD_LINK=$(command -v lld-link || true)
    fi
    if [ -z "$LLD_LINK" ] && [ -x /opt/homebrew/opt/llvm/bin/lld-link ]; then
      LLD_LINK=/opt/homebrew/opt/llvm/bin/lld-link
    fi
    if [ -z "$LLD_LINK" ]; then
      RUST_LLD="$(rustc --print sysroot)/lib/rustlib/$(rustc -vV | awk '/^host:/{print $2}')/bin/gcc-ld/lld-link"
      if [ -x "$RUST_LLD" ]; then LLD_LINK=$RUST_LLD; fi
    fi
    if [ -z "$LLD_LINK" ]; then
      echo "找不到 lld-link：安装 Homebrew llvm，或设置 SpicaKgLldLink 指向 lld-link" >&2
      exit 2
    fi

    XWIN="$HOME/Library/Caches/cargo-xwin/xwin"
    [ -d "$XWIN" ] || XWIN="${XDG_CACHE_HOME:-$HOME/.cache}/cargo-xwin/xwin"
    if [ ! -f "$XWIN/sdk/lib/ucrt/x86_64/ucrt.lib" ]; then
      echo "缺少 cargo-xwin 的 MSVC/SDK 库，先运行：cargo install cargo-xwin" >&2
      echo "并执行任意一次 cargo xwin build --target x86_64-pc-windows-msvc 拉取 SDK" >&2
      exit 2
    fi

    export LIB="$XWIN/sdk/lib/um/x86_64;$XWIN/sdk/lib/ucrt/x86_64;$XWIN/crt/lib/x86_64"
    dotnet publish src/Spica-Kg/Spica-Kg.csproj "${PUBLISH_ARGS[@]}" \
      -p:DisableUnsupportedError=true -p:IlcUseEnvironmentalTools=true \
      -p:CppLinker="$LLD_LINK" -o "$OUT"
    ;;
esac

if compgen -G "$OUT/SDL3*.dll" >/dev/null; then
  echo "发布目录不应包含 SDL3 DLL" >&2
  exit 1
fi
