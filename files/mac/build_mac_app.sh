#!/bin/bash
# Builds "Decrade's Hotbar Macro.app" next to the files folder, from files/mac, files/ui and files/defaults.json.
# Run it again after changing any of those. macOS treats a rebuilt app as new, so permissions have to be turned on again.
set -euo pipefail
MAC="$(cd "$(dirname "$0")" && pwd)"
FILES="$(dirname "$MAC")"
ROOT="$(dirname "$FILES")"
NAME="Decrade's Hotbar Macro"
APP="$ROOT/$NAME.app"
VERSION="$(sed -n "s/^var HB_VERSION = '\(.*\)';/\1/p" "$MAC/engine.js")"

rm -rf "$APP"
osacompile -l JavaScript -s -o "$APP" "$MAC/loader.js"

R="$APP/Contents/Resources"
mkdir -p "$R/hotbar/ui"
cp "$MAC/engine.js" "$R/hotbar/engine.js"
cp "$FILES/defaults.json" "$R/hotbar/defaults.json"
cp "$FILES/store.json" "$R/hotbar/store.json"
cp "$FILES/ui/index.html" "$FILES/ui/icon.png" "$R/hotbar/ui/"

# app icon: use applet.icns, not the default script icon in Assets.car
cp "$MAC/applet.icns" "$R/applet.icns"
rm -f "$R/Assets.car"

P="$APP/Contents/Info.plist"
for k in CFBundleIconName NSHomeKitUsageDescription NSAppleMusicUsageDescription NSCalendarsUsageDescription NSSiriUsageDescription \
         NSCameraUsageDescription NSMicrophoneUsageDescription NSRemindersUsageDescription NSContactsUsageDescription \
         NSPhotoLibraryUsageDescription NSSystemAdministrationUsageDescription NSAppleEventsUsageDescription LSMinimumSystemVersionByArchitecture; do
  plutil -remove "$k" "$P" 2>/dev/null || true
done
plutil -replace CFBundleIdentifier -string com.decrade.hotbarmacro "$P"
plutil -replace CFBundleName -string "$NAME" "$P"
plutil -replace CFBundleDisplayName -string "$NAME" "$P"
plutil -replace CFBundleShortVersionString -string "$VERSION" "$P"
plutil -replace CFBundleVersion -string "$VERSION" "$P"
plutil -replace LSMinimumSystemVersion -string 11.0 "$P"
plutil -replace NSHighResolutionCapable -bool YES "$P"
plutil -replace NSHumanReadableCopyright -string "Rebuilt from Syspalk's Boosting Assistance Macro 1.4, LGPL 2.1" "$P"

codesign --force --deep -s - "$APP"
touch "$APP"
echo "Built $APP ($VERSION)"
