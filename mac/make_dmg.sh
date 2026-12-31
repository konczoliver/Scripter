#!/bin/bash
# Packs Scripter.app into a disk image for downloading: dist/Scripter-<version>.dmg. Builds the app first if it is not there.
# The window shows the app and the Applications folder, and between them a short scene in the Classic style instead of an arrow.
# Finder lays out the window, so it asks once for permission to be controlled by the Terminal.
set -euo pipefail
cd "$(dirname "$0")"

[ -d Scripter.app ] || ./build_app.sh
VERSION=$(/usr/libexec/PlistBuddy -c "Print CFBundleShortVersionString" Scripter.app/Contents/Info.plist)
NAME=Scripter
OUT="dist/$NAME-$VERSION.dmg"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

swift scripts/make_dmg_art.swift "$WORK/art"

STAGE="$WORK/stage"
mkdir -p "$STAGE/.background"
ditto Scripter.app "$STAGE/Scripter.app"
ln -s /Applications "$STAGE/Applications"
tiffutil -cathidpicheck "$WORK/art/background.png" "$WORK/art/background@2x.png" -out "$STAGE/.background/background.tiff" >/dev/null 2>&1

hdiutil create -quiet -srcfolder "$STAGE" -volname "$NAME" -fs HFS+ -format UDRW -size 60m "$WORK/rw.dmg"
# Finder finds the disk by its name, so no other disk may have it while this runs.
if [ -e "/Volumes/$NAME" ]; then echo "Előbb ki kell adni a(z) $NAME nevű lemezt." >&2; exit 1; fi
hdiutil attach -quiet -readwrite -noverify -noautoopen "$WORK/rw.dmg"
MOUNT="/Volumes/$NAME"
SetFile -a E "$MOUNT/Scripter.app"

# The window: 720 × 440 points, the icons centered where make_dmg_art.swift leaves room for them. Finder takes the settings
# one by one, and the sorting by name, if it is on, would put the icons back in a row: so it is turned off first, and the
# window is laid out a second time: settings given right after it opens may be lost.
finder() {
    osascript -e "tell application \"Finder\" to tell disk \"$NAME\"" -e "$1" -e "end tell" >/dev/null
}
layout() {
    finder "open"
    sleep 2
    finder "set current view of container window to icon view"
    finder "set toolbar visible of container window to false"
    finder "set statusbar visible of container window to false"
    finder "set bounds of container window to {200, 120, 920, 560}"
    finder "set arrangement of icon view options of container window to not arranged"
    finder "set icon size of icon view options of container window to 112"
    finder "set text size of icon view options of container window to 13"
    finder "set background picture of icon view options of container window to file \".background:background.tiff\""
    finder "set position of item \"Scripter.app\" to {140, 200}"
    finder "set position of item \"Applications\" to {580, 200}"
    finder "update without registering applications"
    sleep 1
    finder "close container window"
}
layout
layout
# Finder writes the window's settings into .DS_Store a little later, in its own time.
laidOut() {
    python3 - "$MOUNT/.DS_Store" <<'PYTHON' 2>/dev/null
import plistlib, re, sys
data = open(sys.argv[1], "rb").read()
match = re.search(rb"icvpblob", data)
size = int.from_bytes(data[match.end():match.end() + 4], "big")
view = plistlib.loads(data[match.end() + 4:match.end() + 4 + size])
sys.exit(0 if view["arrangeBy"] == "none" and view["iconSize"] == 112 and view["backgroundType"] == 2 and data.count(b"Iloc") == 2 else 1)
PYTHON
}
for _ in $(seq 60); do laidOut && break; sleep 0.5; done
laidOut || { echo "A Finder nem mentette el az ablak beállításait." >&2; exit 1; }
sleep 2

# Only now: Finder takes the custom icon off the disk while it lays out the window.
iconutil -c icns "$WORK/art/VolumeIcon.iconset" -o "$MOUNT/.VolumeIcon.icns"
SetFile -a C "$MOUNT"
SetFile -a V "$MOUNT/.background" "$MOUNT/.VolumeIcon.icns"

sync
hdiutil detach -quiet "$MOUNT"
mkdir -p dist
rm -f "$OUT"
hdiutil convert -quiet "$WORK/rw.dmg" -format ULFO -o "$OUT"
# The file itself gets the icon too, as long as it stays on this Mac: a download loses it, and shows the system's disk image icon.
iconutil -c icns "$WORK/art/VolumeIcon.iconset" -o "$WORK/VolumeIcon.icns"
osascript -l JavaScript -e "ObjC.import('AppKit'); \$.NSWorkspace.sharedWorkspace.setIconForFileOptions(\$.NSImage.alloc.initWithContentsOfFile('$WORK/VolumeIcon.icns'), '$(pwd)/$OUT', 0)" >/dev/null
echo "Kész: $(pwd)/$OUT"
