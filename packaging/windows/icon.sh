#!/usr/bin/env bash
# Makes vintner.ico from the SVG icons. Needs rsvg-convert and ImageMagick.
set -euo pipefail

cd "$(dirname "$0")"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
files=()
for size in 16 24 32 48 64 128 256; do
    source=../vintner.svg
    if [ $size -le 24 ]; then source=../vintner-small.svg; fi
    rsvg-convert --width $size --height $size $source --output "$work/$size.png"
    files+=("$work/$size.png")
done
magick "${files[@]}" vintner.ico
