#!/bin/bash
# Builds Scripter.app next to this script. Needs only the Xcode Command Line Tools.
set -euo pipefail
cd "$(dirname "$0")"

swift build -c release --product Scripter
swift build -c release --product ScripterQuickLook

APP=Scripter.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$(swift build -c release --show-bin-path)/Scripter" "$APP/Contents/MacOS/Scripter"
# The debug symbols hold the paths of this machine, with the user's name.
strip -S "$APP/Contents/MacOS/Scripter"
cp Resources/Info.plist "$APP/Contents/Info.plist"
cp ../LICENSE "$APP/Contents/Resources/LICENSE"
swift scripts/make_strings.swift Resources/translations.txt "$APP/Contents/Resources"

ICONSET="$(mktemp -d)/AppIcon.iconset"
swift scripts/make_icon.swift "$ICONSET"
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"

# Finder's Quick Look preview. The system only loads a sandboxed extension.
APPEX="$APP/Contents/PlugIns/ScripterQuickLook.appex"
mkdir -p "$APPEX/Contents/MacOS"
cp "$(swift build -c release --show-bin-path)/ScripterQuickLook" "$APPEX/Contents/MacOS/ScripterQuickLook"
strip -S "$APPEX/Contents/MacOS/ScripterQuickLook"
cp Resources/QuickLook-Info.plist "$APPEX/Contents/Info.plist"
mkdir -p "$APPEX/Contents/Resources"
cp -R "$APP"/Contents/Resources/*.lproj "$APPEX/Contents/Resources/"
codesign --force --sign - --entitlements Resources/QuickLook.entitlements "$APPEX"

codesign --force --sign - "$APP"
/System/Library/Frameworks/CoreServices.framework/Versions/Current/Frameworks/LaunchServices.framework/Versions/Current/Support/lsregister -f "$APP" || true
pluginkit -a "$APPEX" || true
echo "Kész: $(pwd)/$APP"
