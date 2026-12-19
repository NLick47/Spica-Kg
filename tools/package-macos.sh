#!/usr/bin/env bash
# 将 macOS 发布目录打包成 ad-hoc 签名的 .app 并生成 DMG。
#
# 用法:
#   tools/package-macos.sh VERSION PUBLISH_DIR [OUT_DIR]
#
# PUBLISH_DIR 为 dotnet publish 的输出目录，至少包含 Spica-Kg 与 SDL3.dylib。
set -euo pipefail

VERSION="${1:?usage: package-macos.sh VERSION PUBLISH_DIR [OUT_DIR]}"
PUBLISH_DIR="${2:?usage: package-macos.sh VERSION PUBLISH_DIR [OUT_DIR]}"
OUT_DIR="${3:-dist}"
REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
BIN="$PUBLISH_DIR/Spica-Kg"
ICON="$REPO_ROOT/src/Spica-Kg/Assets/Icons/app.icns"

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "error: this script must run on macOS" >&2
  exit 1
fi
if [[ ! -x "$BIN" ]]; then
  echo "error: binary not found or not executable: $BIN" >&2
  exit 1
fi
if [[ ! -f "$ICON" ]]; then
  echo "error: app icon not found: $ICON" >&2
  exit 1
fi

ARCHS="$(lipo -archs "$BIN")"
case "$ARCHS" in
  arm64) DMG_ARCH="arm64" ;;
  x86_64) DMG_ARCH="x64" ;;
  *)
    echo "error: expected an arm64 or x86_64 binary, got: $ARCHS" >&2
    exit 1
    ;;
esac

mkdir -p "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
APP="$OUT_DIR/Spica-Kg.app"
STAGE="$OUT_DIR/dmg-stage"
DMG="$OUT_DIR/Spica-Kg-${VERSION}-macos-${DMG_ARCH}.dmg"

rm -rf "$APP" "$STAGE" "$DMG"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

cp "$BIN" "$APP/Contents/MacOS/Spica-Kg"
chmod +x "$APP/Contents/MacOS/Spica-Kg"
if [[ -f "$PUBLISH_DIR/SDL3.dylib" ]]; then
  cp "$PUBLISH_DIR/SDL3.dylib" "$APP/Contents/MacOS/SDL3.dylib"
fi
if [[ -f "$REPO_ROOT/config.example.json" ]]; then
  cp "$REPO_ROOT/config.example.json" "$APP/Contents/Resources/config.example.json"
fi
cp "$ICON" "$APP/Contents/Resources/AppIcon.icns"
printf 'APPL????' >"$APP/Contents/PkgInfo"

cat >"$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>
    <string>zh_CN</string>
    <key>CFBundleDisplayName</key>
    <string>Spica-Kg</string>
    <key>CFBundleExecutable</key>
    <string>Spica-Kg</string>
    <key>CFBundleIdentifier</key>
    <string>com.nlck47.spicakg</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon.icns</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleName</key>
    <string>Spica-Kg</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>${VERSION}</string>
    <key>CFBundleVersion</key>
    <string>${VERSION}</string>
    <key>LSApplicationCategoryType</key>
    <string>public.app-category.music</string>
    <key>LSMinimumSystemVersion</key>
    <string>12.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <!-- 酷狗返回的音频直链是 HTTP，AVPlayer 在打包后的 .app 里会被 ATS 拦截（-1022）。
         仅对媒体加载放开，不影响其他网络请求的 ATS 校验。 -->
    <key>NSAppTransportSecurity</key>
    <dict>
        <key>NSAllowsArbitraryLoadsForMedia</key>
        <true/>
    </dict>
    <key>NSPrincipalClass</key>
    <string>NSApplication</string>
</dict>
</plist>
PLIST

plutil -lint "$APP/Contents/Info.plist" >/dev/null
xattr -cr "$APP" 2>/dev/null || true

# 没有 Developer ID 时使用 ad-hoc 签名：Apple Silicon 必须签名才能运行，
# 也能避免 Gatekeeper 的“已损坏”提示，首次打开需要右键选择“打开”。
for f in "$APP/Contents/MacOS/"*.dylib "$APP/Contents/MacOS/Spica-Kg"; do
  [[ -f "$f" ]] || continue
  codesign --force --sign - "$f"
done
codesign --force --sign - "$APP"
codesign --verify --deep --strict "$APP"

mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"

hdiutil create \
  -quiet \
  -volname "Spica-Kg ${VERSION}" \
  -srcfolder "$STAGE" \
  -ov \
  -format ULMO \
  "$DMG"

rm -rf "$STAGE"
echo "created: $DMG"
