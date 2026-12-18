#!/bin/bash
# Builds NEXUS.app, packs it in a signed DMG, then notarizes and staples it.
# Notarization needs a notarytool profile saved once in the keychain:
#   xcrun notarytool store-credentials NEXUS --apple-id <Apple ID> --team-id ES4YP8B6LY
# (it asks for an app-specific password; nothing is written in this script).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
BUILD="$HERE/build"
PROFILE="${NEXUS_NOTARY_PROFILE:-NEXUS}"
"$HERE/build.sh"
VERSION="$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$HERE/Info.plist")"
DMG="$BUILD/NEXUS-$VERSION-macOS-arm64.dmg"
IDENTITY="$(security find-identity -v -p codesigning | grep -o '"Developer ID Application[^"]*"' | head -1 | tr -d '"')"

echo "== DMG"
STAGE="$BUILD/dmg"
rm -rf "$STAGE" "$DMG"
mkdir -p "$STAGE"
cp -R "$BUILD/NEXUS.app" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
hdiutil create -volname "NEXUS" -srcfolder "$STAGE" -fs HFS+ -format UDZO "$DMG" >/dev/null
codesign --force --timestamp --sign "$IDENTITY" "$DMG"
rm -rf "$STAGE"

echo "== Notarisation (profil $PROFILE)"
if xcrun notarytool history --keychain-profile "$PROFILE" >/dev/null 2>&1; then
  xcrun notarytool submit "$DMG" --keychain-profile "$PROFILE" --wait
  xcrun stapler staple "$DMG"
  spctl -a -t open --context context:primary-signature -v "$DMG"
else
  echo "Pas de profil notarytool '$PROFILE' : DMG signe mais non notarise."
fi
echo "OK : $DMG"
