#!/bin/bash
# Builds NEXUS.app for macOS (Apple Silicon) and signs it with the Developer ID found in the keychain.
# Usage: mac/build.sh            -> mac/build/NEXUS.app
# Needs: .NET 10 SDK (DOTNET_ROOT or PATH), Xcode command line tools.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
BUILD="$HERE/build"
APP="$BUILD/NEXUS.app"
IDENTITY="${NEXUS_SIGN_IDENTITY:-$(security find-identity -v -p codesigning | grep -o '"Developer ID Application[^"]*"' | head -1 | tr -d '"')}"

echo "== Bridge .NET (NativeAOT)"
dotnet publish "$HERE/NexusBridge/NexusBridge.csproj" -c Release -o "$BUILD/bridge" -nologo -v q
install_name_tool -id @rpath/NexusBridge.dylib "$BUILD/bridge/NexusBridge.dylib"

echo "== Appli SwiftUI"
swift build -c release --package-path "$HERE/NexusMac"
BIN="$(swift build -c release --package-path "$HERE/NexusMac" --show-bin-path)"

echo "== Paquet .app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Frameworks" "$APP/Contents/Resources"
cp "$BIN/NexusMac" "$APP/Contents/MacOS/"
for bundle in "$BIN"/*.bundle; do [ -e "$bundle" ] && cp -R "$bundle" "$APP/Contents/Resources/"; done
cp "$BUILD/bridge/NexusBridge.dylib" "$APP/Contents/Frameworks/"
cp "$HERE/Info.plist" "$APP/Contents/"
if [ ! -f "$BUILD/AppIcon.icns" ]; then
  ICONSET="$BUILD/AppIcon.iconset"; mkdir -p "$ICONSET"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$HERE/../resources/logo/nexus-1024.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
    sips -z $((s*2)) $((s*2)) "$HERE/../resources/logo/nexus-1024.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$ICONSET" -o "$BUILD/AppIcon.icns"
fi
cp "$BUILD/AppIcon.icns" "$APP/Contents/Resources/"
python3 -I "$HERE/Localization/translate.py" /dev/stdin "$HERE/Localization/en.lproj/Localizable.strings" <<< "[]" >/dev/null
cp -R "$HERE/Localization/en.lproj" "$HERE/Localization/fr.lproj" "$APP/Contents/Resources/"

echo "== Signature : ${IDENTITY:-ad hoc}"
SIGN="${IDENTITY:--}"
TS="--timestamp"; [ "$SIGN" = "-" ] && TS="--timestamp=none"
codesign --force --options runtime $TS --sign "$SIGN" "$APP/Contents/Frameworks/NexusBridge.dylib"
codesign --force --options runtime $TS --entitlements "$HERE/NexusMac.entitlements" --sign "$SIGN" "$APP"
codesign --verify --deep --strict "$APP" && echo "OK : $APP"
