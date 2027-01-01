#!/bin/sh
# Turns dist/Taliesin (made by build.sh) into a .deb and an AppImage in release/.
# Usage: sh packaging/package.sh 0.1.0
set -eu
cd "$(dirname "$0")/.."
version=${1:?Give a version, such as 0.1.0}
[ -x dist/Taliesin ] || { echo "Run build.sh first."; exit 1; }
case "$(uname -m)" in
    x86_64) deb_arch=amd64; app_arch=x86_64 ;;
    aarch64) deb_arch=arm64; app_arch=aarch64 ;;
    *) echo "Unsupported processor: $(uname -m)"; exit 1 ;;
esac
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
chmod 755 "$work"
mkdir -p release

# Both packages share one layout.
root="$work/root"
install -Dm755 dist/Taliesin "$root/usr/bin/taliesin"
install -Dm644 packaging/taliesin.desktop "$root/usr/share/applications/taliesin.desktop"
# The bundled font's licence travels with every copy.
install -Dm644 src/Taliesin.App/Assets/Fonts/OFL.txt "$root/usr/share/doc/taliesin/OFL-AtkinsonHyperlegibleNext.txt"
install -Dm644 src/Taliesin.App/Assets/taliesin.png "$root/usr/share/icons/hicolor/512x512/apps/taliesin.png"
install -Dm644 src/Taliesin.App/Assets/taliesin.svg "$root/usr/share/icons/hicolor/scalable/apps/taliesin.svg"

# Debian, Ubuntu, Mint and friends.
cp -a "$root" "$work/deb"
mkdir "$work/deb/DEBIAN"
cat > "$work/deb/DEBIAN/control" <<CONTROL
Package: taliesin
Version: $version
Architecture: $deb_arch
Maintainer: Nuadyr <noreply@github.com>
Depends: libc6, libfontconfig1, libx11-6, libice6, libsm6, libicu78 | libicu76 | libicu74 | libicu72 | libicu70 | libicu67
Recommends: python3, libwayland-client0, libxkbcommon0
Section: editors
Priority: optional
Description: Word processor for the Linux desktop
 Writes and reads Word (.docx) files.
CONTROL
dpkg-deb --build --root-owner-group "$work/deb" "release/taliesin_${version}_${deb_arch}.deb"

# Every other distribution.
app="$work/Taliesin.AppDir"
cp -a "$root" "$app"
cp packaging/taliesin.desktop src/Taliesin.App/Assets/taliesin.png "$app/"
ln -s usr/bin/taliesin "$app/AppRun"
tool="$work/appimagetool"
curl -fsSL -o "$tool" "https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-$app_arch.AppImage"
chmod +x "$tool"
ARCH=$app_arch "$tool" --appimage-extract-and-run "$app" "release/Taliesin-$app_arch.AppImage"
ls -l release
