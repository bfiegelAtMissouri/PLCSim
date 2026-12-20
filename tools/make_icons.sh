#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Brian Fiegel.
#
# Makes every icon the app uses from art/PLCSim-icon.png (1024 by 1024, transparent outside the rounded square): the
# window icon, the Windows .ico, the macOS .icns, and the browser version's favicon and touch icon. The generated files
# are committed, so builds (including the Linux release runner) do not need this script. Run it on a Mac after changing
# the master image: it needs Python 3 with Pillow, and iconutil (part of macOS).
#
#   tools/make_icons.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd -P)"
MASTER="$ROOT/art/PLCSim-icon.png"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

python3 -I - "$MASTER" "$ROOT" "$WORK" <<'PY'
import os, sys
from PIL import Image

master, root, work = sys.argv[1:4]
image = Image.open(master).convert("RGBA")

def sized(size):
    return image.resize((size, size), Image.LANCZOS)

os.makedirs(f"{root}/src/PLCSim.App/Assets", exist_ok=True)
sized(256).save(f"{root}/src/PLCSim.App/Assets/PLCSim.png", optimize=True)
image.save(f"{root}/src/PLCSim.Desktop/PLCSim.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
sized(64).save(f"{root}/src/PLCSim.Browser/wwwroot/favicon.png", optimize=True)
sized(180).save(f"{root}/src/PLCSim.Browser/wwwroot/apple-touch-icon.png", optimize=True)

iconset = f"{work}/PLCSim.iconset"
os.makedirs(iconset)
for size in (16, 32, 128, 256, 512):
    sized(size).save(f"{iconset}/icon_{size}x{size}.png")
    sized(size * 2).save(f"{iconset}/icon_{size}x{size}@2x.png")
PY

iconutil -c icns "$WORK/PLCSim.iconset" -o "$ROOT/src/PLCSim.Desktop/PLCSim.icns"
echo "Icons made from $MASTER"
