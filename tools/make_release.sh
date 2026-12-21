#!/bin/bash
# Publishes the desktop app for Windows, macOS, and Linux and zips each build into a folder, as the Release workflow
# (.github/workflows/release.yml) does; it also runs on a computer with the .NET SDK. Each build is self-contained, so
# the computer that runs it needs no .NET. The macOS builds are app bundles (PLCSim.app) with an ad hoc signature over
# the whole bundle: without one, macOS reports the downloaded app as damaged and offers no way to open it. The signing
# uses codesign on a Mac and rcodesign (Apple Codesign, github.com/indygreg/apple-platform-rs) elsewhere. An ad hoc
# signature does not identify a developer, so macOS still asks the user to allow the app once.
#
# Usage: make_release.sh <version, YYYY.MMDD.HHMM> <output folder>
set -e
VERSION="${1:?usage: make_release.sh <version> <output folder>}"
OUT="${2:?usage: make_release.sh <version> <output folder>}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
# The informational version is the date and time the version number gives: 2026.1214.0830 is 2026-12-14 08:30.
INFO="$(echo "$VERSION" | sed -E 's/^([0-9]{4})\.([0-9]{2})([0-9]{2})\.([0-9]{2})([0-9]{2})$/\1-\2-\3 \4:\5/')"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

# Signs an app bundle ad hoc, so that its signature covers Info.plist and every file in the bundle.
sign_bundle() {
  if command -v codesign > /dev/null; then
    codesign --force --deep --sign - "$1"
  elif command -v rcodesign > /dev/null; then
    rcodesign sign "$1"
  else
    echo "make_release.sh: neither codesign nor rcodesign is installed; the macOS builds must be signed" >&2
    exit 1
  fi
}

for rid in win-x64 osx-arm64 osx-x64 linux-x64; do
  # On Windows and Linux the program is one file: the runtime, the libraries, and their native code are inside it, so
  # the folder holds the program and nothing else. On macOS the program is one file too, with the native libraries
  # beside it, so that the bundle's Contents/MacOS holds only Mach-O files, whose signatures are inside the files:
  # codesign keeps the signature of any other file there in extended attributes, which a zip loses, and macOS then
  # reports the app as damaged.
  single="-p:PublishSingleFile=true -p:DebugType=embedded"
  case "$rid" in
    win-*|linux-*) single="$single -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true" ;;
  esac
  # shellcheck disable=SC2086
  dotnet publish "$ROOT/src/PLCSim.Desktop" -c Release -r "$rid" --self-contained true $single \
    -p:Version="$VERSION" -p:InformationalVersion="$INFO" -o "$WORK/$rid/PLCSim" -v quiet -nologo
  # SkiaSharp's and HarfBuzzSharp's packages add their native debug symbols (about 100 MB), which no one running the
  # app needs.
  rm -f "$WORK/$rid/PLCSim"/*.pdb
  case "$rid" in
    osx-*)
      app="$WORK/$rid/PLCSim.app"
      mkdir -p "$app/Contents/Resources"
      mv "$WORK/$rid/PLCSim" "$app/Contents/MacOS"
      cp "$ROOT/src/PLCSim.Desktop/PLCSim.icns" "$app/Contents/Resources/PLCSim.icns"
      cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>PLCSim</string>
  <key>CFBundleDisplayName</key><string>PLCSim</string>
  <key>CFBundleIdentifier</key><string>io.github.bfiegelatmissouri.plcsim</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>PLCSim</string>
  <key>CFBundleIconFile</key><string>PLCSim</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
      chmod +x "$app/Contents/MacOS/PLCSim"
      sign_bundle "$app"
      (cd "$WORK/$rid" && zip -qry "$OUT/PLCSim-$VERSION-$rid.zip" PLCSim.app)
      ;;
    *)
      [ -f "$WORK/$rid/PLCSim/PLCSim" ] && chmod +x "$WORK/$rid/PLCSim/PLCSim"
      (cd "$WORK/$rid" && zip -qry "$OUT/PLCSim-$VERSION-$rid.zip" PLCSim)
      ;;
  esac
  echo "PLCSim-$VERSION-$rid.zip"
done
