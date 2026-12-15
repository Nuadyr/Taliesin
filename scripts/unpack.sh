#!/bin/sh
# Overlays every .zip in a folder (default: the current one) onto it, then deletes each zip.
# Taliesin.zip goes first, then the others in name order, so "changes (1).zip" works too.
# A zip that is invalid or unsafe is refused and left in place. Never commits.
set -eu
cd "${1:-.}"

list=$(mktemp)
[ ! -f Taliesin.zip ] || echo "Taliesin.zip" > "$list"
for zip in *.zip; do
    [ -f "$zip" ] && [ "$zip" != "Taliesin.zip" ] && echo "$zip"
done | sort >> "$list" || true

count=0
while IFS= read -r zip; do
    names=$(unzip -Z1 "$zip") || { echo "$zip is not a valid zip."; exit 1; }

    outside=$(printf '%s\n' "$names" | grep -Ev '^Taliesin/' || true)
    [ -z "$outside" ] || { echo "$zip has files outside the Taliesin/ folder:"; echo "$outside"; exit 1; }

    unsafe=$(printf '%s\n' "$names" | grep -E '(^|/)\.\.(/|$)|^Taliesin/\.(git|github)(/|$)' || true)
    [ -z "$unsafe" ] || { echo "$zip has paths that can't be applied:"; echo "$unsafe"; exit 1; }

    work=$(mktemp -d)
    unzip -q -o "$zip" -d "$work"
    cp -a "$work/Taliesin/." .
    echo "Applied $zip:"
    printf '%s\n' "$names" | grep -v '/$' | sed 's|^Taliesin/|  |'
    rm -rf "$work"
    rm -- "$zip"
    count=$((count + 1))
done < "$list"
rm -f "$list"

echo "Unpacked $count zip(s)."
