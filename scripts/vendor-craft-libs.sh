#!/usr/bin/env bash
# Brings craft-libs into this repository at the revision the workspace was pinned to,
# as third_party/craft-libs, so its code can be read and amended in place.
# Needs only git and bash. Run it from anywhere inside the repository.
set -euo pipefail

REV="0b8bbaf4c842da2d47de7b3fddd7170ba6115541"
URL="${CRAFT_LIBS_URL:-https://github.com/storytold/craft-libs}"

root="$(git rev-parse --show-toplevel)"
dest="$root/third_party/craft-libs"

if [ -e "$dest" ]; then
    echo "third_party/craft-libs already exists; remove it first if you want a fresh copy." >&2
    exit 1
fi

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

git init -q "$tmp/src"
git -C "$tmp/src" remote add origin "$URL"
git -C "$tmp/src" fetch --quiet --depth 1 origin "$REV"
git -C "$tmp/src" checkout --quiet FETCH_HEAD

# Keep the files, not the history: the copy becomes part of this repository.
rm -rf "$tmp/src/.git"
mkdir -p "$root/third_party"
mv "$tmp/src" "$dest"
printf '%s\n' "$REV" > "$dest/UPSTREAM_REV"

echo "craft-libs $REV is now in third_party/craft-libs ($(du -sh "$dest" | cut -f1))."
echo "Next: cargo build -p wordcraft"
