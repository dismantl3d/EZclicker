#!/bin/bash
set -e
cd "$(dirname "$0")"

APP="EZclicker.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS"

swiftc -O -o "$APP/Contents/MacOS/EZclicker" main.swift -framework Cocoa -framework ApplicationServices

cat > "$APP/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>EZclicker</string>
    <key>CFBundleDisplayName</key><string>EZclicker</string>
    <key>CFBundleIdentifier</key><string>com.ezclicker.app</string>
    <key>CFBundleExecutable</key><string>EZclicker</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleVersion</key><string>1.0</string>
    <key>CFBundleShortVersionString</key><string>1.0</string>
    <key>LSMinimumSystemVersion</key><string>11.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
EOF

codesign --force --deep -s - "$APP"

echo "Built $APP"
echo "Open it, then allow it in System Settings > Privacy & Security > Accessibility (and Input Monitoring)."
