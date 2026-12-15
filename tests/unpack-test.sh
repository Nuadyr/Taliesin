#!/bin/sh
# Tests scripts/unpack.sh in throwaway folders.
set -u
script="$(cd "$(dirname "$0")/.." && pwd)/scripts/unpack.sh"
root=$(mktemp -d)
failures=0

# mkzip <zip> <entry=content>...  (entries are stored exactly as named)
mkzip() {
    python3 - "$@" <<'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as z:
    for item in sys.argv[2:]:
        name, content = item.split("=", 1)
        z.writestr(name, content)
PY
}

fresh() { dir="$root/$1"; mkdir -p "$dir"; printf 'old' > "$dir/keep.txt"; printf 'old' > "$dir/edit.txt"; }
check() { if [ "$2" = "yes" ]; then echo "ok   $1"; else echo "FAIL $1"; failures=$((failures + 1)); fi; }
same() { [ "$(cat "$1" 2>/dev/null)" = "$2" ] && echo yes || echo no; }
exists() { [ -e "$1" ] && echo yes || echo no; }
refused() { sh "$script" "$1" >/dev/null 2>&1 && echo no || echo yes; }

fresh none
sh "$script" "$root/none" >/dev/null 2>&1 && ok=yes || ok=no
check "no zip: succeeds" "$ok"
check "no zip: files untouched" "$(same "$root/none/edit.txt" old)"

fresh changes
mkzip "$root/changes/changes.zip" "Taliesin/edit.txt=new" "Taliesin/sub/added.txt=added"
sh "$script" "$root/changes" >/dev/null 2>&1
check "changes.zip: overwrites a file" "$(same "$root/changes/edit.txt" new)"
check "changes.zip: adds a file in a new folder" "$(same "$root/changes/sub/added.txt" added)"
check "changes.zip: keeps files it doesn't mention" "$(same "$root/changes/keep.txt" old)"
check "changes.zip: is deleted afterwards" "$([ -e "$root/changes/changes.zip" ] && echo no || echo yes)"

fresh full
mkzip "$root/full/Taliesin.zip" "Taliesin/edit.txt=full"
sh "$script" "$root/full" >/dev/null 2>&1
check "Taliesin.zip: is applied" "$(same "$root/full/edit.txt" full)"

fresh both
mkzip "$root/both/Taliesin.zip" "Taliesin/edit.txt=full"
mkzip "$root/both/changes.zip" "Taliesin/edit.txt=changes"
sh "$script" "$root/both" >/dev/null 2>&1
check "both zips: changes.zip wins" "$(same "$root/both/edit.txt" changes)"

fresh renamed
mkzip "$root/renamed/changes (1).zip" "Taliesin/edit.txt=renamed"
sh "$script" "$root/renamed" >/dev/null 2>&1
check "renamed zip (changes (1).zip): applied" "$(same "$root/renamed/edit.txt" renamed)"
check "renamed zip: deleted afterwards" "$([ -e "$root/renamed/changes (1).zip" ] && echo no || echo yes)"

fresh unknown
mkzip "$root/unknown/anything.zip" "Taliesin/edit.txt=anything"
sh "$script" "$root/unknown" >/dev/null 2>&1
check "any zip name: applied" "$(same "$root/unknown/edit.txt" anything)"

fresh nofolder
mkzip "$root/nofolder/changes.zip" "edit.txt=bad"
check "no Taliesin/ folder: refused" "$(refused "$root/nofolder")"
check "no Taliesin/ folder: repo untouched" "$(same "$root/nofolder/edit.txt" old)"
check "no Taliesin/ folder: zip kept" "$(exists "$root/nofolder/changes.zip")"

fresh workflow
mkzip "$root/workflow/changes.zip" "Taliesin/edit.txt=new" "Taliesin/.github/workflows/x.yml=bad"
check ".github path: refused" "$(refused "$root/workflow")"
check ".github path: nothing applied" "$(same "$root/workflow/edit.txt" old)"

fresh traversal
mkzip "$root/traversal/changes.zip" "Taliesin/../escape.txt=bad"
check "path traversal: refused" "$(refused "$root/traversal")"
check "path traversal: nothing escapes" "$([ -e "$root/escape.txt" ] && echo no || echo yes)"

fresh broken
printf 'not a zip' > "$root/broken/changes.zip"
check "broken zip: refused" "$(refused "$root/broken")"

rm -rf "$root"
[ "$failures" -eq 0 ] && echo "All unpack checks passed." || { echo "$failures check(s) failed."; exit 1; }
