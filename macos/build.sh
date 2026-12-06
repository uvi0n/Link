#!/usr/bin/env bash
set -euo pipefail

HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
OUTPUT="${1:-"$HERE/out"}"
mkdir -p "$OUTPUT"
OUTPUT="$(cd -- "$OUTPUT" && pwd)"
APP="$OUTPUT/Link.app"

mkdir -p "$APP/Contents/MacOS"
cp "$HERE/Info.plist" "$APP/Contents/Info.plist"
for ARCH in arm64 x86_64; do
  xcrun swiftc -O -target "$ARCH-apple-macosx13.0" \
      "$HERE/Viewer.swift" "$HERE/LinkApp.swift" -o "$OUTPUT/Link-$ARCH"
done
xcrun lipo -create "$OUTPUT/Link-arm64" "$OUTPUT/Link-x86_64" -output "$APP/Contents/MacOS/Link"
codesign --force --sign - "$APP"
codesign --verify --strict "$APP"
xcrun lipo -verify_arch arm64 x86_64 "$APP/Contents/MacOS/Link"
ditto -c -k --sequesterRsrc --keepParent "$APP" "$OUTPUT/Link-macOS-universal-preview.zip"