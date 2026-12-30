#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
app="build/Codex 代理启动器.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" build/cache
cp Resources/Info.plist "$app/Contents/"
cp Resources/update-public.pem Resources/Proxy.icns "$app/Contents/Resources/"
xcrun swiftc -O -target arm64-apple-macosx14.0 -module-cache-path build/cache Sources/*.swift -o "$app/Contents/MacOS/CodexProxyMenu"
codesign --force --sign - "$app"
codesign --verify --strict "$app"
echo "$app"
