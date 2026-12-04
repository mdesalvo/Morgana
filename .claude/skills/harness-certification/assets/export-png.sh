#!/usr/bin/env bash
# Renders a filled seal SVG to a 1024x1024 PNG with a transparent background.
# Usage: export-png.sh <seal.svg> <out.png>
# The SVG draws its arcs with textPath, which librsvg does not render, so the seal is
# rendered by headless Firefox twice, on white and on black. The alpha channel is
# derived from the difference between the two: no halo on either kind of background.
set -euo pipefail
SVG=$(realpath "$1"); OUT=$2
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
mkdir -p "$WORK/profile"
for BG in white black; do
  printf '<!DOCTYPE html><html><head><style>html,body{margin:0;background:%s}</style></head><body><img src="file://%s" width="1024" height="1024" style="display:block"></body></html>' "$BG" "$SVG" > "$WORK/$BG.html"
  timeout 90 firefox --headless --no-remote --profile "$WORK/profile" --screenshot "$WORK/$BG.png" --window-size=1024,1024 "file://$WORK/$BG.html" >/dev/null 2>&1
done
magick "$WORK/white.png" "$WORK/black.png" -alpha off \
  \( -clone 0,1 -compose difference -composite -negate -colorspace gray \) \
  \( -clone 1,2 -compose divide -composite \) \
  -delete 0,1 +swap -compose copy_opacity -composite "PNG32:$OUT"
