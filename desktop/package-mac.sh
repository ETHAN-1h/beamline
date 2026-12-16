#!/bin/bash
# Builds Beamline.app for macOS (Apple Silicon and Intel) and zips each one.
# Run on a Mac (or the GitHub macOS runner): it needs codesign and ditto.
#   ./desktop/package-mac.sh 0.4.0-beta
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${1:-dev}"
SHORT="${VERSION%%-*}"
OUT="../dist"
rm -rf "$OUT/mac"; mkdir -p "$OUT/mac"

for RID in osx-arm64 osx-x64; do
  PUB="$OUT/mac/publish-$RID"
  dotnet publish Beamline.Desktop.csproj -c Release -r "$RID" --self-contained true -o "$PUB" -nologo
  APP="$OUT/mac/$RID/Beamline.app"
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp -R "$PUB/." "$APP/Contents/MacOS/"
  cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Beamline</string>
  <key>CFBundleDisplayName</key><string>Beamline</string>
  <key>CFBundleIdentifier</key><string>io.github.ethan-1h.beamline</string>
  <key>CFBundleExecutable</key><string>Beamline</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>$SHORT</string>
  <key>CFBundleShortVersionString</key><string>$SHORT</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <key>NSCameraUsageDescription</key><string>Beamline can play a camera on the LED matrix.</string>
  <key>NSMicrophoneUsageDescription</key><string>Beamline doesn't record audio, but macOS asks when FFmpeg opens a capture device.</string>
</dict>
</plist>
EOF
  chmod +x "$APP/Contents/MacOS/Beamline"
  # ad-hoc signature: not notarized, but Apple Silicon won't run unsigned code at all
  codesign --force --deep --sign - "$APP"
  ARCH=$([ "$RID" = "osx-arm64" ] && echo "AppleSilicon" || echo "Intel")
  ditto -c -k --keepParent "$APP" "$OUT/Beamline-$VERSION-macOS-$ARCH.zip"
  echo "Built $OUT/Beamline-$VERSION-macOS-$ARCH.zip"
done
